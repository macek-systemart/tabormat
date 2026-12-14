namespace Tabormat.Infrastructure.MailProcessing;

/// <summary>
/// Tells the processing of the inbound mail that a message was stored (D-093), so it need not wait for its next poll. The download
/// of a mailbox only stores and calls <see cref="Notify"/>; <see cref="InboundMailSignal"/> wakes <see cref="InboundMailBackgroundService"/>.
/// </summary>
public interface IInboundMailSignal
{
    void Notify();
}

/// <summary>
/// The signal the processor waits on (the same instance serves as <see cref="IInboundMailSignal"/> of the download). A signal given
/// while the processor is busy is kept for its next wait, so a message stored meanwhile is not left for the next poll.
/// </summary>
public sealed class InboundMailSignal : IInboundMailSignal, IDisposable
{
    private readonly SemaphoreSlim _signal = new(0, 1);

    public void Notify()
    {
        try
        {
            _signal.Release();
        }
        catch (SemaphoreFullException)
        {
            // Already signalled.
        }
        catch (ObjectDisposedException)
        {
            // The host is stopping; the message is found by the next start.
        }
    }

    /// <summary>Returns when the signal is given, the timeout elapses, or throws <see cref="OperationCanceledException"/> when the token is cancelled.</summary>
    public async Task WaitAsync(TimeSpan timeout, CancellationToken cancellationToken) =>
        await _signal.WaitAsync(timeout, cancellationToken);

    public void Dispose() => _signal.Dispose();
}
