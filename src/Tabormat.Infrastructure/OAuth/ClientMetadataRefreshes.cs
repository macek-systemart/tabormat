namespace Tabormat.Infrastructure.OAuth;

/// <summary>The outcome of a download of a metadata document and when the download ended (the time the registry stores as the time of the copy).</summary>
public sealed record ClientMetadataRefresh(ClientMetadataFetch Fetch, DateTimeOffset FetchedAt);

/// <summary>
/// The refreshes of the metadata documents of known clients (a copy older than <see cref="OAuthClientRegistry.MetadataCacheFor"/>), limited per <c>client_id</c>,
/// not by the budget of the caller's network: a caller that used up its own budget would otherwise keep a copy the vendor has changed since (old redirect
/// addresses) in force. One download of a document is in flight at a time and the authorizations that come meanwhile share its outcome; the outcome of every
/// download is remembered for <see cref="Backoff"/> and every authorization meanwhile gets it without a download. After a failure (an outage or an answer of no)
/// that keeps a failing host from being downloaded on every authorization; after a success it lets the next authorization store the new copy when every caller
/// of the download gave up before storing it (an aborted authorization), instead of downloading the document again. The state lives only as long as the backoff,
/// so it is per process like <see cref="OAuthNetworkBudget"/> (the application runs as one instance) and needs no column: a restart forgets it and costs at most
/// one more download per client. It holds only clients that are in the database (the registry asks for no other), and expired outcomes are removed at most once
/// a minute.
/// </summary>
public sealed class ClientMetadataRefreshes(IClientMetadataFetcher fetcher, TimeProvider time)
{
    /// <summary>How long the outcome of a download (a failure or the document) is used instead of downloading the document again.</summary>
    public static readonly TimeSpan Backoff = TimeSpan.FromMinutes(15);

    private static readonly TimeSpan PruneEvery = TimeSpan.FromMinutes(1);

    private readonly Lock _gate = new();
    private readonly Dictionary<string, Task<ClientMetadataRefresh>> _inFlight = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Outcome> _outcomes = new(StringComparer.Ordinal);
    private DateTimeOffset _nextPrune;

    private readonly record struct Outcome(DateTimeOffset Until, ClientMetadataRefresh Refresh);

    /// <summary>
    /// The outcome of a download of the document of <paramref name="clientId"/>: of the one this call starts, of the one already in flight, or, within the backoff
    /// after a download, the outcome of that one without a download.
    /// </summary>
    public Task<ClientMetadataRefresh> FetchAsync(string clientId, CancellationToken cancellationToken)
    {
        Task<ClientMetadataRefresh>? download;
        lock (_gate)
        {
            var now = time.GetUtcNow();
            Prune(now);
            if (_outcomes.TryGetValue(clientId, out var outcome) && outcome.Until > now)
            {
                return Task.FromResult(outcome.Refresh);
            }

            if (!_inFlight.TryGetValue(clientId, out download))
            {
                download = DownloadAsync(clientId);
                _inFlight[clientId] = download;
            }
        }

        // A caller that gives up stops waiting; the download goes on for the others (it has a timeout of its own, ClientMetadataFetcher.Timeout).
        return download.WaitAsync(cancellationToken);
    }

    private async Task<ClientMetadataRefresh> DownloadAsync(string clientId)
    {
        // The caller stores the task before the download starts, and the download does not run under the lock.
        await Task.Yield();
        // A download that throws (the fetcher turns every failure it knows into an outcome) counts as an outage.
        var fetch = new ClientMetadataFetch(null, ClientMetadataFailure.Unavailable);
        ClientMetadataRefresh refresh;
        try
        {
            fetch = await fetcher.FetchAsync(clientId, CancellationToken.None);
        }
        finally
        {
            // The outcome is remembered here, not by the callers: when all of them gave up, the next authorization still gets it without a download.
            lock (_gate)
            {
                var now = time.GetUtcNow();
                refresh = new(fetch, now);
                _inFlight.Remove(clientId);
                _outcomes[clientId] = new(now + Backoff, refresh);
            }
        }

        return refresh;
    }

    /// <summary>Whether a download of the document of <paramref name="clientId"/> is in flight (for the tests, which wait for its end).</summary>
    internal bool IsDownloading(string clientId)
    {
        lock (_gate)
        {
            return _inFlight.ContainsKey(clientId);
        }
    }

    private void Prune(DateTimeOffset now)
    {
        if (now < _nextPrune)
        {
            return;
        }

        _nextPrune = now + PruneEvery;
        foreach (var expired in _outcomes.Where(pair => pair.Value.Until <= now).Select(pair => pair.Key).ToList())
        {
            _outcomes.Remove(expired);
        }
    }
}
