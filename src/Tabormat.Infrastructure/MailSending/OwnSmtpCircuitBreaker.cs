using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using Tabormat.Application.Settings;

namespace Tabormat.Infrastructure.MailSending;

/// <summary>
/// The breaker's answer: may the e-mail try the organizer's server, and if not, the category of the failure that opened the breaker and how long
/// the e-mail should wait before it asks again.
/// </summary>
public readonly record struct BreakerAdmission(bool Allowed, string? OpenCategory = null, TimeSpan RetryAfter = default);

/// <summary>
/// Circuit breaker per organizer's SMTP server (host, port and login; D-095). One failed attempt opens it: for
/// <see cref="OwnSmtpSettings.BreakerMinutes"/> the e-mails of that server wait (they are not tried, and use up no attempt), otherwise 50 e-mails
/// of a batch × a timeout would hold the dispatcher. Then exactly one e-mail tries the server again (half open): success closes the
/// breaker, failure opens it for another period. In memory, because one API instance runs; a restart closes every breaker, which costs at most
/// one attempt per server.
/// <para>
/// A singleton shared by the scopes of all messages and safe for concurrent use.
/// It remembers the category of the failure that opened it: the e-mails it turns away report that cause, so the banner of the organizer
/// shows the real reason and not that attempts were skipped.
/// </para>
/// </summary>
public sealed class OwnSmtpCircuitBreaker(TimeProvider timeProvider, IOptions<OwnSmtpSettings> options)
{
    private sealed class Entry(DateTimeOffset openUntil, string category)
    {
        public DateTimeOffset OpenUntil { get; set; } = openUntil;
        public string Category { get; } = category;
        public bool TrialInFlight { get; set; }
        public DateTimeOffset TrialStartedAt { get; set; }
    }

    /// <summary>How long an e-mail waits when another one is trying the server: that attempt is short, and a success lets the rest go.</summary>
    private static readonly TimeSpan TrialWait = TimeSpan.FromSeconds(10);

    private readonly object _gate = new();
    private readonly Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);

    /// <summary>The key of a server: a hash of host, port and login, so the login never sits in a dictionary or a log.</summary>
    public static string KeyFor(string host, int port, string username) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"{host.Trim().ToLowerInvariant()}:{port}:{username}")))[..16];

    /// <summary>
    /// May this e-mail try the server? A closed breaker says yes; an open one no (with the category that opened it) until the period is over,
    /// then yes for one e-mail at a time. Every yes must be followed by exactly one of <see cref="RecordSuccess"/>,
    /// <see cref="RecordFailure"/> or <see cref="Release"/>.
    /// </summary>
    public BreakerAdmission TryEnter(string key)
    {
        lock (_gate)
        {
            if (!_entries.TryGetValue(key, out var entry))
            {
                return new BreakerAdmission(true);
            }

            var now = timeProvider.GetUtcNow();
            if (now < entry.OpenUntil)
            {
                return new BreakerAdmission(false, entry.Category, entry.OpenUntil - now);
            }

            // Half open: one trial at a time. A trial that never reported back (it cannot, short of a bug) does not block the server for good.
            var staleAfter = TimeSpan.FromSeconds(Math.Max(1, options.Value.TotalTimeoutSeconds) * 2);
            if (entry.TrialInFlight && now - entry.TrialStartedAt < staleAfter)
            {
                return new BreakerAdmission(false, entry.Category, TrialWait);
            }

            entry.TrialInFlight = true;
            entry.TrialStartedAt = now;
            return new BreakerAdmission(true);
        }
    }

    /// <summary>The server answered: it is reachable and the login works, the breaker closes.</summary>
    public void RecordSuccess(string key)
    {
        lock (_gate)
        {
            _entries.Remove(key);
        }
    }

    /// <summary>The attempt failed: the breaker opens (again) for the configured period and remembers why.</summary>
    public void RecordFailure(string key, string category)
    {
        lock (_gate)
        {
            _entries[key] = new Entry(timeProvider.GetUtcNow().AddMinutes(options.Value.BreakerMinutes), category);
        }
    }

    /// <summary>The attempt ended without telling anything about the server (the worker is stopping, the host was refused before connecting).</summary>
    public void Release(string key)
    {
        lock (_gate)
        {
            if (_entries.TryGetValue(key, out var entry))
            {
                entry.TrialInFlight = false;
            }
        }
    }
}
