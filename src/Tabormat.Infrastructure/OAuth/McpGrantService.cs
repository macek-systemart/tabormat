using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Security;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Data;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Infrastructure.OAuth;

/// <summary>
/// The grants of the OAuth sign-in of the MCP server (D-108): the validation of an access token on every MCP request, and what the user sees and
/// does with the connected applications (the list and the disconnection, for the tab of the AI assistant, M4).
/// </summary>
public sealed class McpGrantService(TabormatDbContext db, TimeProvider time, ILogger<McpGrantService> logger) : IMcpGrantService
{
    public const string RevokedByUser = "user";

    /// <summary>The use of a grant is noted at most this often: a busy client does not write the row on every request.</summary>
    public static readonly TimeSpan LastUsedGranularity = TimeSpan.FromMinutes(5);

    public const string GrantNotFoundError = "Připojená aplikace nebyla nalezena.";

    private DateTime UtcNow => time.GetUtcNow().UtcDateTime;

    /// <summary>
    /// Validates the access token of an MCP request. The token must be of the right shape (no lookup otherwise), known, an access token, not expired, of a
    /// grant that is not revoked, not idle for 30 days and not past its 180 days (<see cref="McpGrant.AbsoluteLifetime"/>), whose user is not deleted and still has the role and the security stamp the grant was given with:
    /// a password change or reset, another role or a deleted account ends what the AI client may do at once. A grant whose user no longer matches is
    /// <b>revoked</b> here, not only refused: the role or the stamp coming back to the old value (a role changed and changed back) must not bring the
    /// connection back to life.
    /// </summary>
    public async Task<McpTokenCheck> ValidateAccessTokenAsync(string token, CancellationToken cancellationToken)
    {
        if (!OAuthTokens.IsAccessTokenShape(token))
        {
            return new(McpTokenStatus.Unknown, null);
        }

        var hash = OAuthTokens.Hash(token);
        var row = await db.McpTokens.AsNoTracking()
            .Where(t => t.TokenHash == hash && t.Type == McpTokenType.Access)
            .Select(t => new
            {
                t.ExpiresAt,
                t.GrantId,
                t.Grant.ClientId,
                t.Grant.Scopes,
                t.Grant.UserId,
                t.Grant.Role,
                t.Grant.SecurityStamp,
                t.Grant.RevokedAt,
                t.Grant.CreatedAt,
                t.Grant.LastUsedAt,
                UserRole = t.Grant.User.Role,
                UserSecurityStamp = t.Grant.User.SecurityStamp,
                t.Grant.User.DeletedAt,
            })
            .FirstOrDefaultAsync(cancellationToken);
        if (row is null)
        {
            return new(McpTokenStatus.Unknown, null);
        }

        var now = UtcNow;
        if (row.DeletedAt is not null || row.UserRole != row.Role || row.UserSecurityStamp != row.SecurityStamp
            || row.Role == UserRole.Organizer && !await db.Organizers.AnyAsync(o => o.UserId == row.UserId, cancellationToken))
        {
            if (row.RevokedAt is null)
            {
                await db.McpGrants.Where(g => g.Id == row.GrantId && g.RevokedAt == null)
                    .ExecuteUpdateAsync(s => s.SetProperty(g => g.RevokedAt, now).SetProperty(g => g.RevokedReason, McpGrant.AccountChangedReason), cancellationToken);
                logger.LogWarning("MCP grant {GrantId} was revoked: {Reason}.", row.GrantId, McpGrant.AccountChangedReason);
            }

            return new(McpTokenStatus.Rejected, null);
        }

        if (row.ExpiresAt <= now || row.RevokedAt is not null || now - (row.LastUsedAt ?? row.CreatedAt) >= McpGrant.IdleLifetime || McpGrant.EndOf(row.CreatedAt) <= now)
        {
            return new(McpTokenStatus.Rejected, null);
        }

        if (row.LastUsedAt is null || now - row.LastUsedAt >= LastUsedGranularity)
        {
            var threshold = now - LastUsedGranularity;
            var touched = await db.McpGrants.Where(g => g.Id == row.GrantId && (g.LastUsedAt == null || g.LastUsedAt < threshold))
                .ExecuteUpdateAsync(s => s.SetProperty(g => g.LastUsedAt, now), cancellationToken);
            if (touched == 1)
            {
                // The client is in use as long as one of its grants is: the same granularity, one more row.
                await db.OAuthClients.Where(c => c.ClientId == row.ClientId).ExecuteUpdateAsync(s => s.SetProperty(c => c.LastUsedAt, now), cancellationToken);
            }
        }

        return new(McpTokenStatus.Valid, new McpAccessTokenInfo(row.UserId, row.Role, row.GrantId, row.ClientId, McpScopes.Split(row.Scopes)));
    }

    /// <summary>
    /// The connected applications of a user: the live grants (a refresh or an access token that works, <see cref="McpGrant.IsLiveAt"/>) of a user whose role
    /// and security stamp are still the ones of the consent and whose account exists, newest first. What the validation of a token would refuse is not listed.
    /// What the user is told about each (the name, is the client verified, where its metadata came from, where the code went) is the snapshot of the consent kept in the
    /// grant (D-120, B-370): what the user approved, not what the client calls itself or the list of verified hosts says today.
    /// </summary>
    public async Task<IReadOnlyList<McpGrantResponse>> ListAsync(Guid userId, CancellationToken cancellationToken)
    {
        var grants = await db.McpGrants.AsNoTracking()
            .Where(McpGrant.IsLiveAt(UtcNow))
            .Where(g => g.UserId == userId && g.User.DeletedAt == null && g.SecurityStamp == g.User.SecurityStamp && g.Role == g.User.Role)
            .OrderByDescending(g => g.CreatedAt)
            .Select(g => new { g.Id, g.ClientName, g.ClientSource, g.ClientIdHost, g.VerifiedVendor, g.ReturnHost, g.Client.ClientUri, g.Scopes, g.CreatedAt, g.LastUsedAt })
            .ToListAsync(cancellationToken);
        return [.. grants.Select(g => new McpGrantResponse
        {
            Id = g.Id,
            ClientName = g.ClientName,
            Source = g.ClientSource,
            ClientUri = g.ClientUri,
            VerifiedVendor = g.VerifiedVendor,
            ClientIdHost = g.ClientIdHost,
            ReturnHosts = g.ReturnHost.Length > 0 ? [g.ReturnHost] : [],
            Access = McpScopes.AccessOf(McpScopes.Split(g.Scopes)),
            CreatedAt = g.CreatedAt,
            LastUsedAt = g.LastUsedAt,
            ValidUntil = McpGrant.EndOf(g.CreatedAt),
        })];
    }

    /// <summary>
    /// Disconnects an application of the user: the grant is revoked and with it every access and refresh token. Only the grant of the caller can be
    /// disconnected; somebody else's grant, a revoked one and a missing one all answer 404, so the answer tells nothing about grants of other users.
    /// </summary>
    public async Task<(string? Error, int StatusCode)> DisconnectAsync(Guid userId, Guid grantId, CancellationToken cancellationToken)
    {
        var now = UtcNow;
        var revoked = await db.McpGrants.Where(g => g.Id == grantId && g.UserId == userId && g.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(g => g.RevokedAt, now).SetProperty(g => g.RevokedReason, RevokedByUser), cancellationToken);
        if (revoked == 0)
        {
            return (GrantNotFoundError, 404);
        }

        logger.LogInformation("User {UserId} disconnected MCP grant {GrantId}.", userId, grantId);
        return (null, 204);
    }
}
