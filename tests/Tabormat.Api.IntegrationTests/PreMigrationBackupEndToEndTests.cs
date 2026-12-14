using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Infrastructure.Backups;
using Tabormat.Infrastructure.Data;
using Tabormat.Infrastructure.Migrations;

namespace Tabormat.Api.IntegrationTests;

// The dump before migrations from start to end: a database of the version before the audit of the instance (only Initial applied) is dumped by the start of
// the new version with pg_dump 17 of the container, and only then migrated. The dump is a whole custom-format dump of the old schema (pg_restore reads it).
public class PreMigrationBackupEndToEndTests
{
    private static readonly ContainerPostgresClientTools Tools = new();

    [Test]
    public async Task TheStartOfANewVersion_DumpsTheDatabaseOfTheOldOne_ThenMigratesIt()
    {
        await using var database = new IsolatedDatabase("premigration_e2e");
        var initial = typeof(Initial).GetCustomAttribute<MigrationAttribute>()!.Id;
        var instanceAudit = typeof(InstanceAudit).GetCustomAttribute<MigrationAttribute>()!.Id;
        await using (var old = new TabormatDbContext(new DbContextOptionsBuilder<TabormatDbContext>().UseNpgsql(database.ConnectionString).Options))
        {
            await old.GetService<IMigrator>().MigrateAsync(initial);
        }

        NpgsqlConnection.ClearAllPools();
        using var factory = new TabormatApiFactory(
            new Dictionary<string, string?> { [database.Setting.Key] = database.Setting.Value, ["Backups:DumpBeforeMigrations"] = "true" },
            services => services.Replace(ServiceDescriptor.Singleton<IPostgresClientTools>(Tools)));

        factory.CreateClient();

        var dumps = Directory.GetFiles(Path.Combine(factory.DataPath, "backups"), "pre-migration-*.dump");
        var applied = (await factory.WithDbAsync(db => db.Database.GetAppliedMigrationsAsync())).ToList();
        var contents = dumps.Length == 1 ? await Tools.ListAsync(dumps[0]) : string.Empty;
        Assert.Multiple(() =>
        {
            Assert.That(dumps.Select(Path.GetFileName), Has.Exactly(1).Match($"^pre-migration-[0-9]{{8}}T[0-9]{{6}}Z-{initial}\\.dump$"),
                "one dump, named after the last migration of the old version");
            Assert.That(applied, Does.Contain(instanceAudit), "migrated after the dump");
            Assert.That(contents, Does.Contain("TABLE DATA public __EFMigrationsHistory"));
            Assert.That(contents, Does.Not.Contain("InstanceAuditEntries"), "the dump holds the schema of the old version");
        });
    }
}
