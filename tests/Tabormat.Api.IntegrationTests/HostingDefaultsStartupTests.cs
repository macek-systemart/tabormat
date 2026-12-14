using System.Net;
using Npgsql;
using Tabormat.Api.IntegrationTests.Infrastructure;

namespace Tabormat.Api.IntegrationTests;

// The values of a hosting platform (HostingDefaults, Railway and Render) in the real host: a Production given only DATABASE_URL and the platform's
// public address starts, connects to the database and answers its readiness probe; a connection string of the environment wins over DATABASE_URL.
// The rules themselves are unit tested (HostingDefaultsTests, PostgresUrlTests). A null override takes the key of the test factory away; a Production
// host has no connection string of its own (appsettings.json carries none), so the platform value is the only one.
public class HostingDefaultsStartupTests
{
    private static string DatabaseUrlOfTheTestDatabase()
    {
        var builder = new NpgsqlConnectionStringBuilder(PostgresContainer.ConnectionString);
        return $"postgresql://{Uri.EscapeDataString(builder.Username!)}:{Uri.EscapeDataString(builder.Password!)}@{builder.Host}:{builder.Port}/{Uri.EscapeDataString(builder.Database!)}";
    }

    [Test]
    public async Task Production_WithOnlyThePlatformValues_StartsAndReachesTheDatabase()
    {
        using var factory = new TabormatApiFactory(new Dictionary<string, string?>
        {
            ["ConnectionStrings:tabormatdb"] = null,
            ["Frontend:BaseUrl"] = null,
            ["PublicUrls:Api"] = null,
            ["DATABASE_URL"] = DatabaseUrlOfTheTestDatabase(),
            ["RENDER_EXTERNAL_URL"] = "https://tabormat-it.onrender.com",
        }, environment: "Production");
        var client = factory.CreateClient();

        var health = await client.GetAsync("/health");
        var version = await client.GetAsync("/api/system/version");

        Assert.Multiple(() =>
        {
            Assert.That(health.StatusCode, Is.EqualTo(HttpStatusCode.OK), "the readiness probe checks the database");
            Assert.That(version.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        });
    }

    [Test]
    public async Task ConnectionStringOfTheEnvironment_WinsOverDatabaseUrl()
    {
        // The factory gives the test database as ConnectionStrings:tabormatdb. Nothing listens on port 1: the host would not get a connection if it
        // took this URL.
        using var factory = new TabormatApiFactory(new Dictionary<string, string?>
        {
            ["DATABASE_URL"] = "postgresql://nobody:nothing@127.0.0.1:1/nothing",
            ["Frontend:BaseUrl"] = "https://app.tabormat.test",
            ["PublicUrls:Api"] = "https://app.tabormat.test",
        }, environment: "Production");

        var health = await factory.CreateClient().GetAsync("/health");

        Assert.That(health.StatusCode, Is.EqualTo(HttpStatusCode.OK));
    }
}
