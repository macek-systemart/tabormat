using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Tabormat.Application.Settings;

/// <summary>
/// Where the fail-fast configuration checks apply (C7). Local stacks use throw-away settings: Development (Aspire,
/// <c>dotnet run</c>), E2E (docker stack) and IntegrationTests (WebApplicationFactory). Every other environment
/// (Staging, Production, a new stage or beta under any name) must be configured explicitly, otherwise the process does
/// not start instead of sending localhost links to parents or silently simulating payments.
/// </summary>
public static class StrictConfiguration
{
    private static readonly string[] LocalEnvironments = [Environments.Development, "E2E", "IntegrationTests"];

    public static bool Applies(string? environmentName) =>
        !LocalEnvironments.Contains(environmentName ?? string.Empty, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Environment of the running host. A container built without a host (unit tests resolving options) has none and
    /// counts as local, so the checks run only where the application really starts.
    /// </summary>
    public static string EnvironmentOf(IServiceProvider services) =>
        services.GetService<IHostEnvironment>()?.EnvironmentName ?? Environments.Development;
}
