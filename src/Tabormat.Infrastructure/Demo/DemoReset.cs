using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using Tabormat.Application.Security;
using Tabormat.Application.Settings;
using Tabormat.Infrastructure.Backups;
using Tabormat.Infrastructure.Data;

namespace Tabormat.Infrastructure.Demo;

/// <summary>
/// The nightly reset of the public demo: <c>dotnet Tabormat.Api.dll demo-reset</c> (in compose <c>docker compose run --rm tabormat demo-reset</c>, with the
/// container of the app stopped, so no process keeps its caches, singletons or sign-ins of the old data). It drops everything in the database and the
/// uploaded files and seeds the demo data again; the keys of the instance (<c>secrets.json</c>) and its backups stay. Only on a demo
/// (<c>Demo:Enabled</c>) whose accounts are all in the demo domain, or over an empty database. It writes only counts to the log, never a password or a name.
/// </summary>
public static class DemoReset
{
    public const string CommandName = "demo-reset";

    public const int Done = 0;

    public const int Failed = 1;

    public const int NotDemo = 2;

    public const int ForeignData = 3;

    public static async Task<int> RunAsync(IServiceProvider services, CancellationToken cancellationToken = default)
    {
        var logger = services.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(DemoReset).FullName!);
        try
        {
            if (!services.GetRequiredService<IOptions<DemoSettings>>().Value.Enabled)
            {
                logger.LogError("demo-reset: Demo__Enabled is off, so this is no demo; nothing was changed");
                return NotDemo;
            }

            var environment = services.GetRequiredService<IHostEnvironment>();
            var dataPath = InstanceSettings.ResolveDataPath(services.GetRequiredService<IOptions<InstanceSettings>>().Value.DataPath, environment.ContentRootPath);
            var uploadsPath = Path.GetFullPath(services.GetRequiredService<IOptions<FileStorageSettings>>().Value.BasePath);
            if (IsSameOrInside(dataPath, uploadsPath))
            {
                logger.LogError("demo-reset: the folder of the uploads holds the data folder with the keys of the instance; nothing was changed");
                return Failed;
            }

            await using (var scope = services.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<TabormatDbContext>();
                // Nothing is checked over a database that does not answer, so nothing may change either (not even the uploads).
                if (!await db.Database.CanConnectAsync(cancellationToken))
                {
                    logger.LogError("demo-reset: the database does not answer; nothing was changed");
                    return Failed;
                }

                if ((await MigrationHistory.AppliedAsync(db.Database, cancellationToken)).Count > 0)
                {
                    var (users, foreign) = await DemoStartup.CountUsersAsync(db, cancellationToken);
                    if (foreign > 0)
                    {
                        logger.LogError(
                            "demo-reset: {Foreign} of {Users} accounts are outside the demo domain, so the database is no demo; nothing was changed",
                            foreign, users);
                        return ForeignData;
                    }
                }
                else if (await CountTablesAsync(db, cancellationToken) is var tables and > 0)
                {
                    // Tables without the migrations of Tabormat: a connection string that points to the database of something else.
                    logger.LogError("demo-reset: the database has {Tables} tables but no migrations of Tabormat, so it is no demo; nothing was changed", tables);
                    return ForeignData;
                }

                await db.Database.ExecuteSqlRawAsync("DROP SCHEMA public CASCADE; CREATE SCHEMA public;", cancellationToken);
            }

            NpgsqlConnection.ClearAllPools();
            var files = ClearFolder(uploadsPath);
            if (Directory.Exists(dataPath))
            {
                File.Delete(Path.Combine(dataPath, SetupTokenStore.FileName));
            }

            logger.LogInformation("demo-reset: the database was dropped and {Files} uploaded files deleted", files);

            await using (var scope = services.CreateAsyncScope())
            {
                await MigrationHistory.MigrateAsync(scope.ServiceProvider.GetRequiredService<TabormatDbContext>().Database, cancellationToken);
                await scope.ServiceProvider.GetRequiredService<DemoSeeder>().SeedAsync(cancellationToken);
            }

            logger.LogInformation("demo-reset: done");
            return Done;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "demo-reset failed");
            return Failed;
        }
    }

    // The history of the migrations does not count: a reset that ended between the history table and the first migration leaves only an empty one.
    private static Task<int> CountTablesAsync(TabormatDbContext db, CancellationToken cancellationToken) =>
        db.Database.SqlQuery<int>(
                $"SELECT count(*)::int AS \"Value\" FROM information_schema.tables WHERE table_schema = 'public' AND table_name <> {PostgresToolCommands.MigrationsHistoryTable}")
            .SingleAsync(cancellationToken);

    /// <summary>Deletes what is in <paramref name="folder"/> and keeps the folder (a volume can be mounted there); returns how many files were deleted.</summary>
    private static int ClearFolder(string folder)
    {
        var directory = new DirectoryInfo(folder);
        if (!directory.Exists)
        {
            return 0;
        }

        var files = directory.EnumerateFiles("*", SearchOption.AllDirectories).Count();
        foreach (var entry in directory.EnumerateFileSystemInfos())
        {
            if (entry is DirectoryInfo subfolder && subfolder.LinkTarget is null)
            {
                subfolder.Delete(recursive: true);
            }
            else
            {
                entry.Delete();
            }
        }

        return files;
    }

    private static bool IsSameOrInside(string path, string folder)
    {
        var relative = Path.GetRelativePath(folder, path);
        return relative == "." || (!relative.StartsWith("..", StringComparison.Ordinal) && !Path.IsPathRooted(relative));
    }
}
