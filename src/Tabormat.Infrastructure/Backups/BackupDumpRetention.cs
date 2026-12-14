using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;

namespace Tabormat.Infrastructure.Backups;

/// <summary>
/// The age limit of the dumps the application itself leaves in <c>&lt;DataPath&gt;/backups</c>: the one before migrations (<see cref="PreMigrationBackup.FilePrefix"/>)
/// and the one before a restore (<see cref="BackupRestorer.SafetyDumpPrefix"/>). Each is a whole copy of the database, personal data of children and of erased
/// accounts included, so none is kept longer than <see cref="MaxAge"/>, the newest one neither (a rollback that old would lose months of data anyway). The age is
/// read from the UTC stamp in the name; any other file of the folder stays, however old. The retention of the data runs it once a day.
/// </summary>
public sealed partial class BackupDumpRetention(BackupPaths paths, ILogger<BackupDumpRetention> logger)
{
    /// <summary>How long a dump before migrations or before a restore is kept.</summary>
    public static readonly TimeSpan MaxAge = TimeSpan.FromDays(90);

    /// <summary>Deletes the dumps made before <paramref name="cutoffUtc"/>; returns how many.</summary>
    public int DeleteOlderThan(DateTime cutoffUtc)
    {
        if (!Directory.Exists(paths.Folder))
        {
            return 0;
        }

        var deleted = 0;
        foreach (var path in Directory.EnumerateFiles(paths.Folder, "*.dump"))
        {
            var fileName = Path.GetFileName(path);
            var match = DumpName().Match(fileName);
            if (!match.Success ||
                !DateTime.TryParseExact(match.Groups["stamp"].Value, "yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture,
                    DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var createdAt) ||
                createdAt >= cutoffUtc)
            {
                continue;
            }

            BackupPaths.TryDelete(path);
            if (File.Exists(path))
            {
                logger.LogWarning("Retention: the dump {File} is older than {Days} days but could not be deleted", fileName, MaxAge.Days);
                continue;
            }

            deleted++;
            logger.LogInformation("Retention: the dump {File} is older than {Days} days and was deleted", fileName, MaxAge.Days);
        }

        return deleted;
    }

    [GeneratedRegex(@"^(?:pre-migration-(?<stamp>[0-9]{8}T[0-9]{6}Z)(?:-[0-9]{14}_[A-Za-z0-9_]+)?|pre-restore-(?<stamp>[0-9]{8}T[0-9]{6}Z))\.dump$")]
    private static partial Regex DumpName();
}
