using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting.Internal;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Npgsql;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Application.Demo;
using Tabormat.Application.Settings;
using Tabormat.Infrastructure.Backups;

namespace Tabormat.Api.IntegrationTests;

// The dump before migrations on PostgreSQL 17 (PreMigrationBackup with the pg_dump of the container), what the backups ask the database itself
// (NpgsqlBackupDatabase), and the start that stops when the dump fails, before it migrates anything.
public class PreMigrationBackupTests
{
    private static readonly ContainerPostgresClientTools Tools = new();

    private string _dataPath = null!;

    [SetUp]
    public void SetUp() => _dataPath = Path.Combine(Path.GetTempPath(), $"tabormat-it-premigration-{Guid.NewGuid():N}");

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(_dataPath))
        {
            Directory.Delete(_dataPath, recursive: true);
        }
    }

    private PreMigrationBackup Backup(FakeTimeProvider time, int retain = 5) => new(
        Options.Create(new BackupSettings { DumpBeforeMigrations = true, RetainBeforeMigrations = retain }),
        new HostingEnvironment { EnvironmentName = "Production" },
        new DemoMode(Options.Create(new DemoSettings())),
        new BackupPaths(
            Options.Create(new InstanceSettings { DataPath = _dataPath }),
            Options.Create(new FileStorageSettings { BasePath = Path.Combine(_dataPath, "uploads") }),
            new HostingEnvironment { EnvironmentName = "Production", ContentRootPath = _dataPath }),
        Tools,
        new NpgsqlBackupDatabase(),
        time,
        NullLogger<PreMigrationBackup>.Instance);

    [Test]
    public async Task ADatabaseWithMigrations_IsDumpedWholeUnderItsLastMigration_AndTheNewestStay()
    {
        await using var database = new IsolatedDatabase("premigration");
        using var factory = new TabormatApiFactory(new Dictionary<string, string?> { [database.Setting.Key] = database.Setting.Value });
        await factory.RegisterOrganizerAsync();
        var applied = (await factory.WithDbAsync(db => db.Database.GetAppliedMigrationsAsync())).ToList();
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 12, 12, 10, 15, 0, TimeSpan.Zero));
        var backup = Backup(time, retain: 2);

        var first = await backup.RunIfNeededAsync(applied, ["29991231000000_Next"], database.ConnectionString);
        for (var i = 0; i < 2; i++)
        {
            time.Advance(TimeSpan.FromMinutes(1));
            await backup.RunIfNeededAsync(applied, ["29991231000000_Next"], database.ConnectionString);
        }

        var contents = await Tools.ListAsync(Path.Combine(_dataPath, "backups", backup.List()[0].FileName));
        Assert.Multiple(() =>
        {
            Assert.That(Path.GetFileName(first), Is.EqualTo($"pre-migration-20261212T101500Z-{applied[^1]}.dump"));
            Assert.That(backup.List().Select(f => f.FileName), Is.EqualTo(new[]
            {
                $"pre-migration-20261212T101700Z-{applied[^1]}.dump",
                $"pre-migration-20261212T101600Z-{applied[^1]}.dump",
            }), "the two newest stay");
            Assert.That(contents, Does.Contain("TABLE DATA public Users"));
            Assert.That(contents, Does.Contain("TABLE DATA public __EFMigrationsHistory"));
        });
    }

    [Test]
    public async Task TheDatabase_AnswersTheQuestionsOfTheBackups()
    {
        await using var withAccounts = new IsolatedDatabase("backupdb_accounts");
        await using var withoutAccounts = new IsolatedDatabase("backupdb_noaccounts");
        await using var empty = new IsolatedDatabase("backupdb_empty");
        using var first = new TabormatApiFactory(new Dictionary<string, string?> { [withAccounts.Setting.Key] = withAccounts.Setting.Value });
        await first.RegisterOrganizerAsync();
        using var second = new TabormatApiFactory(new Dictionary<string, string?> { [withoutAccounts.Setting.Key] = withoutAccounts.Setting.Value });
        second.CreateClient();
        await using (var admin = new NpgsqlConnection(PostgresContainer.ConnectionString))
        {
            await admin.OpenAsync();
            await new NpgsqlCommand($"CREATE DATABASE \"{empty.Name}\"", admin).ExecuteNonQueryAsync();
        }

        var known = (await first.WithDbAsync(db => db.Database.GetAppliedMigrationsAsync())).Last();
        var database = new NpgsqlBackupDatabase();
        var server = await database.ServerVersionAsync(withAccounts.ConnectionString, CancellationToken.None);
        var last = await database.LastMigrationAsync(withAccounts.ConnectionString, CancellationToken.None);
        var noMigrations = await database.LastMigrationAsync(empty.ConnectionString, CancellationToken.None);
        var size = await database.SizeBytesAsync(withAccounts.ConnectionString, CancellationToken.None);
        var states = new[]
        {
            await database.StateAsync(withAccounts.ConnectionString, CancellationToken.None),
            await database.StateAsync(withoutAccounts.ConnectionString, CancellationToken.None),
            await database.StateAsync(empty.ConnectionString, CancellationToken.None),
        };
        var missing = new NpgsqlConnectionStringBuilder(empty.ConnectionString) { Database = $"missing_{Guid.NewGuid():N}" }.ConnectionString;
        var failure = (await Assert.ThrowsAsync<PostgresException>(() => database.StateAsync(missing, CancellationToken.None)))!;

        Assert.Multiple(() =>
        {
            Assert.That(server.Major, Is.EqualTo(17));
            Assert.That(last, Is.EqualTo(known));
            Assert.That(noMigrations, Is.Null);
            Assert.That(size, Is.GreaterThan(0));
            Assert.That(states, Is.EqualTo(new[] { RestoreTargetState.HasData, RestoreTargetState.NoAccounts, RestoreTargetState.Empty }));
            Assert.That(failure.SqlState, Is.EqualTo(PostgresErrorCodes.InvalidCatalogName), "a missing database says so");
        });
    }

    // The emptying of a database for a restore ends the connections to it (a running application), and only to it.
    [Test]
    public async Task Clearing_EmptiesTheDatabase_AndEndsOnlyItsConnections()
    {
        await using var cleared = new IsolatedDatabase("backupdb_cleared");
        await using var other = new IsolatedDatabase("backupdb_other");
        using var first = new TabormatApiFactory(new Dictionary<string, string?> { [cleared.Setting.Key] = cleared.Setting.Value });
        await first.RegisterOrganizerAsync();
        using var second = new TabormatApiFactory(new Dictionary<string, string?> { [other.Setting.Key] = other.Setting.Value });
        await second.RegisterOrganizerAsync();
        await using var open = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(cleared.ConnectionString) { Pooling = false }.ConnectionString);
        await open.OpenAsync();
        await using var openOther = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(other.ConnectionString) { Pooling = false }.ConnectionString);
        await openOther.OpenAsync();
        var database = new NpgsqlBackupDatabase();

        await database.ClearAsync(cleared.ConnectionString, CancellationToken.None);

        var state = await database.StateAsync(cleared.ConnectionString, CancellationToken.None);
        await Assert.CatchAsync<Exception>(async () => await new NpgsqlCommand("SELECT 1", open).ExecuteScalarAsync(), "its connection was ended");
        var otherAccounts = await new NpgsqlCommand("SELECT count(*) FROM \"Users\"", openOther).ExecuteScalarAsync();

        Assert.Multiple(() =>
        {
            Assert.That(state, Is.EqualTo(RestoreTargetState.Empty));
            Assert.That(otherAccounts, Is.EqualTo(1L), "another database lives on");
        });
    }

    // Program: the dump comes before Database.Migrate(); when it fails, the start stops and the database keeps its migrations as they were. The history
    // is made to say an older migration was applied and the newest one waits (the build may have a single migration, so the older one is made up); the
    // made-up row sorts before every real one, so the check is that the waiting migration is still missing, not which row is the last.
    [Test]
    public async Task AFailedDumpBeforeMigrations_StopsTheStart_BeforeAnyMigration()
    {
        await using var database = new IsolatedDatabase("premigration_fail");
        string lastMigration;
        using (var first = new TabormatApiFactory(new Dictionary<string, string?> { [database.Setting.Key] = database.Setting.Value }))
        {
            await first.RegisterOrganizerAsync();
            lastMigration = (await first.WithDbAsync(db => db.Database.GetAppliedMigrationsAsync())).Last();
        }

        NpgsqlConnection.ClearAllPools();
        await using (var connection = new NpgsqlConnection(database.ConnectionString))
        {
            await connection.OpenAsync();
            await new NpgsqlCommand(
                $"DELETE FROM \"__EFMigrationsHistory\" WHERE \"MigrationId\" = '{lastMigration}'; " +
                "INSERT INTO \"__EFMigrationsHistory\" (\"MigrationId\", \"ProductVersion\") VALUES ('20000101000000_Earlier', '10.0.0')",
                connection).ExecuteNonQueryAsync();
        }

        using var second = new TabormatApiFactory(
            new Dictionary<string, string?> { [database.Setting.Key] = database.Setting.Value, ["Backups:DumpBeforeMigrations"] = "true" },
            services => services.Replace(ServiceDescriptor.Singleton<IPostgresClientTools>(new FailingTools())));

        var failure = Assert.Catch(() => second.CreateClient());

        var chain = new List<Exception>();
        for (var e = failure; e is not null; e = e.InnerException)
        {
            chain.Add(e);
        }

        var history = new List<string>();
        await using (var connection = new NpgsqlConnection(database.ConnectionString))
        {
            await connection.OpenAsync();
            await using var reader = await new NpgsqlCommand("SELECT \"MigrationId\" FROM \"__EFMigrationsHistory\"", connection).ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                history.Add(reader.GetString(0));
            }
        }

        Assert.Multiple(() =>
        {
            Assert.That(chain.OfType<PreMigrationBackupException>().SingleOrDefault()?.Message ?? string.Join(" <- ", chain.Select(e => $"{e.GetType().Name}: {e.Message}")),
                Does.Contain("Backups__DumpBeforeMigrations=false"));
            Assert.That(history, Does.Not.Contain(lastMigration), "the pending migration was not applied");
            Assert.That(history, Does.Contain("20000101000000_Earlier"), "the history is as it was before the start");
        });
    }

    private sealed class FailingTools : IPostgresClientTools
    {
        public Task DumpAsync(string connectionString, string outputPath, CancellationToken cancellationToken) =>
            throw new PostgresToolException("pg_dump", 1, "pg_dump: error: connection to server failed");

        public Task RestoreAsync(string connectionString, string dumpPath, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<string>> ListMigrationsAsync(string dumpPath, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<string> DumpVersionAsync(CancellationToken cancellationToken) => Task.FromResult("pg_dump (PostgreSQL) 17.7");
    }
}
