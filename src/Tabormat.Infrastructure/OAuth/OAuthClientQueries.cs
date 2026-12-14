using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Data;

namespace Tabormat.Infrastructure.OAuth;

/// <summary>Queries about the OAuth clients that two places share: the cleanup of the retention job and the registry that makes room when the table is full.</summary>
public static class OAuthClientQueries
{
    /// <summary>
    /// The clients nobody has consented to: no grant of any user (a revoked grant still counts, it is the connection of somebody) and no consent request that
    /// can still be decided. A client with a consent request that is open belongs to a user who is deciding about it right now: deleting it would delete the
    /// request with it (cascade) and the user would find the page empty.
    /// </summary>
    public static IQueryable<OAuthClient> WithoutConsent(TabormatDbContext db, DateTime now) =>
        db.OAuthClients.Where(c =>
            !db.McpGrants.Any(g => g.ClientId == c.ClientId)
            && !db.OAuthAuthorizationRequests.Any(r => r.ClientId == c.ClientId && r.ConsumedAt == null && r.ExpiresAt > now));
}
