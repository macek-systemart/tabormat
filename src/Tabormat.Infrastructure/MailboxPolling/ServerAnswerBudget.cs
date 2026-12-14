using MailKit;

namespace Tabormat.Infrastructure.MailboxPolling;

/// <summary>
/// The bytes the organizer's server may send in one round (one session): MailKit reads every answer whole into memory (the UIDs of a search, the lines of
/// a listing, a line however long it is), so a server that answers without end would fill it. Everything that is not a message (the log-in with the
/// opening of the folder, the listings, the searches, the goodbye) draws on one allowance for the round; a message, and a POP3 listing that has a line for
/// every message, get their own on top (<see cref="Allow"/>), which ends with them. The budget sees every read from the connection, above TLS, as the
/// protocol log of the client (the connection itself is MailKit's own, with its timeouts), and stops the reading as soon as the round gets more than it
/// allows. Nothing of what it sees is kept.
/// </summary>
internal sealed class ServerAnswerBudget(long allowance) : IProtocolLogger
{
    private long _remaining = allowance;
    private volatile bool _exceeded;

    /// <summary>The round got more than its budget; the connection is in the middle of an answer and is not used again.</summary>
    public bool Exceeded => _exceeded;

    public IAuthenticationSecretDetector? AuthenticationSecretDetector { get; set; }

    /// <summary>
    /// <paramref name="bytes"/> more for one step (a message, a listing of a line per message) until the result is disposed: then what is left of them
    /// goes, and the allowance of the round keeps at most what it had before.
    /// </summary>
    public IDisposable Allow(long bytes)
    {
        var before = Interlocked.Read(ref _remaining);
        Interlocked.Add(ref _remaining, bytes);
        return new Grant(this, before);
    }

    public void LogServer(byte[] buffer, int offset, int count)
    {
        if (_exceeded || Interlocked.Add(ref _remaining, -count) < 0)
        {
            _exceeded = true;
            throw new MailboxAnswerTooLargeException();
        }
    }

    public void LogConnect(Uri uri)
    {
    }

    public void LogClient(byte[] buffer, int offset, int count)
    {
    }

    public void Dispose()
    {
    }

    private sealed class Grant(ServerAnswerBudget budget, long before) : IDisposable
    {
        public void Dispose()
        {
            long current;
            do
            {
                current = Interlocked.Read(ref budget._remaining);
            }
            while (current > before && Interlocked.CompareExchange(ref budget._remaining, before, current) != current);
        }
    }
}
