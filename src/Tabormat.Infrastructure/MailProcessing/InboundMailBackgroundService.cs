using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Tabormat.Application.Settings;

namespace Tabormat.Infrastructure.MailProcessing;

/// <summary>
/// Runs the processing of the stored inbound messages (E2c, D-096): at once when the download of a mailbox has stored one (<see cref="InboundMailSignal"/>),
/// otherwise every <c>MailProcessing:PollIntervalSeconds</c> (a message of an API instance that was down, one that is due for a retry, one
/// that got stuck), and straight on while a round takes a full batch.
/// </summary>
public sealed class InboundMailBackgroundService : BackgroundService
{
    private readonly IInboundMailProcessor _processor;
    private readonly InboundMailSignal _signal;
    private readonly MailProcessingSettings _settings;
    private readonly ILogger<InboundMailBackgroundService> _logger;

    public InboundMailBackgroundService(
        IInboundMailProcessor processor,
        InboundMailSignal signal,
        IOptions<MailProcessingSettings> settings,
        ILogger<InboundMailBackgroundService> logger)
    {
        _processor = processor;
        _signal = signal;
        _settings = settings.Value;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("Inbound mail processing started.");

        while (!stoppingToken.IsCancellationRequested)
        {
            var taken = await RunOnceAsync(stoppingToken);
            if (taken >= _settings.BatchSize)
            {
                continue; // more messages are likely waiting
            }

            try
            {
                await _signal.WaitAsync(TimeSpan.FromSeconds(_settings.PollIntervalSeconds), stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }

        _logger.LogInformation("Inbound mail processing stopped.");
    }

    internal async Task<int> RunOnceAsync(CancellationToken cancellationToken)
    {
        try
        {
            return await _processor.ProcessPendingAsync(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return 0;
        }
        catch (Exception ex)
        {
            // The database is away or the like: the next round is a poll interval later, not a tight loop.
            _logger.LogError("Inbound mail processing failed ({ExceptionType}).", ex.GetType().Name);
            return 0;
        }
    }
}
