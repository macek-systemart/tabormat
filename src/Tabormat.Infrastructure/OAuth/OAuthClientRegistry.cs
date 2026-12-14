using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using Tabormat.Application.Security;
using Tabormat.Application.Settings;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Data;
using Tabormat.Shared.Enums;

namespace Tabormat.Infrastructure.OAuth;

public enum ClientLookupStatus
{
    Found,
    Unknown,

    /// <summary>The client is new, the table is at <see cref="McpSettings.MaxClients"/> and every client in it has a user behind it, so none could make room.</summary>
    CapacityReached,

    /// <summary>The network has created as many new clients as <see cref="McpSettings.NewClientsPerNetworkPerHour"/> allows this hour.</summary>
    NetworkLimited
}

public readonly record struct ClientLookup(ClientLookupStatus Status, OAuthClient? Client, TimeSpan? RetryAfter = null);

/// <summary>
/// The OAuth clients of the MCP server (D-108): the ones that registered dynamically and the ones known by a client ID metadata document (an https
/// <c>client_id</c>, downloaded on first use and kept 24 hours). Both are anonymous ways to create a row, so a new client (the first download of a document too)
/// is charged to the budget of the network it comes from (<see cref="McpSettings.NewClientsPerNetworkPerHour"/>, before any download), the table has a cap (<see cref="McpSettings.MaxClients"/>)
/// and the cleanup removes the clients nobody uses. A refresh of a document is limited per client instead (<see cref="ClientMetadataRefreshes"/>). At the cap a new client does not bounce off: it takes the place of the oldest client that has no user
/// behind it (never used first), so a flood of registrations cannot keep the clients of real users out; only a table full of connected clients refuses.
/// </summary>
public sealed class OAuthClientRegistry(
    TabormatDbContext db,
    IClientMetadataFetcher fetcher,
    ClientMetadataRefreshes refreshes,
    OAuthNetworkBudget budget,
    TimeProvider time,
    IOptions<McpSettings> settings,
    ILogger<OAuthClientRegistry> logger)
{
    /// <summary>How long a downloaded metadata document is trusted before the next authorization downloads it again.</summary>
    public static readonly TimeSpan MetadataCacheFor = TimeSpan.FromHours(24);

    /// <summary>When the host of the document is down (the last download was <see cref="ClientMetadataFailure.Unavailable"/>), the older copy is used for this long, so a short outage of the client does not stop its users.</summary>
    public static readonly TimeSpan StaleMetadataTolerance = TimeSpan.FromDays(7);

    /// <summary>A client younger than this is never removed to make room: somebody may be in the middle of using it (its request is not stored yet).</summary>
    public static readonly TimeSpan EvictionGrace = TimeSpan.FromMinutes(1);

    private static readonly TimeSpan NewClientWindow = TimeSpan.FromHours(1);

    private DateTime UtcNow => time.GetUtcNow().UtcDateTime;

    /// <param name="clientId">The <c>client_id</c> of the request.</param>
    /// <param name="network">The address the request came from; a new client is charged to its network.</param>
    public async Task<ClientLookup> FindAsync(string? clientId, IPAddress? network, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(clientId) || clientId.Length > OAuthClient.ClientIdMaxLength || clientId.Any(c => c <= ' ' || c > '~'))
        {
            return new(ClientLookupStatus.Unknown, null);
        }

        var client = await db.OAuthClients.AsNoTracking().FirstOrDefaultAsync(c => c.ClientId == clientId, cancellationToken);
        if (client is null)
        {
            return clientId.StartsWith("https://", StringComparison.Ordinal)
                ? await AddMetadataClientAsync(clientId, network, cancellationToken)
                : new(ClientLookupStatus.Unknown, null);
        }

        if (client.Source != OAuthClientSource.Cimd || UtcNow - (client.MetadataFetchedAt ?? client.CreatedAt) < MetadataCacheFor)
        {
            return new(ClientLookupStatus.Found, client);
        }

        return await RefreshMetadataClientAsync(client, cancellationToken);
    }

    private async Task<ClientLookup> AddMetadataClientAsync(string clientIdUrl, IPAddress? network, CancellationToken cancellationToken)
    {
        // The address is validated before anything is charged, so an address that is no document never costs a unit of the budget or a count.
        if (!ClientMetadataFetcher.IsAcceptableClientIdUrl(clientIdUrl, out _))
        {
            return new(ClientLookupStatus.Unknown, null);
        }

        // The download is the expensive part, so the network pays before it, not after: a network that has used up its budget makes the server fetch nothing.
        if (!ChargeNewClient(network, out var retryAfter))
        {
            return new(ClientLookupStatus.NetworkLimited, null, retryAfter);
        }

        if (!await MakeRoomAsync(cancellationToken))
        {
            return new(ClientLookupStatus.CapacityReached, null);
        }

        var fetch = await fetcher.FetchAsync(clientIdUrl, cancellationToken);
        if (fetch.Metadata is not { } metadata)
        {
            return new(ClientLookupStatus.Unknown, null);
        }

        var now = UtcNow;
        var client = new OAuthClient
        {
            ClientId = clientIdUrl,
            Source = OAuthClientSource.Cimd,
            Name = metadata.Name,
            ClientUri = metadata.ClientUri,
            RedirectUris = metadata.RedirectUris,
            MetadataFetchedAt = now,
            CreatedAt = now,
        };
        db.OAuthClients.Add(client);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Two first authorizations of the same client at once: the other one stored it, use that row.
            db.Entry(client).State = EntityState.Detached;
            var existing = await db.OAuthClients.AsNoTracking().FirstOrDefaultAsync(c => c.ClientId == clientIdUrl, cancellationToken);
            return existing is null ? new(ClientLookupStatus.Unknown, null) : new(ClientLookupStatus.Found, existing);
        }

        db.Entry(client).State = EntityState.Detached;
        return new(ClientLookupStatus.Found, client);
    }

    private async Task<ClientLookup> RefreshMetadataClientAsync(OAuthClient client, CancellationToken cancellationToken)
    {
        // Not charged to the network of the caller: one that cannot pay would keep a copy the vendor has changed in force. A download is not repeated for a
        // while per client instead, and authorizations during one download share it, so a failing host is not downloaded on every authorization, and a new
        // copy that an aborted authorization did not store is stored by the next one without another download.
        var (fetch, fetchedAt) = await refreshes.FetchAsync(client.ClientId, cancellationToken);
        if (fetch.Metadata is not { } metadata)
        {
            // The older copy keeps the client working through a short outage of its host (no connection, a timeout, a 5xx), but not for ever, and not when the
            // host answers no (404, 410, a document that is wrong or names another client, an address that is not allowed): that is a decision, not an outage.
            var withinTolerance = UtcNow - (client.MetadataFetchedAt ?? client.CreatedAt) < StaleMetadataTolerance;
            return fetch.Failure == ClientMetadataFailure.Unavailable && withinTolerance
                ? new(ClientLookupStatus.Found, client)
                : new(ClientLookupStatus.Unknown, null);
        }

        // The time of the download, not of this call: the day of the cache starts when the document was read.
        var downloadedAt = fetchedAt.UtcDateTime;
        await db.OAuthClients.Where(c => c.ClientId == client.ClientId).ExecuteUpdateAsync(s => s
            .SetProperty(c => c.Name, metadata.Name)
            .SetProperty(c => c.ClientUri, metadata.ClientUri)
            .SetProperty(c => c.RedirectUris, metadata.RedirectUris)
            .SetProperty(c => c.MetadataFetchedAt, downloadedAt), cancellationToken);
        client.Name = metadata.Name;
        client.ClientUri = metadata.ClientUri;
        client.RedirectUris = metadata.RedirectUris;
        client.MetadataFetchedAt = downloadedAt;
        return new(ClientLookupStatus.Found, client);
    }

    /// <summary>
    /// A dynamic registration (RFC 7591) of a public client. The caller has checked the redirect addresses against the allowlist; the name and the
    /// home page are cleaned here. The status is <see cref="ClientLookupStatus.Found"/> with the new client, or why there is none.
    /// </summary>
    public async Task<ClientLookup> RegisterAsync(
        string? name, string? clientUri, IReadOnlyList<string> redirectUris, IPAddress? network, CancellationToken cancellationToken)
    {
        if (!ChargeNewClient(network, out var retryAfter))
        {
            return new(ClientLookupStatus.NetworkLimited, null, retryAfter);
        }

        if (!await MakeRoomAsync(cancellationToken))
        {
            return new(ClientLookupStatus.CapacityReached, null);
        }

        var client = new OAuthClient
        {
            ClientId = OAuthTokens.NewClientId(),
            Source = OAuthClientSource.Dcr,
            Name = OAuthClientText.CleanName(name, OAuthClient.NameMaxLength),
            ClientUri = OAuthClientText.CleanClientUri(clientUri, OAuthClient.UriMaxLength),
            RedirectUris = [.. redirectUris.Distinct(StringComparer.Ordinal)],
            CreatedAt = UtcNow,
        };
        db.OAuthClients.Add(client);
        await db.SaveChangesAsync(cancellationToken);
        db.Entry(client).State = EntityState.Detached;
        return new(ClientLookupStatus.Found, client);
    }

    /// <summary>Notes that the client is in use (a token exchange or a refresh), so an unused registration can expire. An authorization request is not a use.</summary>
    public async Task TouchAsync(string clientId, CancellationToken cancellationToken)
    {
        var now = UtcNow;
        await db.OAuthClients.Where(c => c.ClientId == clientId).ExecuteUpdateAsync(s => s.SetProperty(c => c.LastUsedAt, now), cancellationToken);
    }

    private bool ChargeNewClient(IPAddress? network, out TimeSpan retryAfter)
    {
        if (budget.TryCharge(OAuthNetworkBudget.NewClients, network, settings.Value.NewClientsPerNetworkPerHour, NewClientWindow, out retryAfter))
        {
            return true;
        }

        logger.LogWarning("A new OAuth client was refused: its network has created {Limit} new clients this hour.", settings.Value.NewClientsPerNetworkPerHour);
        return false;
    }

    /// <summary>
    /// True when the table has room for one more client, after removing as many clients as the cap requires. The ones removed are those nobody has consented to
    /// (<see cref="OAuthClientQueries.WithoutConsent"/>), never used ones first and the longest unused after them; a client with a grant or an open consent
    /// request is never removed, and neither is one that is only seconds old. False when that is not enough.
    /// </summary>
    private async Task<bool> MakeRoomAsync(CancellationToken cancellationToken)
    {
        var max = settings.Value.MaxClients;
        var count = await db.OAuthClients.CountAsync(cancellationToken);
        if (count < max)
        {
            return true;
        }

        var now = UtcNow;
        var needed = count - max + 1;
        var youngest = now - EvictionGrace;
        var victims = await OAuthClientQueries.WithoutConsent(db, now)
            .Where(c => c.CreatedAt < youngest)
            .OrderBy(c => c.LastUsedAt != null)
            .ThenBy(c => c.LastUsedAt ?? c.CreatedAt)
            .Take(needed)
            .ToListAsync(cancellationToken);
        if (victims.Count < needed)
        {
            logger.LogWarning("A new OAuth client was refused: the table holds the maximum of {MaxClients} clients and none can be removed to make room.", max);
            return false;
        }

        db.OAuthClients.RemoveRange(victims);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            // Another request removed one of them first: the room it made is as good as ours.
            db.ChangeTracker.Clear();
        }

        logger.LogInformation("{Count} OAuth client(s) nobody has consented to were removed to make room for a new one.", victims.Count);
        return true;
    }
}
