using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using Tabormat.Api.HealthChecks;
using Tabormat.Infrastructure.Data;
using Tabormat.Tests.TestDoubles;

namespace Tabormat.Tests.Api;

/// <summary>C6: /health is readiness (the database only: there is no broker), /alive stays liveness.</summary>
[TestFixture]
public class ReadinessHealthCheckTests
{
    private static readonly HealthCheckContext Context = new();

    [Test]
    public void ReadinessChecks_AreRegisteredWithoutTheLiveTag()
    {
        var services = new ServiceCollection();

        services.AddReadinessHealthChecks();

        var registrations = services.BuildServiceProvider().GetRequiredService<IOptions<HealthCheckServiceOptions>>().Value.Registrations;
        Assert.That(registrations.Select(r => r.Name), Is.EquivalentTo(new[] { "postgres" }), "no broker and no SMTP: a missing mail server only makes the e-mails wait");
        // /alive runs only the checks tagged "live": a database outage must not make the process look dead.
        Assert.That(registrations.SelectMany(r => r.Tags), Does.Not.Contain("live"));
    }

    [Test]
    public async Task DatabaseCheck_ReachableDatabase_IsHealthy()
    {
        using var db = new InMemoryDb();

        var result = await new DatabaseHealthCheck(db.Context).CheckHealthAsync(Context);

        Assert.That(result.Status, Is.EqualTo(HealthStatus.Healthy));
    }

    [Test]
    public async Task DatabaseCheck_UnreachableDatabase_IsUnhealthyWithoutConnectionDetails()
    {
        var options = new DbContextOptionsBuilder<TabormatDbContext>()
            .UseNpgsql("Host=127.0.0.1;Port=1;Database=x;Username=x;Password=secret-password;Timeout=2")
            .Options;
        await using var db = new TabormatDbContext(options);

        var result = await new DatabaseHealthCheck(db).CheckHealthAsync(Context);

        Assert.That(result.Status, Is.EqualTo(HealthStatus.Unhealthy));
        Assert.That(result.Description, Does.Not.Contain("secret-password").And.Not.Contain("127.0.0.1"));
    }
}
