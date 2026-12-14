using System.Net;
using Microsoft.Extensions.Options;
using Tabormat.Application.Services;
using Tabormat.Application.Settings;

namespace Tabormat.Infrastructure.OAuth;

/// <summary>
/// The networks of <see cref="McpSettings.TrustedNetworks"/>: the servers of a vendor, which all its users share, so the limits per client network are
/// <see cref="McpSettings.TrustedNetworkFactor"/> times higher for them (D-112). The settings are validated at start, so every entry parses.
/// </summary>
public sealed class McpTrustedNetworks
{
    private readonly IPNetwork[] _networks;
    private readonly int _factor;

    public McpTrustedNetworks(IOptions<McpSettings> settings)
    {
        _networks = [.. settings.Value.TrustedNetworks.Select(IPNetwork.Parse)];
        _factor = settings.Value.TrustedNetworkFactor;
    }

    /// <summary>1 for an ordinary network, the factor of the settings for one of the trusted networks.</summary>
    public int FactorFor(IPAddress? address)
    {
        if (address is null || _networks.Length == 0)
        {
            return 1;
        }

        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        return _networks.Any(network => network.Contains(address)) ? _factor : 1;
    }
}

/// <summary>
/// Counters per client network (an IPv4 address, an IPv6 /64, <see cref="ClientNetwork"/>) that the rate limiter of ASP.NET cannot hold, because they are
/// charged from services and from the authentication, not by a route: new clients per hour, open authorization requests per ten minutes, failing tokens per
/// minute (D-112). A counter is a fixed window that starts with the first charge and is forgotten when it ends. The memory is bounded: expired counters
/// are removed at most once a minute and a table that is still full refuses a network it has no counter for, so a botnet can use up the budgets it was
/// going to be limited by, not the memory of the server. State is per process, like the rate limiter; the application runs as one instance.
/// </summary>
public sealed class OAuthNetworkBudget(TimeProvider time, McpTrustedNetworks trusted)
{
    public const string NewClients = "new-clients";
    public const string OpenRequests = "open-requests";
    public const string FailedAuth = "failed-auth";

    public const int MaxCounters = 100_000;

    private readonly Dictionary<string, Counter> _counters = new(StringComparer.Ordinal);
    private readonly Lock _gate = new();
    private DateTimeOffset _nextPrune;

    private readonly record struct Counter(DateTimeOffset WindowEnd, int Count);

    /// <summary>
    /// Takes one unit of the budget of the network; false (and when the window ends) when the network has used up <paramref name="limit"/> units, multiplied
    /// for a trusted network, in the current window of <paramref name="window"/>.
    /// </summary>
    public bool TryCharge(string budget, IPAddress? address, int limit, TimeSpan window, out TimeSpan retryAfter)
    {
        var key = budget + "|" + ClientNetwork.PartitionKey(address);
        var allowed = (long)limit * trusted.FactorFor(address);
        lock (_gate)
        {
            var now = time.GetUtcNow();
            if (now >= _nextPrune)
            {
                foreach (var expired in _counters.Where(c => c.Value.WindowEnd <= now).Select(c => c.Key).ToList())
                {
                    _counters.Remove(expired);
                }

                _nextPrune = now + TimeSpan.FromMinutes(1);
            }

            if (_counters.TryGetValue(key, out var counter) && counter.WindowEnd > now)
            {
                if (counter.Count >= allowed)
                {
                    retryAfter = counter.WindowEnd - now;
                    return false;
                }

                _counters[key] = counter with { Count = counter.Count + 1 };
                retryAfter = TimeSpan.Zero;
                return true;
            }

            if (!_counters.ContainsKey(key) && _counters.Count >= MaxCounters)
            {
                retryAfter = window;
                return false;
            }

            _counters[key] = new Counter(now + window, 1);
            retryAfter = TimeSpan.Zero;
            return true;
        }
    }

    /// <summary>The number of counters held (for the tests of the memory bound).</summary>
    internal int CounterCount
    {
        get
        {
            lock (_gate)
            {
                return _counters.Count;
            }
        }
    }
}
