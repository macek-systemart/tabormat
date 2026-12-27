using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Tabormat.Shared.DTOs;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Api.Startup;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Security;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Backups;
using Tabormat.Shared.Enums;
using Tabormat.Tests.TestDoubles;

namespace Tabormat.Api.IntegrationTests;

// The backup of an instance and its restore on PostgreSQL 17: the ZIP the application writes (IBackupArchiveWriter), restored by the command restore of
// the image (RestoreCommand) into an empty database and a clean data folder, and the instance that starts on it afterwards in Production without keys in
// its environment. pg_dump and pg_restore are the ones of the container of the tests (ContainerPostgresClientTools).
public class BackupRestoreTests
{
    private const string MailboxPassword = "Heslo-ke-schránce-ze-zálohy-1!";

    // Another key of the mail passwords than the one of the backup (32 bytes, base64), set by the environment of the restore.
    private static readonly string OtherMailKey = Convert.ToBase64String("jin-klic-posty-ze-prostredi-32b!"u8.ToArray());
    private static readonly ContainerPostgresClientTools Tools = new();

    private readonly List<string> _files = [];

    [TearDown]
    public void TearDown()
    {
        foreach (var path in _files)
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
            else if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }

    private static Action<IServiceCollection> ContainerTools => services => services.Replace(ServiceDescriptor.Singleton<IPostgresClientTools>(Tools));

    private static TabormatApiFactory Source(IsolatedDatabase database) =>
        new(new Dictionary<string, string?> { [database.Setting.Key] = database.Setting.Value }, ContainerTools);

    /// <summary>A host of the instance after the restore: Production, no keys in the environment (they are in secrets.json of the backup).</summary>
    private static TabormatApiFactory Restored(IsolatedDatabase database) => new(new Dictionary<string, string?>
    {
        [database.Setting.Key] = database.Setting.Value,
        ["Frontend:BaseUrl"] = "https://app.tabormat.test",
        ["PublicUrls:Api"] = "https://api.tabormat.test",
        ["JwtSettings:SecretKey"] = null,
        ["MailSecrets:Key"] = null,
    }, environment: "Production");

    private string TemporaryPath(string name)
    {
        var path = Path.Combine(Path.GetTempPath(), $"tabormat-it-{name}-{Guid.NewGuid():N}");
        _files.Add(path);
        return path;
    }

    private async Task<string> BackupAsync(TabormatApiFactory source)
    {
        var path = TemporaryPath("backup") + ".zip";
        _files.Add(path);
        await using var file = File.Create(path);
        await source.Services.GetRequiredService<IBackupArchiveWriter>().WriteAsync(file, CancellationToken.None);
        return path;
    }

    private static async Task CreateAsync(IsolatedDatabase database)
    {
        await using var admin = new NpgsqlConnection(PostgresContainer.ConnectionString);
        await admin.OpenAsync();
        await using var create = new NpgsqlCommand($"CREATE DATABASE \"{database.Name}\"", admin);
        await create.ExecuteNonQueryAsync();
    }

    private static async Task<T> QueryAsync<T>(IsolatedDatabase database, string sql)
    {
        await using var connection = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(database.ConnectionString) { Pooling = false }.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        return (T)(await command.ExecuteScalarAsync())!;
    }

