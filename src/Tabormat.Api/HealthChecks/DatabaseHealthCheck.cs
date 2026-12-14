using Microsoft.Extensions.Diagnostics.HealthChecks;
using Tabormat.Infrastructure.Data;

namespace Tabormat.Api.HealthChecks;

/// <summary>Readiness: the main PostgreSQL database accepts connections. The result carries no connection details.</summary>
public sealed class DatabaseHealthCheck(TabormatDbContext db) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default) =>
        await db.Database.CanConnectAsync(cancellationToken)
            ? HealthCheckResult.Healthy()
            : HealthCheckResult.Unhealthy("PostgreSQL is not reachable.");
}
