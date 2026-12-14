using Microsoft.Extensions.Hosting.Internal;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Tabormat.Application.Demo;
using Tabormat.Application.Settings;
using Tabormat.Infrastructure.Backups;
using Tabormat.Tests.TestDoubles;

namespace Tabormat.Tests.Backups;

/// <summary>
/// The dump before migrations (<see cref="PreMigrationBackup"/>): only a database that has migrations and waits for more, a dump that fails stops the start
/// with a Czech reason, the newest <c>Backups:RetainBeforeMigrations</c> stay and other files of the folder are left alone.
/// </summary>
[TestFixture]
public class PreMigrationBackupTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 12, 10, 15, 0, TimeSpan.Zero);
    private static readonly string[] Applied = ["20261101000000_Initial", "20261211180525_InstanceAudit"];
    private static readonly string[] Pending = ["20261220100000_Backups"];

    private BackupSandbox _sandbox = null!;
    private FakePostgresClientTools _tools = null!;
    private FakeBackupDatabase _database = null!;
    private FakeTimeProvider _time = null!;
    private RecordingLogger<PreMigrationBackup> _logger = null!;

    [SetUp]
    public void SetUp()
    {
        _sandbox = new BackupSandbox();
        _tools = new FakePostgresClientTools();
        _database = new FakeBackupDatabase();
        _time = new FakeTimeProvider(Now);
        _logger = new RecordingLogger<PreMigrationBackup>();
    }

    [TearDown]
    public void TearDown() => _sandbox.Dispose();

    private PreMigrationBackup Backup(bool? dump = null, int retain = 5, string environment = "Production", bool demo = false) => new(
        Options.Create(new BackupSettings { DumpBeforeMigrations = dump, RetainBeforeMigrations = retain }),
        new HostingEnvironment { EnvironmentName = environment },
        new DemoMode(Options.Create(new DemoSettings { Enabled = demo })),
        _sandbox.Paths,
        _tools,
        _database,
        _time,
        _logger);

    [Test]
    public async Task ADatabaseWithMigrations_ThatWaitsForMore_IsDumpedUnderTheNameOfItsLastMigration()
    {
        var path = await Backup().RunIfNeededAsync(Applied, Pending, BackupSandbox.ConnectionString);

        Assert.Multiple(() =>
        {
            Assert.That(Path.GetFileName(path), Is.EqualTo("pre-migration-20261212T101500Z-20261211180525_InstanceAudit.dump"));
            Assert.That(File.ReadAllBytes(path!), Is.EqualTo(_tools.DumpContent));
            Assert.That(Directory.EnumerateFiles(_sandbox.Paths.Folder), Is.EqualTo(new[] { path }), "no temporary file is left");
        });
    }

    [Test]
    public async Task ADemo_IsNotDumped_EvenWithTheDumpOn()
    {
        // The data of a demo are what visitors typed in since the last nightly reset, which promises they are gone by morning: a dump would keep them 90 days.
        var path = await Backup(dump: true, demo: true).RunIfNeededAsync(Applied, Pending, BackupSandbox.ConnectionString);

        Assert.Multiple(() =>
        {
            Assert.That(path, Is.Null);
            Assert.That(_tools.Dumps, Is.Empty);
            Assert.That(Directory.Exists(_sandbox.Paths.Folder) ? Directory.EnumerateFiles(_sandbox.Paths.Folder) : [], Is.Empty);
        });
    }

    [Test]
    public async Task AnEmptyDatabase_OrNothingPending_IsNotDumped()
    {
        var backup = Backup();

        var newDatabase = await backup.RunIfNeededAsync([], Pending, BackupSandbox.ConnectionString);
        var nothingToMigrate = await backup.RunIfNeededAsync(Applied, [], BackupSandbox.ConnectionString);

        Assert.Multiple(() =>
        {
            Assert.That(newDatabase, Is.Null);
            Assert.That(nothingToMigrate, Is.Null);
            Assert.That(_tools.Dumps, Is.Empty);
        });
    }

    [Test]
    public async Task TurnedOff_TheMigrationsRunWithoutADump_AndTheLogSaysSo()
    {
        var path = await Backup(dump: false).RunIfNeededAsync(Applied, Pending, BackupSandbox.ConnectionString);

        Assert.Multiple(() =>
        {
            Assert.That(path, Is.Null);
            Assert.That(_tools.Dumps, Is.Empty);
            Assert.That(_logger.At(LogLevel.Warning).Single().Message, Does.Contain("without a dump"));
        });
    }

    // The local environments (Development, E2E, IntegrationTests) do not dump unless told to.
    [Test]
    public async Task InADevelopmentEnvironment_TheDumpIsOffByDefault()
    {
        var byDefault = await Backup(environment: "Development").RunIfNeededAsync(Applied, Pending, BackupSandbox.ConnectionString);
        var turnedOn = await Backup(dump: true, environment: "Development").RunIfNeededAsync(Applied, Pending, BackupSandbox.ConnectionString);

        Assert.Multiple(() =>
        {
            Assert.That(byDefault, Is.Null);
            Assert.That(turnedOn, Is.Not.Null);
        });
    }

    [Test]
    public async Task AFailedDump_StopsTheStart_WithTheReasonAndTheWayOut()
    {
        _tools.Failure = new PostgresToolException("/usr/bin/pg_dump", 1, "pg_dump: error: connection to server failed");

        var failure = (await Assert.ThrowsAsync<PreMigrationBackupException>(() => Backup().RunIfNeededAsync(Applied, Pending, BackupSandbox.ConnectionString)))!;

        Assert.Multiple(() =>
        {
            Assert.That(failure.Message, Does.Contain("pg_dump skončil s kódem 1"));
            Assert.That(failure.Message, Does.Contain("Backups__DumpBeforeMigrations=false"));
            Assert.That(Directory.EnumerateFiles(_sandbox.Paths.Folder), Is.Empty, "the temporary dump is deleted");
        });
    }

    [Test]
    public async Task AMissingPgDump_SaysWhatToInstall()
    {
        _tools.Failure = new PostgresToolException("pg_dump", null, "No such file or directory");

        var failure = (await Assert.ThrowsAsync<PreMigrationBackupException>(() => Backup().RunIfNeededAsync(Applied, Pending, BackupSandbox.ConnectionString)))!;

        Assert.That(failure.Message, Does.Contain("postgresql-client-17").And.Contain("Backups__PgDumpPath"));
    }

    [Test]
    public async Task AServerNewerThanPgDump_StopsTheStart()
    {
        _database.Server = new PostgresServerVersion("18.1", 18);

        var failure = (await Assert.ThrowsAsync<PreMigrationBackupException>(() => Backup().RunIfNeededAsync(Applied, Pending, BackupSandbox.ConnectionString)))!;

        Assert.Multiple(() =>
        {
            Assert.That(failure.Message, Does.Contain("PostgreSQL 18"));
            Assert.That(_tools.Dumps, Is.Empty);
        });
    }

    [Test]
    public async Task TooLittleSpace_StopsTheStartBeforeTheDump()
    {
        _database.SizeBytes = long.MaxValue / 2;

        var failure = (await Assert.ThrowsAsync<PreMigrationBackupException>(() => Backup().RunIfNeededAsync(Applied, Pending, BackupSandbox.ConnectionString)))!;

        Assert.Multiple(() =>
        {
            Assert.That(failure.Message, Does.Contain("Uvolněte místo"));
            Assert.That(_tools.Dumps, Is.Empty);
        });
    }

    [Test]
    public async Task TheNewestDumpsStay_AndTheFilesOfOthersToo()
    {
        Directory.CreateDirectory(_sandbox.Paths.Folder);
        var foreign = new[] { "pre-restore-20261101T000000Z.dump", "pre-migration-moje.dump", "zaloha.zip" }
            .Select(name => Path.Combine(_sandbox.Paths.Folder, name)).ToList();
        foreach (var file in foreign)
        {
            await File.WriteAllTextAsync(file, "x");
        }

        var backup = Backup(retain: 3);
        for (var i = 0; i < 5; i++)
        {
            await backup.RunIfNeededAsync(Applied, Pending, BackupSandbox.ConnectionString);
            _time.Advance(TimeSpan.FromMinutes(1));
        }

        Assert.Multiple(() =>
        {
            Assert.That(backup.List().Select(f => f.FileName), Is.EqualTo(new[]
            {
                "pre-migration-20261212T101900Z-20261211180525_InstanceAudit.dump",
                "pre-migration-20261212T101800Z-20261211180525_InstanceAudit.dump",
                "pre-migration-20261212T101700Z-20261211180525_InstanceAudit.dump",
            }));
            Assert.That(foreign.All(File.Exists), Is.True);
        });
    }

    [Test]
    public async Task TheList_IsNewestFirst_WithTheMigration_AndOnlyItsNamesOpen()
    {
        var backup = Backup();
        await backup.RunIfNeededAsync(Applied, Pending, BackupSandbox.ConnectionString);
        await File.WriteAllTextAsync(Path.Combine(_sandbox.Paths.Folder, "jiny.dump"), "x");

        var list = backup.List();
        await using var opened = backup.OpenRead(list[0].FileName);

        Assert.Multiple(() =>
        {
            Assert.That(list.Single().CreatedAt, Is.EqualTo(Now.UtcDateTime));
            Assert.That(list.Single().FromMigration, Is.EqualTo("20261211180525_InstanceAudit"));
            Assert.That(list.Single().SizeBytes, Is.EqualTo(_tools.DumpContent.Length));
            Assert.That(opened, Is.Not.Null);
            Assert.That(backup.OpenRead("jiny.dump"), Is.Null, "not a dump before migrations");
            Assert.That(backup.OpenRead("../secrets.json"), Is.Null);
            Assert.That(backup.OpenRead("pre-migration-20261212T101500Z-../../secrets.json"), Is.Null);
        });
    }

    [Test]
    public async Task TheTemporaryFilesOfAnInterruptedRun_AreRemovedAtTheStart()
    {
        var left = _sandbox.Paths.NewTemporaryFile(".dump");

        await Backup().RunIfNeededAsync([], [], BackupSandbox.ConnectionString);

        Assert.That(File.Exists(left), Is.False);
    }

    [TestCase("20261211180525_InstanceAudit", "pre-migration-20261212T101500Z-20261211180525_InstanceAudit.dump")]
    [TestCase("20261211180525_Bad-Name", "pre-migration-20261212T101500Z.dump")]
    [TestCase(null, "pre-migration-20261212T101500Z.dump")]
    public void TheFileName_CarriesOnlyAPlainMigrationId(string? migration, string expected)
    {
        Assert.That(PreMigrationBackup.FileName(Now.UtcDateTime, migration), Is.EqualTo(expected));
    }
}