    /// <summary>The command restore of the image on <paramref name="database"/> and the folders given, in Production.</summary>
    /// <remarks>With <paramref name="asDatabaseUrl"/> the database is named only by <c>DATABASE_URL</c>, as Railway and Render give it.</remarks>
    private static async Task<(int Exit, string Output, string Error)> RestoreAsync(
        IsolatedDatabase database, string dataPath, string uploadsPath, string input, bool force = false, string? mailKey = null, bool asDatabaseUrl = false)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var target = asDatabaseUrl ? new KeyValuePair<string, string?>("DATABASE_URL", DatabaseUrl(database)) : database.Setting;
        var host = new RestoreCommandHost(Stream.Null, output, error)
        {
            EnvironmentName = "Production",
            Configure = configuration => configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                [target.Key] = target.Value,
                ["Instance:DataPath"] = dataPath,
                ["FileStorage:BasePath"] = uploadsPath,
                ["MailSecrets:Key"] = mailKey,
            }),
            ConfigureServices = ContainerTools,
        };
        var exit = await RestoreCommand.RunAsync(force ? [input, "--force"] : [input], host, CancellationToken.None);
        return (exit, output.ToString(), error.ToString());
    }

    private static string DatabaseUrl(IsolatedDatabase database)
    {
        var builder = new NpgsqlConnectionStringBuilder(database.ConnectionString);
        return $"postgresql://{Uri.EscapeDataString(builder.Username!)}:{Uri.EscapeDataString(builder.Password!)}@{builder.Host}:{builder.Port}/{Uri.EscapeDataString(builder.Database!)}";
    }

    // Railway and Render name the database only by DATABASE_URL, and their shell runs the command restore of the image: it reads the database as the
    // application does (HostingDefaults), otherwise the restore of the guide of these hostings has no database to restore into.
    [Test]
    public async Task TheCommand_ReadsTheDatabaseUrlOfAHosting()
    {
        await using var sourceDatabase = new IsolatedDatabase("backup_url_source");
        await using var targetDatabase = new IsolatedDatabase("backup_url_target");
        using var source = Source(sourceDatabase);
        var organizer = await source.RegisterOrganizerAsync();
        var backup = await BackupAsync(source);
        await CreateAsync(targetDatabase);
        var dataPath = TemporaryPath("restore-url");

        var (exit, _, error) = await RestoreAsync(targetDatabase, dataPath, Path.Combine(dataPath, "uploads"), backup, asDatabaseUrl: true);

        Assert.That(exit, Is.EqualTo(RestoreExitCodes.Restored), error);
        Assert.That(await QueryAsync<long>(targetDatabase, $"SELECT count(*) FROM \"Users\" WHERE \"Id\" = '{organizer.UserId}'"), Is.EqualTo(1));
    }

    [Test]
    public async Task ABackup_RestoredIntoANewInstance_HasItsAccounts_ItsFiles_AndItsKeys()
    {
        await using var sourceDatabase = new IsolatedDatabase("backup_source");
        await using var targetDatabase = new IsolatedDatabase("backup_target");
        using var source = Source(sourceDatabase);
        var organizer = await source.RegisterReadyOrganizerAsync();
        var logo = TestImages.Png(40, 20);
        var logoUrl = $"/api/organizers/{organizer.OrganizerId}/logo";
        await CampFlow.EnsureAsync(await organizer.Client.PostAsync(logoUrl, Image(logo)), HttpStatusCode.OK, "upload logo");
        var storedLogo = await source.CreateClient().GetByteArrayAsync(logoUrl);
        var cipher = source.Services.GetRequiredService<ISecretProtector>().Encrypt(MailboxPassword);
        await source.WithDbAsync(async db =>
        {
            db.OrganizerMailboxes.Add(Mailbox(organizer.OrganizerId!.Value, cipher));
            await db.SaveChangesAsync();
        });
        var campId = await organizer.CreateOpenCampAsync();
        var parent = await source.RegisterParentAsync();
        var applicationId = await parent.SubmitNewApplicationAsync(campId);
        var messagesUrl = $"/api/applications/{applicationId}/conversation/messages";
        var map = TestImages.Png(28, 12);
        using var form = new MultipartFormDataContent
        {
            { new StringContent(Guid.NewGuid().ToString()), "clientMessageId" },
            { new ByteArrayContent(map), "attachments", "mapa.png" },
        };
        var sent = await parent.Client.PostAsync(messagesUrl, form);
        await CampFlow.EnsureAsync(sent, HttpStatusCode.OK, "send map");
        var message = (await sent.Content.ReadFromJsonAsync<ConversationMessageResponse>())!;
        var attachmentUrl = $"{messagesUrl}/{message.Id}/attachments/{message.Attachments.Single().Id}";
        var lastMigration = (await source.WithDbAsync(db => db.Database.GetAppliedMigrationsAsync())).Last();

        var backup = await BackupAsync(source);
        await CreateAsync(targetDatabase);
        using var target = Restored(targetDatabase);
        var (exit, output, error) = await RestoreAsync(targetDatabase, target.DataPath, target.UploadsPath, backup);

        Assert.That(exit, Is.EqualTo(RestoreExitCodes.Restored), error);
        var login = await target.LoginAsync(organizer.Email, Sessions.Password);
        var oldToken = target.CreateClient();
        oldToken.DefaultRequestHeaders.Authorization = organizer.Client.DefaultRequestHeaders.Authorization;
        var me = await oldToken.GetAsync("/api/auth/me");
        var restoredLogo = await target.CreateClient().GetByteArrayAsync(logoUrl);
        var restoredMap = await login.Client.GetByteArrayAsync(attachmentUrl);
        Assert.That(restoredMap, Is.EqualTo(map));
        var restoredCipher = await target.WithDbAsync(db => db.OrganizerMailboxes.AsNoTracking().Where(m => m.OrganizerId == organizer.OrganizerId).Select(m => m.PasswordCipher).SingleAsync());
        var application = await target.WithDbAsync(db => db.Applications.AsNoTracking().AnyAsync(a => a.Id == applicationId));
        await using var zip = await ZipFile.OpenReadAsync(backup);
        Assert.Multiple(() =>
        {
            Assert.That(output, Does.Contain("Restartujte aplikaci"));
            Assert.That(login.OrganizerId, Is.EqualTo(organizer.OrganizerId), "the password hash and the account came back");
            Assert.That(me.StatusCode, Is.EqualTo(HttpStatusCode.OK), "a token the source signed verifies: the signing key came back");
            Assert.That(restoredLogo, Is.EqualTo(storedLogo), "the uploaded file came back");
            Assert.That(target.Services.GetRequiredService<ISecretProtector>().Decrypt(restoredCipher!), Is.EqualTo(MailboxPassword),
                "the stored password of the mailbox reads: the key of the mail passwords came back");
            Assert.That(application, Is.True);
            Assert.That(File.Exists(Path.Combine(target.DataPath, "secrets.json")), Is.True);
            Assert.That(zip.Entries.Select(e => e.FullName), Does.Contain("database.dump").And.Contain("manifest.json").And.Contain("secrets.json"));
            Assert.That(zip.Entries.Count(e => e.FullName.StartsWith("uploads/", StringComparison.Ordinal)), Is.EqualTo(2), "the logo and the private map");
        });
        await using var manifestStream = await zip.GetEntry("manifest.json")!.OpenAsync();
        var manifest = BackupManifest.Parse(await new StreamReader(manifestStream).ReadToEndAsync());
        Assert.Multiple(() =>
        {
            Assert.That(manifest.LastMigration, Is.EqualTo(lastMigration));
            Assert.That(manifest.PostgresServerVersion, Does.StartWith("17."));
            Assert.That(manifest.PgDumpVersion, Does.Contain("(PostgreSQL) 17"));
        });
    }

    // Every refusal leaves the instance as it was; --force replaces it after a dump of the database it replaces, which pg_restore reads back.
    [Test]
    public async Task AnInstanceWithData_IsReplacedOnlyWithForce_AndItsDatabaseIsKeptFirst()
    {
        await using var database = new IsolatedDatabase("backup_force");
        using var source = Source(database);
        var kept = await source.RegisterOrganizerAsync();
        var backup = await BackupAsync(source);
        var later = await source.RegisterOrganizerAsync();
        var dataPath = TemporaryPath("restore-data");
        var uploadsPath = Path.Combine(dataPath, "uploads");
        var accountsBefore = await QueryAsync<long>(database, "SELECT count(*) FROM \"Users\"");

        var withoutForce = await RestoreAsync(database, dataPath, uploadsPath, backup);
        var otherMailKey = await RestoreAsync(database, dataPath, uploadsPath, backup, force: true, mailKey: OtherMailKey);
        var accountsAfterRefusals = await QueryAsync<long>(database, "SELECT count(*) FROM \"Users\"");
        var forced = await RestoreAsync(database, dataPath, uploadsPath, backup, force: true);

        var users = await QueryAsync<long>(database, $"SELECT count(*) FROM \"Users\" WHERE \"Id\" IN ('{kept.UserId}', '{later.UserId}')");
        var keptBack = await QueryAsync<long>(database, $"SELECT count(*) FROM \"Users\" WHERE \"Id\" = '{kept.UserId}'");
        var safetyDump = Directory.EnumerateFiles(Path.Combine(dataPath, BackupPaths.FolderName), "pre-restore-*.dump").Single();
        var contents = await Tools.ListAsync(safetyDump);
        Assert.Multiple(() =>
        {
            Assert.That(withoutForce.Exit, Is.EqualTo(RestoreExitCodes.Refused), withoutForce.Error);
            Assert.That(withoutForce.Error, Does.Contain("--force"));
            Assert.That(otherMailKey.Exit, Is.EqualTo(RestoreExitCodes.Refused), otherMailKey.Error);
            Assert.That(otherMailKey.Error, Does.Contain("MAIL_SECRETS_KEY"));
            Assert.That(accountsAfterRefusals, Is.EqualTo(accountsBefore), "a refusal changes nothing");
            Assert.That(forced.Exit, Is.EqualTo(RestoreExitCodes.Restored), forced.Error);
            Assert.That(keptBack, Is.EqualTo(1));
            Assert.That(users, Is.EqualTo(1), "the account made after the backup is gone");
            Assert.That(contents, Does.Contain("TABLE DATA public Users"), "the replaced database is in the dump before the restore");
            Assert.That(forced.Output, Does.Contain(safetyDump));
        });
    }

    // A dump with a migration this build does not know comes from a newer version: refused, read by the pg_restore of the image.
    [Test]
    public async Task ADumpOfANewerVersion_IsRefused()
    {
        await using var database = new IsolatedDatabase("backup_newer");
        await using var target = new IsolatedDatabase("backup_newer_target");
        using var source = Source(database);
        source.CreateClient();
        await source.WithDbAsync(db => db.Database.ExecuteSqlRawAsync(
            "INSERT INTO \"__EFMigrationsHistory\" (\"MigrationId\", \"ProductVersion\") VALUES ('29991231000000_Future', '99.0.0')"));
        var dump = TemporaryPath("newer") + ".dump";
        _files.Add(dump);
        await Tools.DumpAsync(database.ConnectionString, dump, CancellationToken.None);
        await CreateAsync(target);

        var (exit, _, error) = await RestoreAsync(target, TemporaryPath("newer-data"), TemporaryPath("newer-uploads"), dump);

        var relations = await QueryAsync<long>(target, "SELECT count(*) FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace WHERE n.nspname = 'public'");
        Assert.Multiple(() =>
        {
            Assert.That(exit, Is.EqualTo(RestoreExitCodes.Refused), error);
            Assert.That(error, Does.Contain("29991231000000_Future"));
            Assert.That(relations, Is.Zero, "the database stays empty");
        });
    }

    private static MultipartFormDataContent Image(byte[] bytes)
    {
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        return new MultipartFormDataContent { { file, "file", "logo.png" } };
    }

    private static OrganizerMailbox Mailbox(Guid organizerId, string cipher)
    {
        var now = DateTime.UtcNow;
        return new OrganizerMailbox
        {
            Id = Guid.NewGuid(),
            OrganizerId = organizerId,
            Protocol = MailboxProtocol.Imap,
            Host = "imap.example.test",
            Port = 993,
            Security = OwnSmtpSecurity.SslOnConnect,
            Username = "prihlasky@example.test",
            Folder = "INBOX",
            PasswordCipher = cipher,
            Enabled = false,
            CreatedAt = now,
            UpdatedAt = now,
        };
    }
}
