using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Tabormat.Infrastructure.Updates;

/// <summary>
/// The check of a new version in the background: the first one <see cref="FirstCheckAfter"/> after the start (not at once, so a container that restarts
/// in a loop does not ask the web of the project every few seconds), then every <see cref="Interval"/>. With the check off (<see cref="UpdateStatusStore.CheckEnabled"/>)
/// it ends at once and asks nothing. A failed check is logged by the store and tried again at the next interval.
/// </summary>
public sealed class UpdateCheckService(UpdateStatusStore store, TimeProvider time, ILogger<UpdateCheckService> logger) : BackgroundService
{
    public static readonly TimeSpan FirstCheckAfter = TimeSpan.FromMinutes(5);

    public static readonly TimeSpan Interval = TimeSpan.FromHours(12);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!store.CheckEnabled)
        {
            logger.LogInformation("The check of a new version is off.");
            return;
        }

        try
        {
            await Task.Delay(FirstCheckAfter, time, stoppingToken);
            while (true)
            {
                await store.CheckNowAsync(stoppingToken);
                await Task.Delay(Interval, time, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // The host stops.
        }
    }
}
