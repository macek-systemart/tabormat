using Tabormat.Application.Interfaces;
using Tabormat.Application.Settings;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Tabormat.Infrastructure.Services;

public class RegistrationScheduleBackgroundService : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<RegistrationScheduleBackgroundService> _logger;
    private readonly RegistrationScheduleSettings _settings;

    public RegistrationScheduleBackgroundService(
        IServiceScopeFactory scopeFactory,
        ILogger<RegistrationScheduleBackgroundService> logger,
        IOptions<RegistrationScheduleSettings> settings)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
        _settings = settings.Value;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("Registration schedule background service started. Interval: {Interval} minutes.",
            _settings.IntervalMinutes);

        while (!stoppingToken.IsCancellationRequested)
        {
            await RunJobAsync(stoppingToken);

            try
            {
                await Task.Delay(TimeSpan.FromMinutes(_settings.IntervalMinutes), stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }

        _logger.LogInformation("Registration schedule background service stopped.");
    }

    public async Task RunJobAsync(CancellationToken cancellationToken)
    {
        _logger.LogInformation("Starting registration schedule check.");

        try
        {
            using var scope = _scopeFactory.CreateScope();
            var service = scope.ServiceProvider.GetRequiredService<IRegistrationScheduleService>();

            var count = await service.ProcessRegistrationSchedulesAsync(cancellationToken);
            _logger.LogInformation("Registration schedule check completed. Updated {Count} camp(s).", count);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Registration schedule check failed.");
        }
    }

    public TimeSpan GetInterval() => TimeSpan.FromMinutes(_settings.IntervalMinutes);
}
