using System.Runtime.Versioning;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Npgsql;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Security;
using Tabormat.Infrastructure.Backups;
using Tabormat.Shared.Enums;

namespace Tabormat.Tests.Backups;

/// <summary>
/// The restore (<see cref="BackupRestorer"/>) with the database and the tools faked: every refusal (exit 2) comes before the first change and leaves the
/// database, the uploads and the keys as they were; a database with accounts is dumped before it is replaced. The real PostgreSQL in
/// <c>BackupRestoreTests</c> (integration).
/// </summary>
[TestFixture]
public class BackupRestorerTests
{
    private const string Initial = "20261211180525_Initial";
    private static readonly DateTimeOffset Now = new(2026, 12, 12, 10, 15, 0, TimeSpan.Zero);

    private BackupSandbox _source = null!;
    private BackupSandbox _target = null!;
    private FakePostgresClientTools _tools = null!;
    private FakeBackupDatabase _database = null!;
    private StringWriter _output = null!;
    private StringWriter _error = null!;

    [SetUp]
    public void SetUp()
    {
        _source = new BackupSandbox();
        _target = new BackupSandbox();
        _tools = new FakePostgresClientTools();
        _database = new FakeBackupDatabase();
        _output = new StringWriter();
        _error = new StringWriter();
    }

    [TearDown]
    public void TearDown()
    {
        _source.Dispose();
        _target.Dispose();
        _output.Dispose();
        _error.Dispose();
    }

    /// <summary>A backup of the source sandbox as the writer makes it, with its keys.</summary>
    private async Task<string> BackupAsync(string? lastMigration = Initial, string mailKey = "klic-posty-ze-zalohy")
    {
        _source.Upload("organizers/1/logo.png", "logo ze zalohy");
        var database = new FakeBackupDatabase { LastMigration = lastMigration };
        var writer = new BackupArchiveWriter(_tools, database, _source.Paths,
            Mock.Of<IAppVersion>(v => v.Version == "1.2.3" && v.GitSha == "abc"),
            Mock.Of<IInstanceSecrets>(s => s.Source == InstanceSecretsSource.File && s.JwtSecret == "jwt-ze-zalohy" && s.MailSecretsKey == mailKey),
            _source.Configuration(), new FakeTimeProvider(Now), NullLogger<BackupArchiveWriter>.Instance);
        var path = Path.Combine(_source.Root, $"zaloha-{Guid.NewGuid():N}.zip");
        await using var file = File.Create(path);
        await writer.WriteAsync(file, CancellationToken.None);
        return path;
    }

    private Task<int> RestoreAsync(string input, bool force = false, string? configuredMailKey = null, params string[] known) =>
        new BackupRestorer(_tools, _database, _target.Paths, _target.Configuration(configuredMailKey), new FakeTimeProvider(Now))
            .RestoreAsync(input, new RestoreOptions(force, known.Length == 0 ? [Initial] : known), _output, _error, CancellationToken.None);

    private string[] TargetFiles() =>
        Directory.EnumerateFiles(_target.DataPath, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(_target.DataPath, f)).Order().ToArray();

    [Test]
    public async Task AZip_IntoANewInstance_RestoresTheDatabase_TheFiles_AndTheKeys()
    {
        var backup = await BackupAsync();
        await File.WriteAllTextAsync(_target.Paths.SetupTokenFile, "token-pruvodce");

        var exit = await RestoreAsync(backup);

        var keys = InstanceSecretsFile.Read(_target.Paths.SecretsFile);
        Assert.Multiple(() =>
        {
            Assert.That(exit, Is.EqualTo(RestoreExitCodes.Restored), _error.ToString());
            Assert.That(_tools.Restores.Single(), Is.EqualTo(_tools.DumpContent));
            Assert.That(_database.Clears, Is.Zero, "an empty database needs no emptying");
            Assert.That(File.ReadAllText(Path.Combine(_target.UploadsPath, "organizers", "1", "logo.png")), Is.EqualTo("logo ze zalohy"));
            Assert.That(keys.JwtSecret, Is.EqualTo("jwt-ze-zalohy"));
            Assert.That(keys.MailSecretsKey, Is.EqualTo("klic-posty-ze-zalohy"));
            Assert.That(File.Exists(_target.Paths.SetupTokenFile), Is.False, "the restored instance has its organizer, the setup is closed");
            Assert.That(TargetFiles(), Is.EqualTo(new[] { Path.Combine("uploads", "organizers", "1", "logo.png"), "secrets.json" }.Order()),
                "no temporary file is left");
            Assert.That(_output.ToString(), Does.Contain("Restartujte aplikaci"));
            Assert.That(_output.ToString(), Does.Contain("verze aplikace 1.2.3, 1 soubor."), "the count agrees with its noun");
            // An account erased after the backup was made is back with its e-mail, password and drafts: the owner must erase it again (GDPR art. 17).
            Assert.That(_output.ToString(), Does.Contain("Účty a údaje smazané po 2026-12-12 10:15 UTC (výmaz rodiče, smazání účtu) se obnovou vrátily"));
        });
    }

