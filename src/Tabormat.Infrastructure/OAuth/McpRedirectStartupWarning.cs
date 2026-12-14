using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Tabormat.Application.Settings;

namespace Tabormat.Infrastructure.OAuth;

/// <summary>
/// Logs once at start that no AI application can connect: MCP is on, but the configuration allows no redirect address at all (no exact address, no prefix and no
/// loopback). That is a legal setting (the operator may mean it), so it is a warning in the log, not a failure of the start (<see cref="McpSettingsValidator"/>).
/// </summary>
public sealed class McpRedirectStartupWarning(IOptions<McpSettings> options, ILogger<McpRedirectStartupWarning> logger) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        var settings = options.Value;
        if (settings.Enabled && settings.RedirectUris.Length == 0 && settings.RedirectUriPrefixes.Length == 0 && !settings.AllowLoopbackRedirects)
        {
            logger.LogWarning(
                "Mcp:RedirectUris and Mcp:RedirectUriPrefixes are empty and Mcp:AllowLoopbackRedirects is false: no AI application can connect to the MCP server.");
        }

        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
