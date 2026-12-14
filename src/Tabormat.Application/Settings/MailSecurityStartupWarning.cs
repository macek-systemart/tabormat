using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Tabormat.Application.Settings;

/// <summary>Logs once at start that the rules for external mail servers are relaxed, so it shows in the logs of a stack where it is on.</summary>
public sealed class MailSecurityStartupWarning(IOptions<MailSecuritySettings> options, ILogger<MailSecurityStartupWarning> logger) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        if (options.Value.AllowPrivateHosts)
        {
            logger.LogWarning(
                "MailSecurity:AllowPrivateHosts is on: the security rules for external mail servers (private addresses, ports, TLS) are relaxed. " +
                "This is only for development and e2e.");
        }

        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
