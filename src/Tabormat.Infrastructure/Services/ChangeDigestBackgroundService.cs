using Tabormat.Application.Interfaces;
using Tabormat.Application.Settings;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Tabormat.Infrastructure.Services;

/// <summary>Sends the daily digest of the changes of sent applications to the organizers (D-144), once a day at <see cref="ChangeDigestSettings.RunHourUtc"/>.</summary>
public class ChangeDigestBackgroundService : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<ChangeDigestBackgroundService> _logger;
    private readonly ChangeDigestSettings _settings;
    private readonly TimeProvider _timeProvider;

    public ChangeDigestBackgroundService(
        IServiceScopeFactory scopeFactory,
        ILogger<ChangeDigestBackgroundService> logger,
        IOptions<ChangeDigestSettings> settings,
        TimeProvider timeProvider)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
        _settings = settings.Value;
        _timeProvider = timeProvider;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("Change digest background service started. Scheduled at {Hour:D2}:{Minute:D2} UTC daily.",
            _settings.RunHourUtc, _settings.RunMinuteUtc);

        while (!stoppingToken.IsCancellationRequested)
        {
            var delay = CalculateDelayUntilNextRun();
            _logger.LogInformation("Next change digest scheduled in {Delay}.", delay);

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

        _logger.LogInformation("Change digest background service stopped.");
    }

    public async Task RunJobAsync(CancellationToken cancellationToken)
    {
        _logger.LogInformation("Starting change digest job.");

        try
        {
            using var scope = _scopeFactory.CreateScope();
            var service = scope.ServiceProvider.GetRequiredService<IApplicationChangeDigestService>();

            var count = await service.SendDigestsAsync(cancellationToken);
            _logger.LogInformation("Change digest job completed. Queued {Count} digest(s).", count);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Change digest job failed.");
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
