using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Serilog.Core;
using Serilog.Events;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Api.IntegrationTests.Mcp;
using Tabormat.Infrastructure.Data;
using Tabormat.Infrastructure.Demo;

namespace Tabormat.Api.IntegrationTests;

// The first start of an instance and the demo reset over an empty database: the history of the migrations does not exist yet. Npgsql reads a missing
// history table and catches the error, but EF Core logs the failed command first (Error), so the operator of a healthy new instance would read an error.
public class EmptyDatabaseStartTests
{
    /// <summary>The empty database the server of an installation makes (POSTGRES_DB of the compose box): it exists and has no table.</summary>
    private static async Task CreateEmptyAsync(IsolatedDatabase database)
    {
        await using var admin = new NpgsqlConnection(PostgresContainer.ConnectionString);
        await admin.OpenAsync();
        await using var create = new NpgsqlCommand($"CREATE DATABASE \"{database.Name}\"", admin);
        await create.ExecuteNonQueryAsync();
    }

    private static List<string> Errors(IEnumerable<LogEvent> events) =>
        [.. events.Where(e => e.Level >= LogEventLevel.Error).Select(e => e.RenderMessage() + "\n" + e.Exception)];

    [TestCase(true, TestName = "TheFirstStart_OverAnEmptyDatabase_MigratesWithoutAnErrorInTheLog")]
    [TestCase(false, TestName = "TheFirstStart_WithoutTheDatabase_MigratesWithoutAnErrorInTheLog")]
    public async Task TheFirstStart_MigratesWithoutAnErrorInTheLog(bool databaseExists)
    {
        await using var database = new IsolatedDatabase("empty_start");
        if (databaseExists)
        {
            await CreateEmptyAsync(database);
        }

        var sink = new CapturingSink();
        using (var factory = new TabormatApiFactory(
                   new Dictionary<string, string?> { [database.Setting.Key] = database.Setting.Value },
                   services => services.AddSingleton<ILogEventSink>(sink)))
        {
            await using var scope = factory.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<TabormatDbContext>();
            Assert.That(await db.Database.GetPendingMigrationsAsync(), Is.Empty, "the start migrated the database");
        }

        Assert.That(Errors(sink.Events), Is.Empty);
    }

    [Test]
    public async Task TheDemoReset_OverAnEmptyDatabase_SeedsWithoutAnErrorInTheLog()
    {
        await using var database = new IsolatedDatabase("empty_demo_reset");
        var sink = new CapturingSink();
        using var demo = DemoSeederTests.DemoHost(database, configureServices: services => services.AddSingleton<ILogEventSink>(sink));
        _ = demo.Services;
        Assert.That(Directory.Exists(demo.DataPath), Is.False, "a data folder that was never written to is no reason to stop the reset halfway");
        // The database of a new demo, before its first reset: nothing in it.
        await using (var connection = new NpgsqlConnection(database.ConnectionString))
        {
            await connection.OpenAsync();
            await using var empty = new NpgsqlCommand("DROP SCHEMA public CASCADE; CREATE SCHEMA public;", connection);
            await empty.ExecuteNonQueryAsync();
        }

        NpgsqlConnection.ClearAllPools();
        var before = sink.Events.Count;

        var code = await DemoReset.RunAsync(demo.Services);

        Assert.Multiple(async () =>
        {
            Assert.That(code, Is.EqualTo(DemoReset.Done));
            Assert.That(Errors(sink.Events.Skip(before)), Is.Empty);
            Assert.That(await DemoSeederTests.CountAsync(demo), Is.EqualTo(DemoSeederTests.Expected), "the reset seeded the demo");
        });
    }

    // A reset that ended between the history table and the first migration left only the empty history: the next reset carries on, it is no foreign database.
    [Test]
    public async Task TheDemoReset_OverADatabaseWithOnlyTheEmptyHistory_Seeds()
    {
        await using var database = new IsolatedDatabase("history_only_demo_reset");
        using var demo = DemoSeederTests.DemoHost(database);
        _ = demo.Services;
        await using (var connection = new NpgsqlConnection(database.ConnectionString))
        {
            await connection.OpenAsync();
            await using var historyOnly = new NpgsqlCommand(
                "DROP SCHEMA public CASCADE; CREATE SCHEMA public; " +
                "CREATE TABLE \"__EFMigrationsHistory\" (\"MigrationId\" varchar(150) PRIMARY KEY, \"ProductVersion\" varchar(32) NOT NULL);",
                connection);
            await historyOnly.ExecuteNonQueryAsync();
        }

        NpgsqlConnection.ClearAllPools();

        var code = await DemoReset.RunAsync(demo.Services);

        Assert.That(code, Is.EqualTo(DemoReset.Done));
        Assert.That(await DemoSeederTests.CountAsync(demo), Is.EqualTo(DemoSeederTests.Expected));
    }
}
