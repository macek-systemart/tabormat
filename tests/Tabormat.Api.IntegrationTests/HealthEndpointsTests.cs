using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Tabormat.Api.IntegrationTests.Infrastructure;

namespace Tabormat.Api.IntegrationTests;

// C6: /health is readiness (every registered check, here including the database check against the PostgreSQL
// container), /alive is liveness (only the checks tagged "live"). Deploy and the e2e stack wait for /health.
public class HealthEndpointsTests
{
    private sealed class AlwaysFailingCheck : IHealthCheck
    {
        public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default) =>
            Task.FromResult(HealthCheckResult.Unhealthy("dependency down"));
    }

    [Test]
    public async Task Health_WithReachableDatabase_IsHealthy()
    {
        using var factory = new TabormatApiFactory();

        var response = await factory.CreateClient().GetAsync("/health");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(await response.Content.ReadAsStringAsync(), Is.EqualTo("Healthy"));
    }

    [Test]
    public async Task FailingDependency_FailsHealth_ButNotAlive()
    {
        using var factory = new TabormatApiFactory(configureServices: services =>
            services.Configure<HealthCheckServiceOptions>(options =>
                options.Registrations.Add(new HealthCheckRegistration("failing-dependency", _ => new AlwaysFailingCheck(), null, null))));
        var client = factory.CreateClient();

        var health = await client.GetAsync("/health");
        var alive = await client.GetAsync("/alive");

        Assert.That(health.StatusCode, Is.EqualTo(HttpStatusCode.ServiceUnavailable));
        Assert.That(alive.StatusCode, Is.EqualTo(HttpStatusCode.OK));
    }
}
