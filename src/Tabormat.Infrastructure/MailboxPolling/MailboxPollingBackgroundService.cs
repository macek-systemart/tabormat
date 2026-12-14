using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Security;
using Tabormat.Application.Settings;

namespace Tabormat.Infrastructure.MailboxPolling;

/// <summary>
/// The signal the download waits on (the same instance serves as <see cref="IMailboxPollSignal"/> of the service that saves and tests a mailbox). A signal
/// given while a round runs is kept for the next wait.
/// </summary>
internal sealed class MailboxPollSignal : IMailboxPollSignal, IDisposable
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
            // The host is stopping; the mailbox is found by the next start.
        }
    }

    public async Task WaitAsync(TimeSpan timeout, CancellationToken cancellationToken) => await _signal.WaitAsync(timeout, cancellationToken);

    public void Dispose() => _signal.Dispose();
}

/// <summary>
/// Downloads the organizers' own mailboxes (E5, D-100): looks for the mailboxes that are due every <c>MailboxPolling:Interval</c> (at most every 30
/// seconds, the due time is on each mailbox), at once when a mailbox was just tested or asked for (<see cref="MailboxPollSignal"/>), and straight on
/// while a whole batch was due. Switched off with <c>MailboxPolling:Enabled=false</c>.
/// </summary>
internal sealed class MailboxPollingBackgroundService : BackgroundService
{
    private static readonly TimeSpan MaxTick = TimeSpan.FromSeconds(30);

    private readonly MailboxPollingRunner _runner;
    private readonly MailboxPollSignal _signal;
    private readonly ISecretProtector _secrets;
    private readonly MailboxPollingSettings _settings;
    private readonly ILogger<MailboxPollingBackgroundService> _logger;

    public MailboxPollingBackgroundService(
        MailboxPollingRunner runner,
        MailboxPollSignal signal,
        ISecretProtector secrets,
        IOptions<MailboxPollingSettings> settings,
        ILogger<MailboxPollingBackgroundService> logger)
    {
        _runner = runner;
        _signal = signal;
        _secrets = secrets;
        _settings = settings.Value;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_secrets.IsConfigured)
        {
            _logger.LogWarning("Mailbox polling: MailSecrets:Key is not set, so no mailbox password can be read and nothing is downloaded.");
        }

        _logger.LogInformation("Mailbox polling started (interval {Interval}).", _settings.Interval);
        var tick = _settings.Interval < MaxTick ? _settings.Interval : MaxTick;

        while (!stoppingToken.IsCancellationRequested)
        {
            await RunDueAsync(stoppingToken);

            try
            {
                await _signal.WaitAsync(tick, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }

        _logger.LogInformation("Mailbox polling stopped.");
    }

    internal async Task RunDueAsync(CancellationToken cancellationToken)
    {
        try
        {
            int ran;
            do
            {
                ran = await _runner.RunDueAsync(cancellationToken);
            }
            while (ran >= _runner.BatchSize && !cancellationToken.IsCancellationRequested);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Stopping.
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // The database is away or the like: the next round is a tick later, not a tight loop.
            _logger.LogError("Mailbox polling failed ({ExceptionType}).", ex.GetType().Name);
        }
    }
}
