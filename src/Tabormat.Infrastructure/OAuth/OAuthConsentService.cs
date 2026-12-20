using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Security;
using Tabormat.Application.Services;
using Tabormat.Application.Settings;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Data;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Infrastructure.OAuth;

/// <summary>
/// The consent of a signed-in user to an AI client (D-108), the part of the OAuth sign-in the SPA drives: the page <c>/pripojeni-ai#request=…</c> reads the
/// request, shows the client, the host it returns to, the role and the choice of the access, and approves or denies it. The id of the request is the only
/// tie to the authorization, so it is 256 random bits, valid ten minutes, decided once, and neither logged nor stored (only its SHA-256). Whoever holds it and is
/// signed in could still open it as one user and decide it as another, so the first signed-in user to touch it owns it (<see cref="OAuthAuthorizationRequest.UserId"/>,
/// one conditional update, D-120, B-371): to anybody else a request that is open is as missing as one that never was, the same 404, before anything is said about a
/// password. The decision is a conditional update of the request, so of two simultaneous decisions exactly one wins.
/// </summary>
public sealed class OAuthConsentService(
    TabormatDbContext db,
    OAuthUrls urls,
    OAuthRedirectUriPolicy redirects,
    TimeProvider time,
    IOptions<McpSettings> settings,
    IPasswordConfirmationService passwordConfirmation,
    IBrandingService branding,
    ILogger<OAuthConsentService> logger) : IOAuthConsentService
{
    public const string RequestGoneError = "Požadavek na připojení vypršel nebo už byl vyřízen. Spusťte připojení v AI aplikaci znovu.";

    public const string ReauthRequiredError = "Pro potvrzení připojení zadejte heslo k účtu.";

    /// <summary>The approval of an account without a password (made by Google) whose sign-in is not a recent one.</summary>
    public const string SignInAgainError = "Pro potvrzení připojení se přihlaste znovu.";

    public const string WrongPasswordError = "Heslo nesouhlasí. Zkuste to znovu.";

    /// <summary>
    /// The answer (429) of an approval whose password check is locked. The lock is the one of the login (15 minutes, <see cref="PasswordConfirmationService.LockedMessage"/>),
    /// but a request of consent lasts only 10, so "try again in 15 minutes" would send the user to a request that is gone: this one says so instead (B-404).
    /// </summary>
    public const string PasswordLockedError = "Příliš mnoho neúspěšných pokusů o ověření hesla. Zámek trvá déle, než platí tato žádost.";

    /// <summary>
    /// How long after the password was entered an approval needs no password (D-119). The consent gives an application lasting access to the account, so
    /// a session that has been left open (or stolen) is not enough: the owner of the password is.
    /// </summary>
    public static readonly TimeSpan FreshAuthWindow = RecentSignIn.Window;

    /// <summary>The sign-in is a recent one: the password was entered, not longer ago than <see cref="FreshAuthWindow"/>. No time at all is never recent.</summary>
    public static bool IsRecentSignIn(DateTime? authenticatedAt, DateTime now) => RecentSignIn.Is(authenticatedAt, now);

    public static string TooManyGrantsError(int limit) =>
        $"Máte připojeno nejvyšší povolené množství aplikací ({limit}). Některou z nich odpojte a připojení potvrďte znovu.";

    private DateTime UtcNow => time.GetUtcNow().UtcDateTime;

    /// <summary>The shape of a request id: 43 characters of base64url. Anything else cannot exist and is not looked up.</summary>
    public static bool IsRequestIdShape(string? requestId) => requestId is { Length: OAuthTokens.SecretLength } && OAuthTokens.IsValidChallenge(requestId);

    public async Task<(OAuthRequestResponse? Response, string? Error, int StatusCode)> GetRequestAsync(
        Guid userId, string requestId, DateTime? authenticatedAt, CancellationToken cancellationToken)
    {
        var request = await FindOpenRequestAsync(requestId, cancellationToken);
        var user = await db.Users.AsNoTracking().Where(u => u.Id == userId && u.DeletedAt == null).Select(u => new { u.Role, u.Email, u.HasPassword }).FirstOrDefaultAsync(cancellationToken);
        if (request is null)
        {
            return (null, RequestGoneError, 404);
        }

        if (user is null)
        {
            return (null, "Uživatel není přihlášen.", 401);
        }

        if (!await BindToUserAsync(request, userId, cancellationToken))
        {
            return (null, RequestGoneError, 404);
        }

        var verified = OAuthVendors.IsVerified(request.Client, settings.Value.VerifiedClientHosts);
        // A client that bears a vendor's name but sends the code to that same vendor's own servers cannot steal anything with it: it stays "unverified" and no
        // more (D-118). The strong warning is for the one whose code would land elsewhere: a loopback address of this machine, or the callback of another
        // vendor (a client named Claude that returns to ChatGPT), and for every client that calls itself Tabormat, which has no callback to vouch for it, or
        // after the organization of the instance, whose name the connector of the instance bears in the AI application.
        IReadOnlyList<OAuthVendor> unvouched = verified ? [] : OAuthVendors.UnvouchedVendors(request.Client.Name, request.RedirectUri, redirects);
        var brand = await branding.GetAsync(cancellationToken);
        var namesInstance = !verified && unvouched.Count == 0 && OAuthVendors.NamesInstance(request.Client.Name, [brand.Name, brand.ShortName]);
        return (new OAuthRequestResponse
        {
            ClientName = request.Client.Name,
            Source = request.Client.Source,
            ClientUri = request.Client.ClientUri,
            ClientIdHost = OAuthVendors.ClientIdHost(request.Client),
            VerifiedVendor = verified,
            UnverifiedVendorName = unvouched.Count > 0 || namesInstance,
            NamedVendor = unvouched.Count > 0 ? OAuthVendors.DisplayName(unvouched[0]) : namesInstance ? brand.AppName : null,
            RedirectHost = OAuthRedirectUriPolicy.HostOf(request.RedirectUri),
            RequestedAccess = McpScopes.AccessOf(McpScopes.Split(request.Scopes)),
            UserRole = user.Role,
            UserEmail = user.Email,
            ExpiresAt = DateTime.SpecifyKind(request.ExpiresAt, DateTimeKind.Utc),
            PasswordRequired = !IsRecentSignIn(authenticatedAt, UtcNow),
            SignInAgainRequired = !user.HasPassword && !IsRecentSignIn(authenticatedAt, UtcNow),
        }, null, 200);
    }

    /// <summary>
    /// Approves the request: a grant with the narrower of the access the client asked for and the one the user chose, and the one-time code the client
    /// exchanges for tokens. Nothing else changes yet: the older connection of the same application ends when the client exchanges the code
    /// (<see cref="OAuthTokenService"/>), so a consent whose code never arrives costs the user nothing. A user who holds the largest number of live connections
    /// is told so (409) and the request stays open for the rest of its ten minutes: the user disconnects one and approves again.
    /// <para>
    /// The approval needs a recent sign-in (<see cref="FreshAuthWindow"/>) or the password of the account, whatever the role and the access: an access token
    /// that was stolen, or a browser that was left open, must not be enough to give an application lasting access (D-119). The password is checked by the
    /// same service as the password of a login, so a wrong one is counted in the same counters and the same lockout (429). Nothing is spent before the check:
    /// a refused approval leaves the request open for the user to enter the password.
    /// </para>
    /// </summary>
    public async Task<(OAuthRedirectResponse? Response, string? Error, int StatusCode)> ApproveAsync(
        Guid userId, string requestId, McpAccess chosenAccess, string? password, DateTime? authenticatedAt, string clientNetwork, CancellationToken cancellationToken)
    {
        var request = await FindOpenRequestAsync(requestId, cancellationToken);
        if (request is null)
        {
            return (null, RequestGoneError, 404);
        }

        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId && u.DeletedAt == null, cancellationToken);
        if (user is null)
        {
            return (null, "Uživatel není přihlášen.", 401);
        }

        if (user.Role == UserRole.Organizer && !await db.Organizers.AnyAsync(o => o.UserId == userId, cancellationToken))
            return (null, "Připojení AI spravuje pouze majitel organizace.", 403);

        // A request of somebody else is a missing request, and nothing about the password is said to the one who is not its user.
        if (!await BindToUserAsync(request, userId, cancellationToken))
        {
            return (null, RequestGoneError, 404);
        }

        var now = UtcNow;
        if (!IsRecentSignIn(authenticatedAt, now))
        {
            // An account made by Google has no password to give: only a new sign-in approves, and a password sent along is not tried against its hash.
            if (!user.HasPassword)
            {
                return (null, SignInAgainError, 403);
            }

            if (string.IsNullOrEmpty(password))
            {
                return (null, ReauthRequiredError, 403);
            }

            switch (await passwordConfirmation.ConfirmAsync(user, password, clientNetwork, cancellationToken))
            {
                case PasswordConfirmationResult.Locked:
                    return (null, PasswordLockedError, 429);
                case PasswordConfirmationResult.Wrong:
                    return (null, WrongPasswordError, 403);
            }
        }

        var otherConnections = await db.McpGrants.Where(McpGrant.IsLiveAt(now)).CountAsync(g => g.UserId == userId && g.ClientId != request.ClientId, cancellationToken);
        if (otherConnections >= settings.Value.MaxGrantsPerUser)
        {
            return (null, TooManyGrantsError(settings.Value.MaxGrantsPerUser), 409);
        }

        // The user can narrow the access, never widen it.
        var access = chosenAccess == McpAccess.Write && McpScopes.AccessOf(McpScopes.Split(request.Scopes)) == McpAccess.Write ? McpAccess.Write : McpAccess.Read;
        var code = OAuthTokens.NewToken(OAuthTokens.CodePrefix);
        var grant = new McpGrant
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            ClientId = request.ClientId,
            Scopes = McpScopes.Of(access),
            Role = user.Role,
            SecurityStamp = user.SecurityStamp,
            CreatedAt = now,
            // What the user saw and approved (B-370): the list, the e-mail and the audit say this, not what the client calls itself or the list of verified hosts says later.
            ClientName = request.Client.Name,
            ClientSource = request.Client.Source,
            ClientIdHost = Truncate(OAuthVendors.ClientIdHost(request.Client), McpGrant.HostMaxLength),
            VerifiedVendor = OAuthVendors.IsVerified(request.Client, settings.Value.VerifiedClientHosts),
            ReturnHost = Truncate(OAuthRedirectUriPolicy.HostOf(request.RedirectUri), McpGrant.HostMaxLength)!,
        };

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        if (!await ConsumeAsync(request.Id, userId, now, cancellationToken))
        {
            await transaction.RollbackAsync(CancellationToken.None);
            return (null, RequestGoneError, 404);
        }

        db.McpGrants.Add(grant);
        db.McpTokens.Add(new McpToken
        {
            Id = Guid.NewGuid(),
            GrantId = grant.Id,
            Type = McpTokenType.Code,
            TokenHash = OAuthTokens.Hash(code),
            CreatedAt = now,
            ExpiresAt = now + McpToken.CodeLifetime,
            RedirectUri = request.RedirectUri,
            CodeChallenge = request.CodeChallenge,
        });
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        logger.LogInformation("OAuth consent: user {UserId} gave client {ClientId} the access {Access} (grant {GrantId}).", userId, request.ClientId, access, grant.Id);
        return (new OAuthRedirectResponse { RedirectUrl = OAuthRedirect.Build(request.RedirectUri, urls.Issuer, request.State, ("code", code)) }, null, 200);
    }

    public async Task<(OAuthRedirectResponse? Response, string? Error, int StatusCode)> DenyAsync(Guid userId, string requestId, CancellationToken cancellationToken)
    {
        var request = await FindOpenRequestAsync(requestId, cancellationToken);
        if (request is null)
        {
            return (null, RequestGoneError, 404);
        }

        if (!await db.Users.AsNoTracking().AnyAsync(u => u.Id == userId && u.DeletedAt == null, cancellationToken))
        {
            return (null, "Uživatel není přihlášen.", 401);
        }

        if (!await BindToUserAsync(request, userId, cancellationToken))
        {
            return (null, RequestGoneError, 404);
        }

        if (!await ConsumeAsync(request.Id, userId, UtcNow, cancellationToken))
        {
            return (null, RequestGoneError, 404);
        }

        logger.LogInformation("OAuth consent: user {UserId} denied client {ClientId}.", userId, request.ClientId);
        return (new OAuthRedirectResponse { RedirectUrl = OAuthRedirect.Build(request.RedirectUri, urls.Issuer, request.State, ("error", "access_denied")) }, null, 200);
    }

    private async Task<OAuthAuthorizationRequest?> FindOpenRequestAsync(string requestId, CancellationToken cancellationToken)
    {
        if (!IsRequestIdShape(requestId))
        {
            return null;
        }

        var hash = OAuthTokens.Hash(requestId);
        var now = UtcNow;
        return await db.OAuthAuthorizationRequests.AsNoTracking().Include(r => r.Client)
            .FirstOrDefaultAsync(r => r.IdHash == hash && r.ConsumedAt == null && r.ExpiresAt > now, cancellationToken);
    }

    /// <summary>
    /// The request belongs to this user: the first one to touch it (reading it, approving it or denying it, whichever comes first) becomes its user by one
    /// conditional update (<c>UserId IS NULL</c>), and of two users who touch it at the same moment exactly one does. False for everybody else, who then gets the
    /// answer for a request that does not exist.
    /// </summary>
    private async Task<bool> BindToUserAsync(OAuthAuthorizationRequest request, Guid userId, CancellationToken cancellationToken)
    {
        if (request.UserId is { } owner)
        {
            return owner == userId;
        }

        var bound = await db.OAuthAuthorizationRequests
            .Where(r => r.Id == request.Id && r.UserId == null)
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.UserId, userId), cancellationToken);
        if (bound == 1)
        {
            return true;
        }

        // Somebody bound it between the read and the update: it is ours only if it was this very user (two tabs of one user).
        return await db.OAuthAuthorizationRequests.AsNoTracking().AnyAsync(r => r.Id == request.Id && r.UserId == userId, cancellationToken);
    }

    /// <summary>The one conditional update that decides a request: true for exactly one caller, and only for the user the request belongs to.</summary>
    private async Task<bool> ConsumeAsync(Guid requestId, Guid userId, DateTime now, CancellationToken cancellationToken) =>
        await db.OAuthAuthorizationRequests
            .Where(r => r.Id == requestId && r.UserId == userId && r.ConsumedAt == null && r.ExpiresAt > now)
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.ConsumedAt, now), cancellationToken) == 1;

    private static string? Truncate(string? value, int maxLength) => value is null || value.Length <= maxLength ? value : value[..maxLength];
}