    [Test]
    [UnsupportedOSPlatform("windows")]
    public async Task TheRestoredKeys_AreReadableByTheirOwnerOnly()
    {
        Assume.That(OperatingSystem.IsWindows(), Is.False, "file modes are a Unix matter");

        await RestoreAsync(await BackupAsync());

        Assert.That(File.GetUnixFileMode(_target.Paths.SecretsFile), Is.EqualTo(UnixFileMode.UserRead | UnixFileMode.UserWrite));
    }

    // A fresh instance that started once has the tables of the application and no account: nothing to lose, no --force.
    [Test]
    public async Task AnInstanceWithoutAccounts_IsReplacedWithoutForce()
    {
        _database.State = RestoreTargetState.NoAccounts;

        var exit = await RestoreAsync(await BackupAsync());

        Assert.Multiple(() =>
        {
            Assert.That(exit, Is.EqualTo(RestoreExitCodes.Restored), _error.ToString());
            Assert.That(_database.Clears, Is.EqualTo(1));
            Assert.That(_tools.Dumps, Has.Count.EqualTo(1), "only the dump of the backup, no dump of an instance without accounts");
        });
    }

    [Test]
    public async Task ADatabaseWithData_IsRefusedWithoutForce_AndNothingChanges()
    {
        _database.State = RestoreTargetState.HasData;
        var backup = await BackupAsync();

        var exit = await RestoreAsync(backup);

        AssertRefused(exit, "--force");
    }

    [Test]
    public async Task UploadedFiles_AreRefusedWithoutForce_AndNothingChanges()
    {
        _target.Upload("organizers/9/logo.png", "jine logo");
        var backup = await BackupAsync();

        var exit = await RestoreAsync(backup);

        AssertRefused(exit, "nahradí soubory ze zálohy: spusťte ji s --force");
        Assert.That(File.ReadAllText(Path.Combine(_target.UploadsPath, "organizers", "9", "logo.png")), Is.EqualTo("jine logo"));
    }

    [Test]
    public async Task WithForce_TheDatabaseIsDumpedFirst_ThenReplaced_AndTheUploadsTooButTheDataFolderStays()
    {
        _database.State = RestoreTargetState.HasData;
        _target.Upload("organizers/9/logo.png", "jine logo");
        var backup = await BackupAsync();

        var exit = await RestoreAsync(backup, force: true);

        Assert.Multiple(() =>
        {
            Assert.That(exit, Is.EqualTo(RestoreExitCodes.Restored), _error.ToString());
            Assert.That(_database.Clears, Is.EqualTo(1));
            Assert.That(TargetFiles(), Is.EqualTo(new[]
            {
                Path.Combine("backups", "pre-restore-20261212T101500Z.dump"),
                "secrets.json",
                Path.Combine("uploads", "organizers", "1", "logo.png"),
            }.Order()));
            Assert.That(_output.ToString(), Does.Contain("pre-restore-20261212T101500Z.dump"));
        });
    }

    // FileStorage:BasePath = Instance:DataPath: the keys, the token and the backups are in the root of the uploads, a restore with --force keeps the
    // folder of the backups (with the dump of the replaced database) and the keys of DataProtection and writes the keys of the backup.
    [Test]
    public async Task WithTheUploadsInTheDataFolder_ForceKeepsItsOwnFiles()
    {
        using var target = new BackupSandbox(uploadsInDataPath: true);
        target.Upload("logo-stare.png", "stare");
        target.Upload("backups/pre-migration-20261201T000000Z.dump", "PGDMP");
        target.Upload("keys/dataprotection/key-1.xml", "<key />");
        _database.State = RestoreTargetState.HasData;
        var backup = await BackupAsync();

        var exit = await new BackupRestorer(_tools, _database, target.Paths, target.Configuration(), new FakeTimeProvider(Now))
            .RestoreAsync(backup, new RestoreOptions(true, [Initial]), _output, _error, CancellationToken.None);

        var files = Directory.EnumerateFiles(target.DataPath, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(target.DataPath, f)).Order();
        Assert.Multiple(() =>
        {
            Assert.That(exit, Is.EqualTo(RestoreExitCodes.Restored), _error.ToString());
            Assert.That(files, Is.EqualTo(new[]
            {
                Path.Combine("backups", "pre-migration-20261201T000000Z.dump"),
                Path.Combine("backups", "pre-restore-20261212T101500Z.dump"),
                Path.Combine("keys", "dataprotection", "key-1.xml"),
                Path.Combine("organizers", "1", "logo.png"),
                "secrets.json",
            }.Order()));
        });
    }

