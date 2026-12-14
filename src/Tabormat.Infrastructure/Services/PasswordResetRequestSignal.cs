namespace Tabormat.Infrastructure.Services;

/// <summary>Probouzí zpracování žádostí o reset hesla hned po uložení nové žádosti (jinak čeká na další interval).</summary>
public interface IPasswordResetRequestSignal
{
    void Notify();

    Task WaitAsync(TimeSpan timeout, CancellationToken cancellationToken);
}

public sealed class PasswordResetRequestSignal : IPasswordResetRequestSignal, IDisposable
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
    }

    public async Task WaitAsync(TimeSpan timeout, CancellationToken cancellationToken) =>
        await _signal.WaitAsync(timeout, cancellationToken);

    public void Dispose() => _signal.Dispose();
}
