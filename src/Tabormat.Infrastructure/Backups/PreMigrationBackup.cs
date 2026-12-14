using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Tabormat.Application.Demo;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Settings;

namespace Tabormat.Infrastructure.Backups;

/// <summary>
/// The dump of the database the start makes before it applies pending migrations (<c>Backups:DumpBeforeMigrations</c>): only when the database already
/// has migrations and more are waiting, never on an empty database. It goes to <c>&lt;DataPath&gt;/backups/pre-migration-&lt;UTC&gt;-&lt;last
/// migration&gt;.dump</c>, the newest <c>Backups:RetainBeforeMigrations</c> stay. A dump that fails stops the start
/// (<see cref="PreMigrationBackupException"/>): the application never upgrades a database it could not back up, unless the operator turns the dump off.
/// A demo (<c>Demo:Enabled</c>) is never dumped: its data are gone after the nightly reset, a dump would keep them.
/// </summary>
public sealed partial class PreMigrationBackup(
    IOptions<BackupSettings> settings,
    IHostEnvironment environment,
    IDemoMode demo,
    BackupPaths paths,
    IPostgresClientTools tools,
    IBackupDatabase database,
    TimeProvider timeProvider,
    ILogger<PreMigrationBackup> logger) : IPreMigrationBackups
{
    public const string FilePrefix = "pre-migration-";

    /// <summary>How much free space the dump needs next to it: the size of the database and a fifth more (a dump is usually far smaller).</summary>
    public const double SpaceFactor = 1.2;

    private const string Advice =
        " Aplikace databázi bez zálohy neaktualizuje a nespustí se. Po odstranění příčiny ji spusťte znovu, nebo vraťte předchozí verzi; " +
        "zálohu před migrací jde vědomě vypnout proměnnou Backups__DumpBeforeMigrations=false.";

    private readonly BackupSettings _settings = settings.Value;

    /// <summary>
    /// Dumps the database when <paramref name="applied"/> is not empty and <paramref name="pending"/> is not either and the dump is on. Returns the path of the
    /// dump, or null when none was needed. Temporary files of an interrupted backup or restore are removed first.
    /// </summary>
    /// <exception cref="PreMigrationBackupException">The dump failed; the start must stop.</exception>
    public async Task<string?> RunIfNeededAsync(
        IReadOnlyCollection<string> applied, IReadOnlyCollection<string> pending, string connectionString, CancellationToken cancellationToken = default)
    {
        paths.CleanTemporaryFiles();
        if (applied.Count == 0 || pending.Count == 0)
        {
            return null;
        }

        // A demo keeps nothing of its visitors past the nightly reset, so no dump of their data either (the reset leaves the backups folder alone).
        if (demo.IsEnabled)
        {
            logger.LogInformation("{Pending} pending migrations are applied without a dump before them: this is a demo", pending.Count);
            return null;
        }

        if (!_settings.DumpsBeforeMigrations(environment.EnvironmentName))
        {
            logger.LogWarning("{Pending} pending migrations are applied without a dump before them (Backups:DumpBeforeMigrations is off)", pending.Count);
            return null;
        }

        var fromMigration = applied.Max(StringComparer.Ordinal)!;
        logger.LogInformation("Dumping the database before {Pending} pending migrations (from {Migration})", pending.Count, fromMigration);
        string? temporary = null;
        try
        {
            var server = await database.ServerVersionAsync(connectionString, cancellationToken);
            var pgDump = await tools.DumpVersionAsync(cancellationToken);
            PostgresCompatibility.EnsureDumpable(server, pgDump);
            EnsureSpace(await database.SizeBytesAsync(connectionString, cancellationToken));

            temporary = paths.NewTemporaryFile(".dump");
            await tools.DumpAsync(connectionString, temporary, cancellationToken);
            var target = Path.Combine(paths.Folder, FileName(timeProvider.GetUtcNow().UtcDateTime, fromMigration));
            File.Move(temporary, target, overwrite: true);
            temporary = null;
            Prune();
            logger.LogInformation("Database dumped before the migrations to {File} ({Bytes} bytes)", Path.GetFileName(target), new FileInfo(target).Length);
            return target;
        }
        catch (PostgresToolException ex) when (ex.ExitCode is null)
        {
            throw new PreMigrationBackupException(
                $"Záloha databáze před migrací se nepovedla: program {Path.GetFileName(ex.Tool)} nejde spustit. Doinstalujte postgresql-client-17 " +
                "nebo zadejte cestu k pg_dump v Backups__PgDumpPath." + Advice, ex);
        }
        catch (PostgresToolException ex)
        {
            throw new PreMigrationBackupException(
                $"Záloha databáze před migrací se nepovedla: {Path.GetFileName(ex.Tool)} skončil s kódem {ex.ExitCode}, podrobnosti jsou v logu výše." + Advice, ex);
        }
        catch (PostgresVersionException ex)
        {
            throw new PreMigrationBackupException($"Záloha databáze před migrací se nepovedla. {ex.Message}" + Advice, ex);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new PreMigrationBackupException(
                $"Záloha databáze před migrací se nepovedla: do {paths.Folder} nejde zapsat ({ex.GetType().Name}). " +
                "Datová složka (Instance__DataPath, v kontejneru /data) musí být zapisovatelná." + Advice, ex);
        }
        finally
        {
            if (temporary is not null)
            {
                BackupPaths.TryDelete(temporary);
            }
        }
    }

    public IReadOnlyList<PreMigrationBackupFile> List()
    {
        if (!Directory.Exists(paths.Folder))
        {
            return [];
        }

        return Directory.EnumerateFiles(paths.Folder, FilePrefix + "*.dump")
            .Select(path => (Path: path, Parsed: Parse(Path.GetFileName(path))))
            .Where(file => file.Parsed is not null)
            .Select(file => new PreMigrationBackupFile(
                Path.GetFileName(file.Path), file.Parsed!.Value.CreatedAt, new FileInfo(file.Path).Length, file.Parsed.Value.FromMigration))
            .OrderByDescending(file => file.CreatedAt)
            .ThenByDescending(file => file.FileName, StringComparer.Ordinal)
            .ToList();
    }

    public Stream? OpenRead(string fileName)
    {
        // Only a name the folder lists: the name comes from a request.
        if (!List().Any(file => file.FileName == fileName))
        {
            return null;
        }

        try
        {
            return new FileStream(Path.Combine(paths.Folder, fileName), FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
    }

    /// <summary><c>pre-migration-20261212T101500Z-20261211180525_Initial.dump</c>; a migration id with other characters than letters, digits and <c>_</c> is left out.</summary>
    public static string FileName(DateTime createdAtUtc, string? fromMigration)
    {
        var stamp = createdAtUtc.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);
        return fromMigration is not null && MigrationId().IsMatch(fromMigration) ? $"{FilePrefix}{stamp}-{fromMigration}.dump" : $"{FilePrefix}{stamp}.dump";
    }

    private static (DateTime CreatedAt, string? FromMigration)? Parse(string fileName)
    {
        var match = DumpName().Match(fileName);
        if (!match.Success ||
            !DateTime.TryParseExact(match.Groups["stamp"].Value, "yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture,
                DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var createdAt))
        {
            return null;
        }

        return (createdAt, match.Groups["migration"].Success ? match.Groups["migration"].Value : null);
    }

    /// <summary>Keeps the newest <c>Backups:RetainBeforeMigrations</c> dumps before migrations; any other file of the folder stays.</summary>
    private void Prune()
    {
        foreach (var old in List().Skip(_settings.RetainBeforeMigrations))
        {
            BackupPaths.TryDelete(Path.Combine(paths.Folder, old.FileName));
            logger.LogInformation("Retention: the dump before migrations {File} was deleted", old.FileName);
        }
    }

    private void EnsureSpace(long databaseBytes)
    {
        paths.EnsureFolder();
        var needed = (long)(databaseBytes * SpaceFactor);
        var free = BackupPaths.FreeSpace(paths.Folder);
        if (free < needed)
        {
            throw new PreMigrationBackupException(
                $"Záloha databáze před migrací se nespustila: ve složce {paths.Folder} je volných {Megabytes(free.Value)} MB, " +
                $"záloha databáze o velikosti {Megabytes(databaseBytes)} MB potřebuje až {Megabytes(needed)} MB. Uvolněte místo (staré zálohy v této složce)." + Advice);
        }
    }

    internal static long Megabytes(long bytes) => (bytes + 1024 * 1024 - 1) / (1024 * 1024);

    [GeneratedRegex(@"^[0-9]{14}_[A-Za-z0-9_]+$")]
    private static partial Regex MigrationId();

    [GeneratedRegex(@"^pre-migration-(?<stamp>[0-9]{8}T[0-9]{6}Z)(?:-(?<migration>[0-9]{14}_[A-Za-z0-9_]+))?\.dump$")]
    private static partial Regex DumpName();
}

/// <summary>The dump before migrations failed and the start stops; the message says why and what to do (Czech, for the log of the start).</summary>
public sealed class PreMigrationBackupException(string message, Exception? inner = null) : Exception(message, inner);