    // FileStorage:BasePath = Instance:DataPath on an instance that only started: its keys and its token are no uploads to protect with --force.
    [Test]
    public async Task WithTheUploadsInTheDataFolder_AnInstanceThatOnlyStarted_IsReplacedWithoutForce()
    {
        using var target = new BackupSandbox(uploadsInDataPath: true);
        target.Upload("secrets.json", "{}");
        target.Upload("setup-token", "token");
        target.Upload("keys/dataprotection/key-1.xml", "<key />");
        _database.State = RestoreTargetState.NoAccounts;
        var backup = await BackupAsync();

        var exit = await new BackupRestorer(_tools, _database, target.Paths, target.Configuration(), new FakeTimeProvider(Now))
            .RestoreAsync(backup, new RestoreOptions(false, [Initial]), _output, _error, CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(exit, Is.EqualTo(RestoreExitCodes.Restored), _error.ToString());
            Assert.That(File.Exists(Path.Combine(target.DataPath, "keys", "dataprotection", "key-1.xml")), Is.True);
        });
    }

    [Test]
    public async Task ABackupOfANewerVersion_IsRefused_WithTheVersionToInstall()
    {
        var backup = await BackupAsync(lastMigration: "20270101000000_Future");

        var exit = await RestoreAsync(backup);

        AssertRefused(exit, "1.2.3");
        Assert.That(_error.ToString(), Does.Contain("20270101000000_Future"));
    }

    [Test]
    public async Task AnotherKeyOfTheMailPasswordsInTheEnvironment_IsRefused_TheSameKeyIsNot()
    {
        var backup = await BackupAsync();

        var other = await RestoreAsync(backup, configuredMailKey: "jiny-klic");
        var refusal = _error.ToString();
        var same = await RestoreAsync(backup, configuredMailKey: "klic-posty-ze-zalohy");

        Assert.Multiple(() =>
        {
            Assert.That(other, Is.EqualTo(RestoreExitCodes.Refused));
            Assert.That(refusal, Does.Contain("MAIL_SECRETS_KEY"));
            Assert.That(refusal, Does.Not.Contain("klic-posty-ze-zalohy"), "a key is never printed");
            Assert.That(same, Is.EqualTo(RestoreExitCodes.Restored), _error.ToString());
        });
    }

    // Another signing key in the environment only signs everyone out: the restore goes on and says so.
    [Test]
    public async Task AnotherSigningKeyInTheEnvironment_IsOnlyAWarning()
    {
        var backup = await BackupAsync();

        var exit = await new BackupRestorer(_tools, _database, _target.Paths, _target.Configuration(jwtSecret: "jiny-podpisovy-klic"), new FakeTimeProvider(Now))
            .RestoreAsync(backup, new RestoreOptions(false, [Initial]), _output, _error, CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(exit, Is.EqualTo(RestoreExitCodes.Restored), _error.ToString());
            Assert.That(_output.ToString(), Does.Contain("znovu přihlásit"));
            Assert.That(_output.ToString(), Does.Not.Contain("jwt-ze-zalohy"), "a key is never printed");
        });
    }

    // The compose box passes MailSecrets__Key and JwtSettings__SecretKey as "" when .env leaves them out (keys of secrets.json).
    [Test]
    public async Task BlankKeysInTheEnvironment_AreNoKeys_TheBackupsKeysApply()
    {
        var backup = await BackupAsync();

        var exit = await new BackupRestorer(_tools, _database, _target.Paths, _target.Configuration(mailKey: " ", jwtSecret: ""), new FakeTimeProvider(Now))
            .RestoreAsync(backup, new RestoreOptions(false, [Initial]), _output, _error, CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(exit, Is.EqualTo(RestoreExitCodes.Restored), _error.ToString());
            Assert.That(_output.ToString(), Does.Not.Contain("znovu přihlásit"));
            Assert.That(InstanceSecretsFile.Read(_target.Paths.SecretsFile)?.MailSecretsKey, Is.EqualTo("klic-posty-ze-zalohy"));
        });
    }

    [Test]
    public async Task ABareDump_RestoresOnlyTheDatabase()
    {
        var dump = Path.Combine(_target.Root, "tabormat.dump");
        await File.WriteAllBytesAsync(dump, _tools.DumpContent);
        _tools.Migrations = [Initial];
        _database.State = RestoreTargetState.HasData;

        var exit = await RestoreAsync(dump, force: true);

        Assert.Multiple(() =>
        {
            Assert.That(exit, Is.EqualTo(RestoreExitCodes.Restored), _error.ToString());
            Assert.That(_tools.Restores.Single(), Is.EqualTo(_tools.DumpContent));
            Assert.That(File.Exists(_target.Paths.SecretsFile), Is.False, "a dump carries no keys");
            Assert.That(_output.ToString(), Does.Contain("Účty a údaje smazané po pořízení zálohy (výmaz rodiče, smazání účtu) se obnovou vrátily"));
        });
    }

    [Test]
    public async Task ABareDumpOfANewerVersion_IsRefused()
    {
        var dump = Path.Combine(_target.Root, "tabormat.dump");
        await File.WriteAllBytesAsync(dump, _tools.DumpContent);
        _tools.Migrations = [Initial, "20270101000000_Future"];

        AssertRefused(await RestoreAsync(dump), "novější verze");
    }

    [Test]
    public async Task AFileThatIsNoBackup_IsRefused()
    {
        var path = Path.Combine(_target.Root, "fotka.jpg");
        await File.WriteAllTextAsync(path, "ÿØ not a backup");

        AssertRefused(await RestoreAsync(path), "není záloha aplikace");
        AssertRefused(await RestoreAsync(Path.Combine(_target.Root, "neni.zip")), "neexistuje");
    }

    [Test]
    public async Task AMissingDatabase_FailsWithoutAChange()
    {
        _database.StateFailure = new PostgresException("database \"tabormat\" does not exist", "FATAL", "FATAL", PostgresErrorCodes.InvalidCatalogName);

        var exit = await RestoreAsync(await BackupAsync());

        Assert.Multiple(() =>
        {
            Assert.That(exit, Is.EqualTo(RestoreExitCodes.Failed));
            Assert.That(_error.ToString(), Does.Contain("neexistuje").And.Contain("Nic se nezměnilo"));
            Assert.That(_tools.Restores, Is.Empty);
        });
    }

    // The whole output of pg_restore goes to the console of the administrator (it can quote a row), and the way back to the dump of the old database.
    [Test]
    public async Task AFailedRestore_PrintsTheWholeOutput_AndTheWayBack()
    {
        _database.State = RestoreTargetState.HasData;
        var backup = await BackupAsync();
        _tools.RestoreFailure = new PostgresToolException("pg_restore", 1,
            "pg_restore: error: COPY failed for table \"ChildInfos\": ERROR:  bad\nCONTEXT:  COPY ChildInfos, line 1\n");

        var exit = await RestoreAsync(backup, force: true);

        var error = _error.ToString();
        Assert.Multiple(() =>
        {
            Assert.That(exit, Is.EqualTo(RestoreExitCodes.Failed));
            Assert.That(error, Does.Contain("CONTEXT:  COPY ChildInfos, line 1"));
            Assert.That(error, Does.Contain("restore " + Path.Combine(_target.Paths.Folder, "pre-restore-20261212T101500Z.dump") + " --force"));
            Assert.That(Directory.EnumerateFiles(_target.Paths.Folder), Has.Exactly(1).Items, "only the dump of the old database, no temporary file");
        });
    }

    private void AssertRefused(int exit, string reason)
    {
        Assert.Multiple(() =>
        {
            Assert.That(exit, Is.EqualTo(RestoreExitCodes.Refused), _error.ToString());
            Assert.That(_error.ToString(), Does.Contain(reason));
            Assert.That(_error.ToString(), Does.Contain("Nic se nezměnilo"));
            Assert.That(_database.Clears, Is.Zero);
            Assert.That(_tools.Restores, Is.Empty);
            Assert.That(File.Exists(_target.Paths.SecretsFile), Is.False);
            Assert.That(!Directory.Exists(_target.Paths.Folder) || !Directory.EnumerateFileSystemEntries(_target.Paths.Folder).Any(), Is.True,
                "no dump, no temporary file");
        });
    }
}
