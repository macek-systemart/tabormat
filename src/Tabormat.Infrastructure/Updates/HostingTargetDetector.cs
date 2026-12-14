using Microsoft.Extensions.Configuration;
using Tabormat.Shared.Enums;

namespace Tabormat.Infrastructure.Updates;

/// <summary>
/// Where the instance runs, read from the variables the platform gives every deployment (the documentation of Railway and Render, read 2026-12-12; not
/// yet tried on either platform): Railway sets <c>RAILWAY_PROJECT_ID</c> and <c>RAILWAY_ENVIRONMENT_NAME</c>, Render sets <c>RENDER=true</c>. The
/// variables are read through the configuration (the environment provider has them without a prefix), so a test sets them as keys.
/// </summary>
public sealed class HostingTargetDetector(IConfiguration configuration)
{
    public HostingTarget Detect() =>
        !string.IsNullOrWhiteSpace(configuration["RAILWAY_PROJECT_ID"]) || !string.IsNullOrWhiteSpace(configuration["RAILWAY_ENVIRONMENT_NAME"])
            ? HostingTarget.Railway
            : string.Equals(configuration["RENDER"], "true", StringComparison.OrdinalIgnoreCase)
                ? HostingTarget.Render
                : HostingTarget.Docker;
}
