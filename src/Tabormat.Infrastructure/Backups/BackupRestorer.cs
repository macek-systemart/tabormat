using System.Globalization;
using Microsoft.Extensions.Configuration;
using Npgsql;
using Tabormat.Application.Security;
using Tabormat.Shared;
using Tabormat.Shared.Enums;

namespace Tabormat.Infrastructure.Backups;

/// <summary>What the restore was told: replace existing data, the migrations this build knows (a newer one = a backup from a newer version).</summary>
public sealed record RestoreOptions(bool Force, IReadOnlyCollection<string> KnownMigrations);

/// <summary>The exit codes of the command <c>restore</c>: 0 restored, 1 failed, 2 refused (nothing was changed).</summary>
public static class RestoreExitCodes
{
    public const int Restored = 0;
    public const int Failed = 1;
    public const int Refused = 2;
}

/// <summary>
/// The restore of a backup into the database and the data folder of this instance (the command <c>restore</c> of the image). It takes the ZIP of the
/// application or a bare <c>pg_dump -Fc</c> (only the database). Every check comes before the first change, so a refusal (exit 2) leaves everything as it
/// was: the format, a migration newer than this build, a key of the mail passwords in the environment other than the backup's, a database with accounts
/// or uploaded files without <c>--force</c>, the free space. Then a database that is not empty is dumped (<c>pre-restore-*.dump</c>, when it has accounts)
/// and emptied, the dump restored in one transaction, the uploads replaced, <c>secrets.json</c> written (0600) and the token of the setup removed; the
/// application is restarted afterwards. The whole error output of <c>pg_restore</c> goes only to the console of this command, never to a log.
/// </summary>
public sealed class BackupRestorer(
    IPostgresClientTools tools,
    IBackupDatabase database,
    BackupPaths paths,
    IConfiguration configuration,
    TimeProvider timeProvider)
{
    public const string SafetyDumpPrefix = "pre-restore-";

    private static readonly byte[] ZipMagic = "PK\u0003\u0004"u8.ToArray();
    private static readonly byte[] DumpMagic = "PGDMP"u8.ToArray();

    private enum InputKind
    {
        Unknown,
        Zip,
        Dump,
    }

    /// <summary>Restores <paramref name="inputPath"/>; messages for the administrator go to <paramref name="output"/>, problems to <paramref name="error"/>.</summary>
    /// <returns>An exit code of <see cref="RestoreExitCodes"/>.</returns>
    public async Task<int> RestoreAsync(string inputPath, RestoreOptions options, TextWriter output, TextWriter error, CancellationToken cancellationToken)
    {
        string? safetyDump = null;
        var changed = false;
        try
        {
            var kind = await SniffAsync(inputPath, cancellationToken);
            if (kind == InputKind.Unknown)
            {
                throw new RestoreRefusedException("Soubor není záloha aplikace (ZIP stažený v aplikaci) ani dump databáze (pg_dump -Fc).");
            }

            await using var archive = kind == InputKind.Zip ? await BackupArchiveReader.OpenAsync(inputPath, cancellationToken) : null;
            var connectionString = configuration.GetConnectionString("tabormatdb")
                                   ?? throw new InvalidOperationException("ConnectionStrings:tabormatdb is not configured.");

            // --- checks: nothing is changed before all of them pass ---
            string? lastMigration;
            if (archive is not null)
            {
                lastMigration = archive.Manifest.LastMigration;
                output.WriteLine(
                    $"Záloha z {archive.Manifest.CreatedAt.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)} UTC, verze aplikace {archive.Manifest.AppVersion}, " +
                    $"{PluralForms.Format(archive.Uploads.Count, "soubor", "soubory", "souborů")}.");
            }
            else
            {
                lastMigration = (await tools.ListMigrationsAsync(inputPath, cancellationToken)).Max(StringComparer.Ordinal);
                output.WriteLine("Dump databáze (pg_dump -Fc): obnoví se jen databáze, soubory a klíče ne.");
            }

            if (lastMigration is not null && !options.KnownMigrations.Contains(lastMigration))
            {
                var version = archive is null ? string.Empty : $" ({archive.Manifest.AppVersion})";
                throw new RestoreRefusedException(
                    $"Záloha je z novější verze aplikace{version}: obsahuje migraci {lastMigration}, kterou tato verze nezná. " +
                    "Nainstalujte aspoň verzi, ze které záloha je, a obnovu spusťte v ní.");
            }

            CheckMailKey(archive);

            RestoreTargetState state;
            try
            {
                state = await database.StateAsync(connectionString, cancellationToken);
            }
            catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.InvalidCatalogName)
            {
                throw new RestoreFailedException(
                    $"Databáze {new NpgsqlConnectionStringBuilder(connectionString).Database} neexistuje. Založte ji (prázdnou) a obnovu spusťte znovu.");
            }

            if (state == RestoreTargetState.HasData && !options.Force)
            {
                throw new RestoreRefusedException(
                    "Databáze už obsahuje účty nebo jiná data. Obnova je nahradí: spusťte ji s --force (předtím se databáze uloží do " +
                    $"{BackupPaths.FolderName}/{SafetyDumpPrefix}*.dump v datové složce).");
            }

            foreach (var upload in archive?.Uploads ?? [])
            {
                UploadTarget(upload);
            }

            if (archive is not null && HasUploads() && !options.Force)
            {
                throw new RestoreRefusedException(
                    $"Složka souborů {paths.UploadsRoot} není prázdná. Obnova její obsah nahradí soubory ze zálohy: spusťte ji s --force.");
            }

            var databaseSize = state == RestoreTargetState.HasData ? await database.SizeBytesAsync(connectionString, cancellationToken) : 0;
            CheckSpace(archive, databaseSize);

            // The dump goes to a file of its own: pg_restore reads a file.
            string dumpPath;
            string? extracted = null;
            if (archive is not null)
            {
                extracted = paths.NewTemporaryFile(".dump");
                await using (var source = await archive.Database.OpenAsync(cancellationToken))
                await using (var target = new FileStream(extracted, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true))
                {
                    await source.CopyToAsync(target, cancellationToken);
                }

                dumpPath = extracted;
            }
            else
            {
                dumpPath = inputPath;
            }

            try
            {
                if (state == RestoreTargetState.HasData)
                {
                    output.WriteLine("Ukládám současnou databázi…");
                    safetyDump = await SafetyDumpAsync(connectionString, cancellationToken);
                    output.WriteLine($"Současná databáze je uložená v {safetyDump}.");
                }

                // --- from here the instance changes ---
                output.WriteLine("Obnovuji databázi…");
                if (state != RestoreTargetState.Empty)
                {
                    changed = true;
                    await database.ClearAsync(connectionString, cancellationToken);
                }

                changed = true;
                await tools.RestoreAsync(connectionString, dumpPath, cancellationToken);
            }
            finally
            {
                if (extracted is not null)
                {
                    BackupPaths.TryDelete(extracted);
                }
            }

            if (archive is not null)
            {
                output.WriteLine($"Obnovuji soubory do {paths.UploadsRoot}…");
                if (options.Force)
                {
                    ClearUploads();
                }

                await ExtractUploadsAsync(archive, cancellationToken);
                if (archive.Secrets is not null)
                {
                    InstanceSecretsFile.Write(paths.SecretsFile, archive.Secrets);
                    output.WriteLine($"Klíče instance jsou v {paths.SecretsFile}.");
                }

                var configuredJwt = configuration["JwtSettings:SecretKey"];
                if (!string.IsNullOrWhiteSpace(configuredJwt) && !string.IsNullOrWhiteSpace(archive.Secrets?.JwtSecret) &&
                    configuredJwt.Trim() != archive.Secrets.JwtSecret.Trim())
                {
                    output.WriteLine(
                        "Prostředí nastavuje jiný podpisový klíč přihlášení (JWT_SECRET, JwtSettings__SecretKey), než nese záloha: po restartu se všichni " +
                        "musí znovu přihlásit. Data to neovlivní.");
                }

                if (archive.Manifest.SecretsSource == InstanceSecretsSource.Environment)
                {
                    output.WriteLine(
                        "Zdrojová instance měla klíče v proměnných prostředí. Když je tato instance nastavuje (JWT_SECRET, MAIL_SECRETS_KEY), " +
                        "musí mít hodnoty ze zálohy (secrets.json v ZIPu); bez nich platí secrets.json v datové složce.");
                }
            }

            BackupPaths.TryDelete(paths.SetupTokenFile);
            // The backup does not know what was erased after it was made: an erased parent is back with the e-mail, the password and the drafts.
            var since = archive is not null
                ? $"po {archive.Manifest.CreatedAt.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)} UTC"
                : "po pořízení zálohy";
            output.WriteLine(
                $"Účty a údaje smazané {since} (výmaz rodiče, smazání účtu) se obnovou vrátily: smažte je znovu, " +
                "výmaz na žádost (čl. 17 GDPR) platí i pro obnovenou zálohu.");
            // Nor what was revoked after it: a key of the REST API revoked because it leaked would work again.
            output.WriteLine($"Klíče API odvolané {since} po obnově znovu platí: odvolejte je na stránce REST API.");
            output.WriteLine("Obnova je hotová. Restartujte aplikaci.");
            return RestoreExitCodes.Restored;
        }
        catch (RestoreRefusedException ex)
        {
            await error.WriteLineAsync($"Obnova odmítnuta: {ex.Message}");
            await error.WriteLineAsync("Nic se nezměnilo.");
            return RestoreExitCodes.Refused;
        }
        catch (BackupFormatException ex)
        {
            await error.WriteLineAsync($"Obnova odmítnuta: {ex.Message}");
            await error.WriteLineAsync("Nic se nezměnilo.");
            return RestoreExitCodes.Refused;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await error.WriteLineAsync($"Obnova selhala: {Describe(ex)}");
            if (ex is PostgresToolException { FullOutput.Length: > 0 } tool)
            {
                // The whole output of the tool, here only (a console the administrator reads): it can quote the data of a failed row.
                await error.WriteLineAsync($"--- výstup {Path.GetFileName(tool.Tool)} ---");
                await error.WriteLineAsync(tool.FullOutput.TrimEnd());
            }

            await error.WriteLineAsync(!changed
                ? "Nic se nezměnilo."
                : safetyDump is not null
                    ? $"Původní databáze je v {safetyDump}; vrátíte ji příkazem restore {safetyDump} --force."
                    : "Obnova skončila v půli; opravte příčinu a spusťte ji znovu s --force.");
            return RestoreExitCodes.Failed;
        }
    }

    private static string Describe(Exception ex) => ex switch
    {
        PostgresToolException { ExitCode: null } tool =>
            $"program {Path.GetFileName(tool.Tool)} nejde spustit (Backups__PgRestorePath, Backups__PgDumpPath).",
        PostgresToolException tool => $"{Path.GetFileName(tool.Tool)} skončil s kódem {tool.ExitCode}.",
        NpgsqlException or PostgresException => $"databáze: {ex.Message}",
        _ => ex.Message,
    };

    private static async Task<InputKind> SniffAsync(string path, CancellationToken cancellationToken)
    {
        if (!File.Exists(path))
        {
            throw new RestoreRefusedException($"Soubor {path} neexistuje.");
        }

        var head = new byte[5];
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 16, useAsync: true);
        var read = await stream.ReadAtLeastAsync(head, head.Length, throwOnEndOfStream: false, cancellationToken);
        if (read >= ZipMagic.Length && head.AsSpan(0, ZipMagic.Length).SequenceEqual(ZipMagic))
        {
            return InputKind.Zip;
        }

        return read >= DumpMagic.Length && head.AsSpan(0, DumpMagic.Length).SequenceEqual(DumpMagic) ? InputKind.Dump : InputKind.Unknown;
    }

    /// <summary>A key of the mail passwords the environment sets wins over <c>secrets.json</c>: when it is not the backup's, the stored passwords would not read.</summary>
    private void CheckMailKey(BackupArchiveReader? archive)
    {
        var configured = configuration["MailSecrets:Key"];
        var backup = archive?.Secrets?.MailSecretsKey;
        if (!string.IsNullOrWhiteSpace(configured) && !string.IsNullOrWhiteSpace(backup) && configured.Trim() != backup.Trim())
        {
            throw new RestoreRefusedException(
                "Prostředí nastavuje jiný klíč hesel pošty (MAIL_SECRETS_KEY, MailSecrets__Key), než jaký nese záloha, a uložená hesla k poště by " +
                "po obnově nešla přečíst. Nastavte ho na hodnotu MailSecretsKey ze souboru secrets.json v záloze (unzip -p záloha.zip secrets.json), " +
                "nebo proměnnou odeberte (pak platí klíč ze zálohy), a obnovu spusťte znovu.");
        }
    }

    private bool HasUploads() =>
        Directory.Exists(paths.UploadsRoot) && Directory.EnumerateFileSystemEntries(paths.UploadsRoot).Any(entry => !IsDataFolderOwn(entry));

    /// <summary>
    /// What the root of the uploads may hold that is no upload: the data folder itself (a root above it) and, with the uploads in the data folder, its
    /// keys (<c>secrets.json</c>, the keys of DataProtection), the token of the setup and the folder of the backups (with the dump of the replaced database).
    /// </summary>
    private bool IsDataFolderOwn(string path) => BackupPaths.IsInside(paths.DataPath, path) || paths.IsOwnFile(path);

    /// <summary>Where an upload of the backup goes; refused when it would leave the root or land on a file of the data folder.</summary>
    private string UploadTarget(BackupUpload upload)
    {
        var root = Path.GetFullPath(paths.UploadsRoot);
        var target = Path.GetFullPath(Path.Combine(root, upload.RelativePath.Replace('/', Path.DirectorySeparatorChar)));
        // The reader allows only plain names, this is the second lock of the same door.
        if (!BackupPaths.IsInside(target, root) || target == root || IsDataFolderOwn(target))
        {
            throw new BackupFormatException($"Položka uploads/{upload.RelativePath} míří mimo složku souborů, obnova ji odmítá.");
        }

        return target;
    }

    private void CheckSpace(BackupArchiveReader? archive, long databaseBytes)
    {
        var dataNeeds = (archive?.Database.Length ?? 0) + (long)(databaseBytes * PreMigrationBackup.SpaceFactor);
        var uploadsNeed = archive?.Uploads.Sum(upload => upload.Entry.Length) ?? 0;
        paths.EnsureFolder();
        Directory.CreateDirectory(paths.UploadsRoot);
        var dataFree = BackupPaths.FreeSpace(paths.Folder);
        var uploadsFree = BackupPaths.FreeSpace(paths.UploadsRoot);
        var sameDisk = dataFree is not null && uploadsFree is not null && dataFree == uploadsFree;
        if (sameDisk ? dataFree < dataNeeds + uploadsNeed : dataFree < dataNeeds || uploadsFree < uploadsNeed)
        {
            throw new RestoreFailedException(
                $"Na disku není dost místa: obnova potřebuje asi {PreMigrationBackup.Megabytes(dataNeeds + uploadsNeed)} MB " +
                $"(datová složka {paths.DataPath}, soubory {paths.UploadsRoot}).");
        }
    }

    private async Task<string> SafetyDumpAsync(string connectionString, CancellationToken cancellationToken)
    {
        var stamp = timeProvider.GetUtcNow().UtcDateTime.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);
        var target = Path.Combine(paths.Folder, $"{SafetyDumpPrefix}{stamp}.dump");
        var temporary = paths.NewTemporaryFile(".dump");
        try
        {
            await tools.DumpAsync(connectionString, temporary, cancellationToken);
            File.Move(temporary, target, overwrite: true);
            return target;
        }
        finally
        {
            BackupPaths.TryDelete(temporary);
        }
    }

    /// <summary>Empties the root of the uploads; the data folder stays where the root holds it.</summary>
    private void ClearUploads()
    {
        if (!Directory.Exists(paths.UploadsRoot))
        {
            return;
        }

        foreach (var entry in Directory.EnumerateFileSystemEntries(paths.UploadsRoot).ToList())
        {
            if (IsDataFolderOwn(entry))
            {
                continue;
            }

            if (Directory.Exists(entry) && !File.GetAttributes(entry).HasFlag(FileAttributes.ReparsePoint))
            {
                Directory.Delete(entry, recursive: true);
            }
            else
            {
                File.Delete(entry);
            }
        }
    }

    private async Task ExtractUploadsAsync(BackupArchiveReader archive, CancellationToken cancellationToken)
    {
        foreach (var upload in archive.Uploads)
        {
            var target = UploadTarget(upload);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            await using (var source = await upload.Entry.OpenAsync(cancellationToken))
            await using (var file = new FileStream(target, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true))
            {
                await source.CopyToAsync(file, cancellationToken);
            }

            File.SetLastWriteTimeUtc(target, upload.Entry.LastWriteTime.UtcDateTime);
        }
    }
}

/// <summary>The restore will not run (nothing was changed); the message says why and what to do.</summary>
public sealed class RestoreRefusedException(string message) : Exception(message);

/// <summary>The restore cannot run on this machine (no database, no space); nothing was changed.</summary>
public sealed class RestoreFailedException(string message) : Exception(message);
