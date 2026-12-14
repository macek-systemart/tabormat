using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Tabormat.Infrastructure.Services;

/// <summary>
/// Zpracovává uložené žádosti o reset hesla (<see cref="IPasswordResetRequestProcessor"/>, každou ve vlastním scope):
/// hned po startu (žádosti přijaté před restartem nebo nasazením), po každé nové žádosti a jinak každých
/// <see cref="PollInterval"/> (opakované pokusy, žádosti přijaté jinou instancí).
/// </summary>
public sealed class PasswordResetRequestBackgroundService : BackgroundService
{
    public static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(15);

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IPasswordResetRequestSignal _signal;
    private readonly ILogger<PasswordResetRequestBackgroundService> _logger;

    public PasswordResetRequestBackgroundService(
        IServiceScopeFactory scopeFactory,
        IPasswordResetRequestSignal signal,
        ILogger<PasswordResetRequestBackgroundService> logger)
    {
        _scopeFactory = scopeFactory;
        _signal = signal;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            await ProcessPendingAsync(stoppingToken);

            try
            {
                // Real clock on purpose: the processor decides what is due by TimeProvider, this only paces polling.
                await _signal.WaitAsync(PollInterval, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    /// <summary>Zpracuje čekající žádosti jednu po druhé, dokud nějaká čeká; vrací počet zpracovaných.</summary>
    internal async Task<int> ProcessPendingAsync(CancellationToken cancellationToken)
    {
        var processed = 0;
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                using var scope = _scopeFactory.CreateScope();
                var processor = scope.ServiceProvider.GetRequiredService<IPasswordResetRequestProcessor>();
                if (!await processor.ProcessNextAsync(cancellationToken))
                {
                    break;
                }
                processed++;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                // E.g. the database is unavailable: the requests stay stored, the next round tries again.
                _logger.LogError(ex, "Zpracování žádostí o reset hesla selhalo.");
                break;
            }
        }
        return processed;
    }
}
