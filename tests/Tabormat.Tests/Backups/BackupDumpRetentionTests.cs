using Microsoft.Extensions.Logging;
using Tabormat.Infrastructure.Backups;
using Tabormat.Tests.TestDoubles;

namespace Tabormat.Tests.Backups;

/// <summary>
/// The age of the dumps the application leaves in its folder of backups (<see cref="BackupDumpRetention"/>): a dump before migrations or before a restore is a whole
/// copy of the database, children's data included, so none lives past <see cref="BackupDumpRetention.MaxAge"/>, the newest one neither; the age is read from the
/// name, and every other file of the folder stays.
/// </summary>
[TestFixture]
public class BackupDumpRetentionTests
{
    private static readonly DateTime Now = new(2026, 12, 12, 10, 15, 0, DateTimeKind.Utc);

    private BackupSandbox _sandbox = null!;
    private RecordingLogger<BackupDumpRetention> _logger = null!;

    [SetUp]
    public void SetUp()
    {
        _sandbox = new BackupSandbox();
        _sandbox.Paths.EnsureFolder();
        _logger = new RecordingLogger<BackupDumpRetention>();
    }

    [TearDown]
    public void TearDown() => _sandbox.Dispose();

    private string Write(string fileName)
    {
        var path = Path.Combine(_sandbox.Paths.Folder, fileName);
        File.WriteAllText(path, "dump");
        return fileName;
    }

    private static string Stamp(DateTime at) => at.ToString("yyyyMMdd'T'HHmmss'Z'", System.Globalization.CultureInfo.InvariantCulture);

    private IEnumerable<string> Left() => Directory.EnumerateFiles(_sandbox.Paths.Folder).Select(Path.GetFileName)!;

    [Test]
    public void DumpsBeforeMigrationsAndBeforeARestore_OlderThanTheLimit_AreDeleted_TheNewestToo()
    {
        var cutoff = Now - BackupDumpRetention.MaxAge;
        var oldMigration = Write($"pre-migration-{Stamp(cutoff.AddMinutes(-1))}-20261211180525_Initial.dump");
        var oldMigrationWithoutId = Write($"pre-migration-{Stamp(cutoff.AddDays(-30))}.dump");
        var oldRestore = Write($"pre-restore-{Stamp(cutoff.AddSeconds(-1))}.dump");
        var freshMigration = Write($"pre-migration-{Stamp(cutoff.AddMinutes(1))}-20261212091946_InstanceAudit.dump");
        var freshRestore = Write($"pre-restore-{Stamp(Now)}.dump");

        var deleted = new BackupDumpRetention(_sandbox.Paths, _logger).DeleteOlderThan(cutoff);

        Assert.Multiple(() =>
        {
            Assert.That(deleted, Is.EqualTo(3));
            Assert.That(Left(), Is.EquivalentTo(new[] { freshMigration, freshRestore }));
            Assert.That(_logger.At(LogLevel.Information).Select(entry => entry.Message), Has.Some.Contain(oldMigration)
                .And.Some.Contain(oldMigrationWithoutId).And.Some.Contain(oldRestore));
        });
    }

    [Test]
    public void EveryOtherFileOfTheFolder_Stays_HoweverOld()
    {
        var old = Stamp(Now.AddYears(-2));
        string[] others =
        [
            Write($"backup-{old}.zip"),
            Write($"pre-migration-{old}.dump.bak"),
            Write($"pre-restore-{old}-nekdo.dump"),
            Write($"pre-migration-nekdy.dump"),
            Write($"{old}.dump"),
        ];
        File.SetLastWriteTimeUtc(Path.Combine(_sandbox.Paths.Folder, others[0]), Now.AddYears(-2));

        var deleted = new BackupDumpRetention(_sandbox.Paths, _logger).DeleteOlderThan(Now - BackupDumpRetention.MaxAge);

        Assert.Multiple(() =>
        {
            Assert.That(deleted, Is.Zero);
            Assert.That(Left(), Is.EquivalentTo(others));
        });
    }

    [Test]
    public void NoFolder_IsNothingToDelete()
    {
        Directory.Delete(_sandbox.Paths.Folder);

        Assert.That(new BackupDumpRetention(_sandbox.Paths, _logger).DeleteOlderThan(Now), Is.Zero);
    }
}
