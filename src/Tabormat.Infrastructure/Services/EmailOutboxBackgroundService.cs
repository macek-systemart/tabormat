using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Tabormat.Application.Settings;

namespace Tabormat.Infrastructure.Services;

/// <summary>Průběžně odesílá zprávy z outboxu přes SMTP (hned po zařazení, jinak v intervalu).</summary>
public class EmailOutboxBackgroundService : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IEmailOutboxSignal _signal;
    private readonly EmailOutboxSettings _settings;
    private readonly ILogger<EmailOutboxBackgroundService> _logger;

    public EmailOutboxBackgroundService(
        IServiceScopeFactory scopeFactory,
        IEmailOutboxSignal signal,
        IOptions<EmailOutboxSettings> settings,
        ILogger<EmailOutboxBackgroundService> logger)
    {
        _scopeFactory = scopeFactory;
        _signal = signal;
        _settings = settings.Value;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("Email outbox dispatcher started.");

        while (!stoppingToken.IsCancellationRequested)
        {
            var dispatched = await RunOnceAsync(stoppingToken);
            if (dispatched >= _settings.BatchSize)
            {
                continue; // more messages are likely waiting
            }

            try
            {
                await _signal.WaitAsync(TimeSpan.FromSeconds(Math.Max(1, _settings.PollIntervalSeconds)), stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }

        _logger.LogInformation("Email outbox dispatcher stopped.");
    }

    internal async Task<int> RunOnceAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var scope = _scopeFactory.CreateScope();
            var dispatcher = scope.ServiceProvider.GetRequiredService<IEmailOutboxDispatcher>();
            return await dispatcher.DispatchPendingAsync(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return 0;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Email outbox dispatch failed.");
            return 0;
        }
    }
}
