using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Security;
using Tabormat.Application.Settings;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Data;
using Tabormat.Shared.Enums;

namespace Tabormat.Infrastructure.OAuth;

public sealed record TokenResponse(string AccessToken, string RefreshToken, int ExpiresIn, string Scope);

/// <summary>An error of the token endpoint as RFC 6749 §5.2 has it: the code, a description for a developer (English, never a value of a credential).</summary>
public sealed record TokenError(string Error, string Description);

public sealed record TokenResult(TokenResponse? Response, TokenError? Error)
{
    public static TokenResult Ok(TokenResponse response) => new(response, null);

    public static TokenResult Fail(string error, string description) => new(null, new TokenError(error, description));
}

/// <summary>
/// The token endpoint of the OAuth sign-in (D-108): the exchange of the authorization code (PKCE S256, 60 seconds, once), the rotation of the refresh
/// token and the revocation. Every credential is opaque; the database knows only its SHA-256. A state changes by one conditional update
/// (<c>UPDATE … WHERE ConsumedAt IS NULL</c>, rows affected = 1) inside the transaction that issues what follows, never by reading a flag and writing
/// it back, so of two simultaneous uses of one code or one refresh token exactly one succeeds.
/// <para>
/// A code is checked completely (client, redirect address, PKCE, resource, expiry) <i>before</i> it is spent: whoever holds a stolen code but not the
/// verifier cannot burn it for the user. A code or a refresh token that was already spent and is presented again with valid data revokes the whole
/// grant (RFC 6749 §4.1.2, RFC 9700 §4.14): the first holder may be a thief. There is no grace for a refresh token whose response was lost,
/// like <c>AuthService.RefreshTokenAsync</c> of the sign-in of the application: the client has to be connected again, which is one click.
/// </para>
/// <para>
/// The exchange of a code is where a connection becomes live, so it is also where the older connections of the same user and client end (the newest
/// consent wins, whatever the order of the exchanges) and where the number of live connections of a user is held to <see cref="McpSettings.MaxGrantsPerUser"/>.
/// All of it runs in one transaction that first locks the row of the user, so two exchanges of one user are decided one after the other, not against each other.
/// </para>
/// </summary>
public sealed class OAuthTokenService(
    TabormatDbContext db,
    OAuthClientRegistry clients,
    OAuthUrls urls,
    TimeProvider time,
    IOptions<McpSettings> settings,
    IMcpConnectionNotificationService notifications,
    ILogger<OAuthTokenService> logger)
{
    public const string RevokedCodeReuse = "code_reuse";
    public const string RevokedRefreshReuse = "refresh_reuse";
    public const string RevokedAccountChanged = McpGrant.AccountChangedReason;
    public const string RevokedByClient = "client";
    public const string RevokedReplaced = "replaced";
    public const string RevokedLimit = "limit";

    private enum Spent
    {
        Issued,

        /// <summary>The conditional update found the code or the refresh token already spent: somebody else got there first.</summary>
        TokenLost,

        /// <summary>The grant was revoked while the exchange was running (a newer consent replaced it, the user disconnected it).</summary>
        GrantGone,

        /// <summary>The user already holds the largest number of live connections.</summary>
        LimitReached
    }

    private DateTime UtcNow => time.GetUtcNow().UtcDateTime;

    /// <summary>A credential joined with its grant and the current state of the user of the grant: all one decision needs, read in one query.</summary>
    private sealed record Row(
        Guid TokenId,
        Guid GrantId,
        Guid GrantUserId,
        DateTime ExpiresAt,
        DateTime? ConsumedAt,
        string? RedirectUri,
        string? CodeChallenge,
        string ClientId,
        string Scopes,
        DateTime? GrantRevokedAt,
        DateTime GrantCreatedAt,
        DateTime? GrantLastUsedAt,
        UserRole GrantRole,
        Guid GrantSecurityStamp,
        UserRole UserRole,
        Guid UserSecurityStamp,
        DateTime? UserDeletedAt);

    private Task<Row?> FindAsync(string value, McpTokenType type, CancellationToken cancellationToken)
    {
        var hash = OAuthTokens.Hash(value);
        return db.McpTokens.AsNoTracking()
            .Where(t => t.TokenHash == hash && t.Type == type)
            .Select(t => new Row(t.Id, t.GrantId, t.Grant.UserId, t.ExpiresAt, t.ConsumedAt, t.RedirectUri, t.CodeChallenge,
                t.Grant.ClientId, t.Grant.Scopes, t.Grant.RevokedAt, t.Grant.CreatedAt, t.Grant.LastUsedAt, t.Grant.Role, t.Grant.SecurityStamp,
                t.Grant.User.Role, t.Grant.User.SecurityStamp, t.Grant.User.DeletedAt))
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<TokenResult> ExchangeCodeAsync(
        string? code, string? clientId, string? redirectUri, string? codeVerifier, string? resource, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(code) || string.IsNullOrEmpty(clientId) || string.IsNullOrEmpty(redirectUri) || string.IsNullOrEmpty(codeVerifier))
        {
            return TokenResult.Fail("invalid_request", "code, client_id, redirect_uri and code_verifier are required.");
        }

        if (!await ClientExistsAsync(clientId, cancellationToken))
        {
            return TokenResult.Fail("invalid_client", "Unknown client.");
        }

        if (resource is not null && !urls.IsOurResource(resource))
        {
            return TokenResult.Fail("invalid_target", "The resource is not this server.");
        }

        var row = OAuthTokens.IsCodeShape(code) ? await FindAsync(code, McpTokenType.Code, cancellationToken) : null;
        var now = UtcNow;
        if (row is null || row.ClientId != clientId || row.GrantRevokedAt is not null || row.ExpiresAt <= now
            || !string.Equals(row.RedirectUri, redirectUri, StringComparison.Ordinal)
            || row.CodeChallenge is null || !OAuthTokens.VerifierMatches(codeVerifier, row.CodeChallenge))
        {
            // Not spent: a wrong verifier, client or redirect address is somebody else's try, and must not cost the rightful client its code.
            return TokenResult.Fail("invalid_grant", "The code is unknown, expired, revoked, issued to another client or redirect address, or the verifier is wrong.");
        }

        if (AccountChanged(row))
        {
            await RevokeGrantAsync(row.GrantId, RevokedAccountChanged, cancellationToken);
            return TokenResult.Fail("invalid_grant", "The account has changed since the consent.");
        }

        if (row.ConsumedAt is not null)
        {
            // A valid, complete exchange of a code that was already exchanged: whoever got tokens from it first may be a thief.
            await RevokeGrantAsync(row.GrantId, RevokedCodeReuse, cancellationToken);
            return TokenResult.Fail("invalid_grant", "The code was already used; the connection was revoked.");
        }

        var (spent, response) = await SpendAsync(row, now, replaceOlder: true, cancellationToken);
        switch (spent)
        {
            case Spent.TokenLost:
                // Lost the race against another exchange of the same code.
                await RevokeGrantAsync(row.GrantId, RevokedCodeReuse, cancellationToken);
                return TokenResult.Fail("invalid_grant", "The code was already used; the connection was revoked.");
            case Spent.GrantGone:
                return TokenResult.Fail("invalid_grant", "The connection was revoked.");
            case Spent.LimitReached:
                await RevokeGrantAsync(row.GrantId, RevokedLimit, cancellationToken);
                return TokenResult.Fail("invalid_grant", "The user has too many connected applications.");
        }

        await clients.TouchAsync(row.ClientId, cancellationToken);
        await NotifyConnectedAsync(row, now, cancellationToken);
        return TokenResult.Ok(response!);
    }

    /// <summary>
    /// The e-mail to the user that this application is now connected (D-112), sent when the connection became live, not at the consent: a consent whose code
    /// never arrives connects nothing. A failure of any kind is logged and swallowed: the tokens are issued and committed, and an application that was given them
    /// must not be told it failed because a mail queue was down.
    /// </summary>
    private async Task NotifyConnectedAsync(Row row, DateTime now, CancellationToken cancellationToken)
    {
        try
        {
            var email = await db.Users.AsNoTracking().Where(u => u.Id == row.GrantUserId).Select(u => u.Email).FirstOrDefaultAsync(cancellationToken);
            // The snapshot of the consent (D-120, B-370): the e-mail says what the user approved, not what the client calls itself by the time it exchanges the code.
            var snapshot = await db.McpGrants.AsNoTracking().Where(g => g.Id == row.GrantId)
                .Select(g => new { g.ClientName, g.VerifiedVendor, g.ClientIdHost, g.ReturnHost }).FirstOrDefaultAsync(cancellationToken);
            if (email is not null && snapshot is not null)
            {
                var details = new McpConnectionDetails(
                    snapshot.VerifiedVendor,
                    snapshot.ClientIdHost,
                    snapshot.ReturnHost,
                    OAuthRedirectUriPolicy.IsLoopbackHost(snapshot.ReturnHost),
                    McpGrant.EndOf(row.GrantCreatedAt));
                await notifications.NotifyConnectedAsync(email, snapshot.ClientName, McpScopes.AccessOf(McpScopes.Split(row.Scopes)), now, details, cancellationToken);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "The e-mail about the new connection of grant {GrantId} could not be queued.", row.GrantId);
        }
    }

    public async Task<TokenResult> RefreshAsync(string? refreshToken, string? clientId, string? resource, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(refreshToken) || string.IsNullOrEmpty(clientId))
        {
            return TokenResult.Fail("invalid_request", "refresh_token and client_id are required.");
        }

        if (!await ClientExistsAsync(clientId, cancellationToken))
        {
            return TokenResult.Fail("invalid_client", "Unknown client.");
        }

        if (resource is not null && !urls.IsOurResource(resource))
        {
            return TokenResult.Fail("invalid_target", "The resource is not this server.");
        }

        var row = OAuthTokens.IsRefreshTokenShape(refreshToken) ? await FindAsync(refreshToken, McpTokenType.Refresh, cancellationToken) : null;
        var now = UtcNow;
        if (row is null || row.ClientId != clientId || row.GrantRevokedAt is not null || row.ExpiresAt <= now || IsIdle(row, now))
        {
            return TokenResult.Fail("invalid_grant", "The refresh token is unknown, expired, revoked or issued to another client.");
        }

        if (McpGrant.EndOf(row.GrantCreatedAt) <= now)
        {
            // The connection has lived its 180 days (D-119): the user is asked again by a new consent, however recently the application used this one.
            return TokenResult.Fail("invalid_grant", "The connection has reached the end of its lifetime; connect the application again.");
        }

        if (AccountChanged(row))
        {
            await RevokeGrantAsync(row.GrantId, RevokedAccountChanged, cancellationToken);
            return TokenResult.Fail("invalid_grant", "The account has changed since the consent.");
        }

        if (row.ConsumedAt is not null)
        {
            await RevokeGrantAsync(row.GrantId, RevokedRefreshReuse, cancellationToken);
            return TokenResult.Fail("invalid_grant", "The refresh token was already used; the connection was revoked.");
        }

        var (spent, response) = await SpendAsync(row, now, replaceOlder: false, cancellationToken);
        switch (spent)
        {
            case Spent.TokenLost:
                // Lost the race against another rotation of the same token: one of them is a thief, or a client that lost a response. The grant ends.
                await RevokeGrantAsync(row.GrantId, RevokedRefreshReuse, cancellationToken);
                return TokenResult.Fail("invalid_grant", "The refresh token was already used; the connection was revoked.");
            case Spent.GrantGone:
                return TokenResult.Fail("invalid_grant", "The connection was revoked.");
        }

        await clients.TouchAsync(row.ClientId, cancellationToken);
        return TokenResult.Ok(response!);
    }

    /// <summary>
    /// Spends a code or a refresh token and issues what follows, in one transaction: the row of the user is locked first (so the exchanges of one user queue),
    /// the token is spent by its conditional update, the grant is held (and must still be live), and for a code the older grants of the user and the client end
    /// and the cap of live connections is checked. Anything that fails rolls the whole transaction back, the token included.
    /// </summary>
    private async Task<(Spent Outcome, TokenResponse? Response)> SpendAsync(Row row, DateTime now, bool replaceOlder, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.Database.SqlQuery<Guid>($"SELECT \"Id\" AS \"Value\" FROM \"Users\" WHERE \"Id\" = {row.GrantUserId} FOR UPDATE").ToListAsync(cancellationToken);

        Spent? failure = null;
        if (!await ConsumeAsync(row.TokenId, now, cancellationToken))
        {
            failure = Spent.TokenLost;
        }
        else if (!await HoldLiveGrantAsync(row.GrantId, markUsedAt: replaceOlder ? null : now, cancellationToken))
        {
            failure = Spent.GrantGone;
        }
        else if (replaceOlder)
        {
            await ReplaceOlderGrantsAsync(row, now, cancellationToken);
            var others = await db.McpGrants.Where(McpGrant.IsLiveAt(now)).CountAsync(g => g.UserId == row.GrantUserId && g.ClientId != row.ClientId, cancellationToken);
            if (others >= settings.Value.MaxGrantsPerUser)
            {
                failure = Spent.LimitReached;
            }
        }

        if (failure is { } failed)
        {
            await transaction.RollbackAsync(CancellationToken.None);
            return (failed, null);
        }

        var response = await IssueAsync(row, now, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return (Spent.Issued, response);
    }

    /// <summary>
    /// The grant is not revoked, and stays so until this transaction ends (a revocation of it waits for the row); false when it was revoked while the exchange ran.
    /// A refresh is a use of the grant and writes <c>LastUsedAt</c> with the same statement; the exchange of a code only holds the row, so a connection nobody has
    /// used yet still reads "never used".
    /// </summary>
    private async Task<bool> HoldLiveGrantAsync(Guid grantId, DateTime? markUsedAt, CancellationToken cancellationToken)
    {
        if (markUsedAt is { } usedAt)
        {
            return await db.McpGrants.Where(g => g.Id == grantId && g.RevokedAt == null)
                .ExecuteUpdateAsync(s => s.SetProperty(g => g.LastUsedAt, usedAt), cancellationToken) == 1;
        }

        var held = await db.Database.SqlQuery<Guid>($"SELECT \"Id\" AS \"Value\" FROM \"McpGrants\" WHERE \"Id\" = {grantId} AND \"RevokedAt\" IS NULL FOR UPDATE")
            .ToListAsync(cancellationToken);
        return held.Count == 1;
    }

    /// <summary>
    /// The newest consent wins: the older live grants of the same user and client end, whether or not their code was exchanged, so of two consents the newer
    /// one is the only connection left in whatever order they are exchanged. "Older" is the order of (<c>CreatedAt</c>, <c>Id</c>): two consents of the same
    /// instant are still told apart, and every exchange computes the same order.
    /// </summary>
    private async Task ReplaceOlderGrantsAsync(Row row, DateTime now, CancellationToken cancellationToken)
    {
        var others = await db.McpGrants.AsNoTracking()
            .Where(g => g.UserId == row.GrantUserId && g.ClientId == row.ClientId && g.Id != row.GrantId && g.RevokedAt == null)
            .Select(g => new { g.Id, g.CreatedAt })
            .ToListAsync(cancellationToken);
        var older = others
            .Where(g => g.CreatedAt < row.GrantCreatedAt || (g.CreatedAt == row.GrantCreatedAt && g.Id.CompareTo(row.GrantId) < 0))
            .Select(g => g.Id)
            .ToList();
        if (older.Count == 0)
        {
            return;
        }

        var replaced = await db.McpGrants.Where(g => older.Contains(g.Id) && g.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(g => g.RevokedAt, now).SetProperty(g => g.RevokedReason, RevokedReplaced), cancellationToken);
        logger.LogInformation("MCP grant {GrantId} replaced {Replaced} older grant(s) of the same user and client.", row.GrantId, replaced);
    }

    /// <summary>
    /// RFC 7009: the endpoint answers 200 to every well-formed request, so nothing tells a caller whether a token existed (this method returns nothing for
    /// the same reason; a body that is not a form is refused by the endpoint). A valid access, refresh or code token ends the whole grant
    /// (the client cannot keep a refresh token that outlives the access it was issued with). A client that names itself must be the client of the grant.
    /// </summary>
    public async Task RevokeAsync(string? token, string? clientId, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(token) || token.Length > 128)
        {
            return;
        }

        var hash = OAuthTokens.Hash(token);
        var grant = await db.McpTokens.AsNoTracking().Where(t => t.TokenHash == hash)
            .Select(t => new { t.GrantId, t.Grant.ClientId }).FirstOrDefaultAsync(cancellationToken);
        if (grant is null || (clientId is not null && clientId != grant.ClientId))
        {
            return;
        }

        await RevokeGrantAsync(grant.GrantId, RevokedByClient, cancellationToken);
    }

    private Task<bool> ClientExistsAsync(string clientId, CancellationToken cancellationToken) =>
        clientId.Length <= OAuthClient.ClientIdMaxLength
            ? db.OAuthClients.AsNoTracking().AnyAsync(c => c.ClientId == clientId, cancellationToken)
            : Task.FromResult(false);

    /// <summary>The role or the security stamp of the user is not what it was at the consent, or the account is deleted.</summary>
    private static bool AccountChanged(Row row) =>
        row.UserDeletedAt is not null || row.UserRole != row.GrantRole || row.UserSecurityStamp != row.GrantSecurityStamp;

    private static DateTime Min(DateTime a, DateTime b) => a <= b ? a : b;

    private static bool IsIdle(Row row, DateTime now) => now - (row.GrantLastUsedAt ?? row.GrantCreatedAt) >= McpGrant.IdleLifetime;

    /// <summary>The one conditional update that spends a code or a rotated refresh token: true for exactly one caller.</summary>
    private async Task<bool> ConsumeAsync(Guid tokenId, DateTime now, CancellationToken cancellationToken) =>
        await db.McpTokens.Where(t => t.Id == tokenId && t.ConsumedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.ConsumedAt, now), cancellationToken) == 1;

    private async Task<TokenResponse> IssueAsync(Row row, DateTime now, CancellationToken cancellationToken)
    {
        var access = OAuthTokens.NewToken(OAuthTokens.AccessPrefix);
        var refresh = OAuthTokens.NewToken(OAuthTokens.RefreshPrefix);
        // No token outlives the grant: the last tokens of a grant that is near its 180 days are cut short, and `expires_in` says so.
        var end = McpGrant.EndOf(row.GrantCreatedAt);
        var accessExpiresAt = Min(now + McpToken.AccessLifetime, end);
        db.McpTokens.Add(new McpToken
        {
            Id = Guid.NewGuid(), GrantId = row.GrantId, Type = McpTokenType.Access, TokenHash = OAuthTokens.Hash(access),
            CreatedAt = now, ExpiresAt = accessExpiresAt,
        });
        db.McpTokens.Add(new McpToken
        {
            Id = Guid.NewGuid(), GrantId = row.GrantId, Type = McpTokenType.Refresh, TokenHash = OAuthTokens.Hash(refresh),
            CreatedAt = now, ExpiresAt = Min(now + McpToken.RefreshLifetime, end),
        });
        await db.SaveChangesAsync(cancellationToken);
        return new TokenResponse(access, refresh, Math.Max(0, (int)(accessExpiresAt - now).TotalSeconds), row.Scopes);
    }

    /// <summary>Ends the grant; every token of it stops working at once (they are valid only while the grant is). Idempotent.</summary>
    private async Task RevokeGrantAsync(Guid grantId, string reason, CancellationToken cancellationToken)
    {
        var now = UtcNow;
        var revoked = await db.McpGrants.Where(g => g.Id == grantId && g.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(g => g.RevokedAt, now).SetProperty(g => g.RevokedReason, reason), cancellationToken);
        if (revoked == 1)
        {
            logger.LogWarning("MCP grant {GrantId} was revoked: {Reason}.", grantId, reason);
        }
    }
}
