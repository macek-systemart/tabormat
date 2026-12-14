using Tabormat.Application.Interfaces;
using Tabormat.Application.Settings;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Tabormat.Infrastructure.Services;

public class OverdueInvoiceBackgroundService : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<OverdueInvoiceBackgroundService> _logger;
    private readonly OverdueInvoiceSettings _settings;
    private readonly TimeProvider _timeProvider;

    public OverdueInvoiceBackgroundService(
        IServiceScopeFactory scopeFactory,
        ILogger<OverdueInvoiceBackgroundService> logger,
        IOptions<OverdueInvoiceSettings> settings,
        TimeProvider timeProvider)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
        _settings = settings.Value;
        _timeProvider = timeProvider;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("Overdue invoice background service started. Scheduled at {Hour:D2}:{Minute:D2} UTC daily.",
            _settings.RunHourUtc, _settings.RunMinuteUtc);

        while (!stoppingToken.IsCancellationRequested)
        {
            var delay = CalculateDelayUntilNextRun();
            _logger.LogInformation("Next overdue invoice check scheduled in {Delay}.", delay);

            try
            {
                await Task.Delay(delay, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }

            await RunJobAsync(stoppingToken);
        }

        _logger.LogInformation("Overdue invoice background service stopped.");
    }

    public async Task RunJobAsync(CancellationToken cancellationToken)
    {
        _logger.LogInformation("Starting overdue invoice detection job.");

        try
        {
            using var scope = _scopeFactory.CreateScope();
            var service = scope.ServiceProvider.GetRequiredService<IOverdueInvoiceService>();

            var count = await service.ProcessOverdueInvoicesAsync(cancellationToken);
            _logger.LogInformation("Overdue invoice detection job completed. Processed {Count} invoice(s).", count);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Overdue invoice detection job failed.");
        }
    }

    public TimeSpan CalculateDelayUntilNextRun()
    {
        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var nextRun = new DateTime(now.Year, now.Month, now.Day, _settings.RunHourUtc, _settings.RunMinuteUtc, 0, DateTimeKind.Utc);

        if (nextRun <= now)
        {
            nextRun = nextRun.AddDays(1);
        }

        return nextRun - now;
    }
}
