using System.IO.Compression;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Security;
using Tabormat.Infrastructure.Backups;
using Tabormat.Shared.Enums;

namespace Tabormat.Tests.Backups;

/// <summary>
/// The backup ZIP: what <see cref="BackupArchiveWriter"/> puts in (the dump stored, the uploads, the effective keys, the manifest last) and what
/// <see cref="BackupArchiveReader"/> lets through to a restore (only the entries of the format, no path out of the root of the uploads).
/// </summary>
[TestFixture]
public class BackupArchiveTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 12, 10, 15, 0, TimeSpan.Zero);

    private BackupSandbox _sandbox = null!;
    private FakePostgresClientTools _tools = null!;
    private FakeBackupDatabase _database = null!;

    [SetUp]
    public void SetUp()
    {
        _sandbox = new BackupSandbox();
        _tools = new FakePostgresClientTools();
        _database = new FakeBackupDatabase();
    }

    [TearDown]
    public void TearDown() => _sandbox.Dispose();

    private BackupArchiveWriter Writer(InstanceSecretsSource source = InstanceSecretsSource.File) => new(
        _tools,
        _database,
        _sandbox.Paths,
        Mock.Of<IAppVersion>(v => v.Version == "1.2.3" && v.GitSha == "abc1234"),
        Mock.Of<IInstanceSecrets>(s => s.Source == source && s.JwtSecret == "jwt-ze-zalohy" && s.MailSecretsKey == "klic-posty-ze-zalohy"),
        _sandbox.Configuration(),
        new FakeTimeProvider(Now),
        NullLogger<BackupArchiveWriter>.Instance);

    [Test]
    public async Task TheZip_HoldsTheDumpStored_TheUploads_TheKeys_AndTheManifestLast()
    {
        _sandbox.Upload("organizers/1/logo.png", "obrazek");
        _sandbox.Upload("invoices/2026/f1.pdf", "faktura");
        using var output = new AsyncOnlyStream();

        var info = await Writer().WriteAsync(output, CancellationToken.None);

        await using var zip = new ZipArchive(new MemoryStream(output.ToArray()), ZipArchiveMode.Read);
        var names = zip.Entries.Select(e => e.FullName).ToList();
        var dump = zip.GetEntry(BackupArchiveReader.DatabaseEntry)!;
        var manifest = BackupManifest.Parse(await Text(zip, BackupManifest.EntryName));
        var keys = InstanceSecretsFile.Parse(await Text(zip, BackupArchiveReader.SecretsEntry));
        Assert.Multiple(() =>
        {
            Assert.That(names, Is.EquivalentTo(new[]
            {
                "database.dump", "uploads/organizers/1/logo.png", "uploads/invoices/2026/f1.pdf", "secrets.json", "manifest.json",
            }));
            Assert.That(names[0], Is.EqualTo("database.dump"));
            Assert.That(names[^1], Is.EqualTo("manifest.json"), "the manifest counts the entries before it");
            Assert.That(dump.CompressedLength, Is.EqualTo(dump.Length), "the dump is compressed already, it is stored");
            Assert.That(dump.Length, Is.EqualTo(_tools.DumpContent.Length));
            Assert.That(manifest.Format, Is.EqualTo("tabormat-backup"));
            Assert.That(manifest.FormatVersion, Is.EqualTo(1));
            Assert.That(manifest.CreatedAt, Is.EqualTo(Now.UtcDateTime));
            Assert.That(manifest.AppVersion, Is.EqualTo("1.2.3"));
            Assert.That(manifest.GitSha, Is.EqualTo("abc1234"));
            Assert.That(manifest.LastMigration, Is.EqualTo("20261211180525_Initial"));
            Assert.That(manifest.PostgresServerVersion, Does.StartWith("17.7"));
            Assert.That(manifest.PgDumpVersion, Does.StartWith("pg_dump (PostgreSQL) 17"));
            Assert.That(manifest.SecretsSource, Is.EqualTo(InstanceSecretsSource.File));
            Assert.That(manifest.FileCount, Is.EqualTo(5));
            Assert.That(keys.JwtSecret, Is.EqualTo("jwt-ze-zalohy"));
            Assert.That(keys.MailSecretsKey, Is.EqualTo("klic-posty-ze-zalohy"));
            Assert.That(info, Is.EqualTo(new BackupArchiveInfo(output.Length, 5, InstanceSecretsSource.File)));
        });
    }

    [Test]
    public async Task TheManifest_WritesTheSourceOfTheKeysInLowercase()
    {
        using var output = new AsyncOnlyStream();

        await Writer(InstanceSecretsSource.Environment).WriteAsync(output, CancellationToken.None);

        await using var zip = new ZipArchive(new MemoryStream(output.ToArray()), ZipArchiveMode.Read);
        using var json = JsonDocument.Parse(await Text(zip, BackupManifest.EntryName));
        Assert.That(json.RootElement.GetProperty("secretsSource").GetString(), Is.EqualTo("environment"));
    }

    // With the uploads in the data folder itself (FileStorage:BasePath = Instance:DataPath) the keys (secrets.json and the keys of DataProtection), the token
    // of the setup and the backups stay out.
    [Test]
    public async Task TheFilesOfTheDataFolder_AreNotUploads()
    {
        using var sandbox = new BackupSandbox(uploadsInDataPath: true);
        sandbox.Upload("logo.png", "obrazek");
        sandbox.Upload("secrets.json", "{}");
        sandbox.Upload("setup-token", "token");
        sandbox.Upload("keys/dataprotection/key-1.xml", "<key />");
        sandbox.Upload("backups/pre-migration-20261201T000000Z.dump", "PGDMP");
        var writer = new BackupArchiveWriter(_tools, _database, sandbox.Paths, Mock.Of<IAppVersion>(), Mock.Of<IInstanceSecrets>(),
            sandbox.Configuration(), new FakeTimeProvider(Now), NullLogger<BackupArchiveWriter>.Instance);
        using var output = new AsyncOnlyStream();

        await writer.WriteAsync(output, CancellationToken.None);

        await using var zip = new ZipArchive(new MemoryStream(output.ToArray()), ZipArchiveMode.Read);
        Assert.That(zip.Entries.Select(e => e.FullName).Where(n => n.StartsWith("uploads/", StringComparison.Ordinal)), Is.EqualTo(new[] { "uploads/logo.png" }));
    }

    [Test]
    public async Task OneBackupAtATime_TheSecondIsRefusedWhileTheFirstRuns()
    {
        _tools.DumpGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var writer = Writer();
        using var first = new AsyncOnlyStream();
        var running = writer.WriteAsync(first, CancellationToken.None);
        await _tools.DumpStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));

        await Assert.ThrowsAsync<BackupInProgressException>(() => writer.WriteAsync(new AsyncOnlyStream(), CancellationToken.None));

        _tools.DumpGate.SetResult();
        await running;
        await Assert.DoesNotThrowAsync(() => writer.WriteAsync(new AsyncOnlyStream(), CancellationToken.None), "the next one runs after the first ended");
    }

    [Test]
    public async Task TheTemporaryDump_IsDeleted_AfterTheBackup_AndAfterAFailure()
    {
        await Writer().WriteAsync(new AsyncOnlyStream(), CancellationToken.None);
        _tools.Failure = new PostgresToolException("pg_dump", 1, "pg_dump: error: connection failed");

        await Assert.ThrowsAsync<PostgresToolException>(() => Writer().WriteAsync(new AsyncOnlyStream(), CancellationToken.None));

        Assert.That(Directory.EnumerateFileSystemEntries(_sandbox.Paths.Folder), Is.Empty);
    }

    [Test]
    public async Task AServerNewerThanPgDump_IsRefusedBeforeTheDump()
    {
        _database.Server = new PostgresServerVersion("18.1", 18);

        await Assert.ThrowsAsync<PostgresVersionException>(() => Writer().WriteAsync(new AsyncOnlyStream(), CancellationToken.None));

        Assert.That(_tools.Dumps, Is.Empty);
    }

    [Test]
    public async Task TheReader_OpensWhatTheWriterWrote()
    {
        _sandbox.Upload("organizers/1/logo.png", "obrazek");
        var path = Path.Combine(_sandbox.Root, "zaloha.zip");
        await using (var file = File.Create(path))
        {
            await Writer().WriteAsync(file, CancellationToken.None);
        }

        await using var reader = await BackupArchiveReader.OpenAsync(path, CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(reader.Manifest.AppVersion, Is.EqualTo("1.2.3"));
            Assert.That(reader.Uploads.Select(u => u.RelativePath), Is.EqualTo(new[] { "organizers/1/logo.png" }));
            Assert.That(reader.Secrets!.MailSecretsKey, Is.EqualTo("klic-posty-ze-zalohy"));
            Assert.That(reader.Database.Length, Is.EqualTo(_tools.DumpContent.Length));
        });
    }

    [TestCase("uploads/../secrets.json")]
    [TestCase("uploads/a/../../x")]
    [TestCase("uploads//etc/passwd")]
    [TestCase("uploads/./x")]
    [TestCase("uploads/a\\..\\..\\x")]
    [TestCase("uploads/C:/x")]
    [TestCase("uploads/a\u0001b")]
    public async Task AnEntryThatLeavesTheRootOfTheUploads_IsRefused(string name)
    {
        var zip = TestZip.Write(_sandbox.Root, ("manifest.json", TestZip.Manifest()), ("database.dump", "PGDMP"), (name, "x"));

        var failure = await Refused(zip);

        Assert.That(failure.Message, Does.Contain("mimo složku souborů"));
    }

    [TestCase("/etc/passwd")]
    [TestCase("../outside")]
    [TestCase("setup-token")]
    [TestCase("backups/pre-migration-20261201T000000Z.dump")]
    public async Task AnEntryOutsideTheFormat_IsRefused(string name)
    {
        var zip = TestZip.Write(_sandbox.Root, ("manifest.json", TestZip.Manifest()), ("database.dump", "PGDMP"), (name, "x"));

        var failure = await Refused(zip);

        Assert.That(failure.Message, Does.Contain("do zálohy nepatří"));
    }

    [Test]
    public async Task AnEntryTwice_IsRefused()
    {
        var zip = TestZip.Write(_sandbox.Root,
            ("manifest.json", TestZip.Manifest()), ("database.dump", "PGDMP"), ("uploads/a.png", "1"), ("uploads/a.png", "2"));

        var failure = await Refused(zip);

        Assert.That(failure.Message, Does.Contain("dvakrát"));
    }

    [Test]
    public async Task AFolderEntry_CarriesNothing()
    {
        var zip = TestZip.Write(_sandbox.Root, ("manifest.json", TestZip.Manifest()), ("database.dump", "PGDMP"), ("uploads/a/", ""), ("uploads/a/b.png", "1"));

        await using var reader = await BackupArchiveReader.OpenAsync(zip, CancellationToken.None);

        Assert.That(reader.Uploads.Select(u => u.RelativePath), Is.EqualTo(new[] { "a/b.png" }));
    }

    [Test]
    public async Task AZipWithoutTheDumpOrTheManifest_IsRefused()
    {
        var withoutDump = TestZip.Write(_sandbox.Root, ("manifest.json", TestZip.Manifest()));
        var withoutManifest = TestZip.Write(_sandbox.Root, ("database.dump", "PGDMP"));

        Assert.That((await Refused(withoutDump)).Message, Does.Contain("database.dump"));
        Assert.That((await Refused(withoutManifest)).Message, Does.Contain("manifest.json"));
    }

    [Test]
    public async Task ANewerFormatOrAForeignManifest_IsRefusedWithTheReason()
    {
        var newer = TestZip.Write(_sandbox.Root, ("manifest.json", TestZip.Manifest(formatVersion: 2)), ("database.dump", "PGDMP"));
        var foreign = TestZip.Write(_sandbox.Root, ("manifest.json", TestZip.Manifest(format: "jina-aplikace")), ("database.dump", "PGDMP"));
        var broken = TestZip.Write(_sandbox.Root, ("manifest.json", "{"), ("database.dump", "PGDMP"));

        Assert.That((await Refused(newer)).Message, Does.Contain("verze 2"));
        Assert.That((await Refused(foreign)).Message, Does.Contain("není záloha Tabormatu"));
        Assert.That((await Refused(broken)).Message, Does.Contain("není záloha Tabormatu"));
    }

    [Test]
    public async Task AFileThatIsNoZip_IsRefused()
    {
        var path = Path.Combine(_sandbox.Root, "x.zip");
        File.WriteAllText(path, "PK\u0003\u0004 not really");

        await Refused(path);
    }

    [Test]
    public void TheManifest_RoundTrips()
    {
        var manifest = new BackupManifest
        {
            CreatedAt = Now.UtcDateTime,
            AppVersion = "1.2.3",
            GitSha = "abc",
            LastMigration = null,
            PostgresServerVersion = "17.7",
            PgDumpVersion = "pg_dump (PostgreSQL) 17.7",
            SecretsSource = InstanceSecretsSource.Environment,
            FileCount = 3,
        };

        Assert.That(BackupManifest.Parse(manifest.ToJson()), Is.EqualTo(manifest));
    }

    private static async Task<BackupFormatException> Refused(string path) =>
        (await Assert.ThrowsAsync<BackupFormatException>(() => BackupArchiveReader.OpenAsync(path, CancellationToken.None)))!;

    private static async Task<string> Text(ZipArchive zip, string name)
    {
        await using var stream = await zip.GetEntry(name)!.OpenAsync();
        using var reader = new StreamReader(stream);
        return await reader.ReadToEndAsync();
    }

    /// <summary>The body of a response of Kestrel: it cannot seek and throws on a synchronous write or flush (AllowSynchronousIO is off).</summary>
    private sealed class AsyncOnlyStream : Stream
    {
        private readonly MemoryStream _buffer = new();

        public byte[] ToArray() => _buffer.ToArray();

        public override bool CanRead => false;

        public override bool CanSeek => false;

        public override bool CanWrite => true;

        public override long Length => _buffer.Length;

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) =>
            _buffer.WriteAsync(buffer, cancellationToken);

        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            _buffer.WriteAsync(buffer, offset, count, cancellationToken);

        public override Task FlushAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public override void Write(byte[] buffer, int offset, int count) =>
            throw new InvalidOperationException("Synchronous operations are disallowed.");

        public override void Flush() => throw new InvalidOperationException("Synchronous operations are disallowed.");

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();
    }
}
