using Tabormat.Application.Interfaces;
using Tabormat.Application.Settings;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Tabormat.Infrastructure.Services;

/// <summary>
/// Closes the offers of a place that the parent did not answer in time and tells the organizer (D-129). It does not decide who gets a place: an offer holds its place only
/// until its time whether or not this service has run, and no offer is made to the next one on the waitlist by itself (B-330).
/// </summary>
public class WaitlistOfferBackgroundService : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<WaitlistOfferBackgroundService> _logger;
    private readonly WaitlistOfferSettings _settings;

    public WaitlistOfferBackgroundService(
        IServiceScopeFactory scopeFactory,
        ILogger<WaitlistOfferBackgroundService> logger,
        IOptions<WaitlistOfferSettings> settings)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
        _settings = settings.Value;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("Waitlist offer background service started. Interval: {Interval} minutes.", _settings.IntervalMinutes);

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

        _logger.LogInformation("Waitlist offer background service stopped.");
    }

    /// <summary>One run: every lapsed offer is closed in a scope (a unit of work, a context) of its own, so one that fails or loses a race to the parent's answer does not stop the others.</summary>
    public async Task<int> RunJobAsync(CancellationToken cancellationToken)
    {
        var expired = 0;
        try
        {
            List<Guid> due;
            using (var scope = _scopeFactory.CreateScope())
            {
                due = await scope.ServiceProvider.GetRequiredService<IWaitlistService>().GetDueOfferIdsAsync(_settings.BatchSize, cancellationToken);
            }

            foreach (var offerId in due)
            {
                try
                {
                    using var scope = _scopeFactory.CreateScope();
                    if (await scope.ServiceProvider.GetRequiredService<IWaitlistService>().ExpireOfferAsync(offerId, cancellationToken))
                    {
                        expired++;
                    }
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    // The offer is still open and due, the next run tries it again; nothing of the offer is logged but its id.
                    _logger.LogError(ex, "Closing the lapsed waitlist offer {OfferId} failed.", offerId);
                }
            }

            if (expired > 0)
            {
                _logger.LogInformation("Waitlist offer check completed. Closed {Count} lapsed offer(s).", expired);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // The application is stopping.
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Waitlist offer check failed.");
        }

        return expired;
    }
}
