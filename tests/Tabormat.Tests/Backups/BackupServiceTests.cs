using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Tabormat.Application.Authorization;
using Tabormat.Application.Demo;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Application.Services;
using Tabormat.Application.Settings;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Audit;
using Tabormat.Infrastructure.Backups;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;
using Tabormat.Tests.TestDoubles;

namespace Tabormat.Tests.Backups;

/// <summary>
/// The page of backups of the owner (<see cref="BackupService"/>): the admin is refused before anything else, a switched-off download (or the demo) before the
/// password, an empty password before it is checked; a wrong password is a 400 the audit records, a right one a one-time link the audit records too; the end
/// of a download is recorded with its size; the overview counts what the ZIP takes along.
/// </summary>
[TestFixture]
public class BackupServiceTests
{
    private const string Network = "203.0.113.7";
    private const string DumpName = "pre-migration-20261212T101500Z-20261211180525_Initial.dump";

    private InMemoryDb _db = null!;
    private BackupSandbox _sandbox = null!;
    private FakeTimeProvider _time = null!;
    private Mock<IPasswordConfirmationService> _password = null!;
    private FakePreMigrationBackups _preMigration = null!;
    private FakeBackupDatabase _database = null!;
    private BackupDownloadTokenStore _links = null!;
    private User _owner = null!;

    [SetUp]
    public async Task SetUp()
    {
        _db = new InMemoryDb();
        _sandbox = new BackupSandbox(uploadsInDataPath: true);
        _time = new FakeTimeProvider(new DateTimeOffset(2026, 12, 12, 10, 0, 0, TimeSpan.Zero));
        _password = new Mock<IPasswordConfirmationService>(MockBehavior.Strict);
        _preMigration = new FakePreMigrationBackups();
        _database = new FakeBackupDatabase();
        _links = new BackupDownloadTokenStore(_time);
        _owner = new User { Id = Guid.NewGuid(), Email = "majitel@tabormat.test", PasswordHash = "hash", Role = UserRole.Organizer };
        await _db.SeedAsync(_owner);
    }

    [TearDown]
    public void TearDown()
    {
        _db.Dispose();
        _sandbox.Dispose();
    }

    private BackupService Service(bool downloadEnabled = true, bool demo = false) => new(
        _db.Context,
        Options.Create(new BackupSettings { DownloadEnabled = downloadEnabled }),
        Mock.Of<IDemoMode>(d => d.IsEnabled == demo),
        _password.Object,
        new InstanceAuditService(_db.Context, _time),
        _preMigration,
        _database,
        _sandbox.Paths,
        Mock.Of<IInstanceSecrets>(s => s.Source == InstanceSecretsSource.Environment),
        _sandbox.Configuration(),
        _links);

    private void PasswordIs(PasswordConfirmationResult result) =>
        _password.Setup(p => p.ConfirmAsync(It.Is<User>(u => u.Id == _owner.Id), "heslo", Network, It.IsAny<CancellationToken>())).ReturnsAsync(result);

    private Task<List<InstanceAuditEntry>> AuditAsync() =>
        _db.ReadAsync(db => db.InstanceAuditEntries.OrderBy(e => e.CreatedAt).ToListAsync());

    private static CreateBackupDownloadLinkRequest Request(string? password = "heslo", string? file = null) =>
        new() { Password = password, PreMigrationFile = file };

    [Test]
    public async Task TheAdmin_IsRefusedFirst_AndNothingIsChecked()
    {
        var overview = await Service().GetOverviewAsync(Guid.NewGuid(), isAdmin: true);
        var link = await Service(downloadEnabled: false).CreateDownloadLinkAsync(Guid.NewGuid(), isAdmin: true, Request(password: null), Network);

        Assert.Multiple(async () =>
        {
            Assert.That((overview.Error, overview.StatusCode), Is.EqualTo((ResourceAccess.AdminCannotAct, 403)));
            Assert.That((link.Error, link.StatusCode), Is.EqualTo((ResourceAccess.AdminCannotAct, 403)), "before the switch and the empty password");
            Assert.That(await AuditAsync(), Is.Empty);
        });
    }

    [TestCase(false, false, TestName = "SwitchedOff")]
    [TestCase(true, true, TestName = "TheDemo")]
    public async Task ADownloadThatIsOff_IsRefusedBeforeThePassword(bool downloadEnabled, bool demo)
    {
        var service = Service(downloadEnabled, demo);

        var link = await service.CreateDownloadLinkAsync(_owner.Id, isAdmin: false, Request(password: null), Network);
        var overview = await service.GetOverviewAsync(_owner.Id, isAdmin: false);

        Assert.Multiple(() =>
        {
            Assert.That((link.Error, link.StatusCode), Is.EqualTo((BackupService.DownloadDisabledError, 403)));
            Assert.That(overview.Result!.DownloadEnabled, Is.False, "the page shows the message instead of the form");
        });
    }

    [TestCase(null)]
    [TestCase("")]
    public async Task AnEmptyPassword_IsA400_BeforeTheCheckThatCountsAttempts(string? password)
    {
        var (result, error, statusCode) = await Service().CreateDownloadLinkAsync(_owner.Id, isAdmin: false, Request(password), Network);

        Assert.Multiple(() =>
        {
            Assert.That(result, Is.Null);
            Assert.That((error, statusCode), Is.EqualTo((BackupService.PasswordRequiredError, 400)));
        });
        _password.VerifyNoOtherCalls();
    }

    [Test]
    public async Task AWrongPassword_IsA400_TheAuditRecords_AndNoLinkIsGiven()
    {
        PasswordIs(PasswordConfirmationResult.Wrong);

        var (result, error, statusCode) = await Service().CreateDownloadLinkAsync(_owner.Id, isAdmin: false, Request(), Network);

        var audit = await AuditAsync();
        Assert.Multiple(() =>
        {
            Assert.That(result, Is.Null);
            Assert.That((error, statusCode), Is.EqualTo((BackupService.WrongPasswordError, 400)));
            Assert.That(audit.Select(e => (e.Action, e.UserId, e.ClientNetwork, e.Detail)),
                Is.EqualTo(new[] { (InstanceAuditActions.BackupWrongPassword, (Guid?)_owner.Id, (string?)Network, (string?)null) }));
        });
    }

    [Test]
    public async Task ALockedCheck_IsA429_WithTheMessageOfTheSignIn()
    {
        PasswordIs(PasswordConfirmationResult.Locked);

        var (_, error, statusCode) = await Service().CreateDownloadLinkAsync(_owner.Id, isAdmin: false, Request(), Network);

        Assert.That((error, statusCode), Is.EqualTo((PasswordConfirmationService.LockedMessage, 429)));
    }

    [Test]
    public async Task TheRightPassword_GivesAOneTimeLinkToTheWholeBackup_AndTheAuditRecordsIt()
    {
        PasswordIs(PasswordConfirmationResult.Confirmed);
        var service = Service();

        var (result, _, statusCode) = await service.CreateDownloadLinkAsync(_owner.Id, isAdmin: false, Request(), Network);

        var token = result!.Url[BackupService.DownloadPath.Length..];
        var audit = await AuditAsync();
        Assert.Multiple(() =>
        {
            Assert.That(statusCode, Is.EqualTo(200));
            Assert.That(result.Url, Does.StartWith(BackupService.DownloadPath + BackupDownloadTokenStore.Prefix));
            Assert.That(result.ExpiresAt, Is.EqualTo(_time.GetUtcNow().UtcDateTime + BackupDownloadTokenStore.Lifetime));
            Assert.That(audit.Select(e => (e.Action, e.Detail, e.ClientNetwork)),
                Is.EqualTo(new[] { (InstanceAuditActions.BackupLink, (string?)"Celá záloha", (string?)Network) }));
            Assert.That(service.ConsumeDownloadLink(token), Is.EqualTo(new BackupDownloadGrant(_owner.Id, null)));
            Assert.That(service.ConsumeDownloadLink(token), Is.Null, "once");
        });
    }

    [Test]
    public async Task ALinkToADumpBeforeAnUpdate_OpensOnlyADumpTheFolderHas()
    {
        PasswordIs(PasswordConfirmationResult.Confirmed);
        _preMigration.Files.Add(new PreMigrationBackupFile(DumpName, new DateTime(2026, 12, 12, 10, 15, 0, DateTimeKind.Utc), 4096, "20261211180525_Initial"));
        var service = Service();

        var missing = await service.CreateDownloadLinkAsync(_owner.Id, isAdmin: false, Request(file: "pre-migration-jina.dump"), Network);
        var existing = await service.CreateDownloadLinkAsync(_owner.Id, isAdmin: false, Request(file: DumpName), Network);

        var token = existing.Result!.Url[BackupService.DownloadPath.Length..];
        Assert.Multiple(async () =>
        {
            Assert.That((missing.Error, missing.StatusCode), Is.EqualTo((BackupService.PreMigrationBackupNotFoundError, 404)));
            Assert.That(service.ConsumeDownloadLink(token), Is.EqualTo(new BackupDownloadGrant(_owner.Id, DumpName)));
            Assert.That((await AuditAsync()).Select(e => e.Detail), Is.EqualTo(new[] { $"Záloha před aktualizací {DumpName}" }));
        });
    }

    [Test]
    public async Task ALinkIssuedBeforeTheDownloadWasTurnedOff_OpensNothing()
    {
        PasswordIs(PasswordConfirmationResult.Confirmed);
        var (result, _, _) = await Service().CreateDownloadLinkAsync(_owner.Id, isAdmin: false, Request(), Network);

        Assert.That(Service(downloadEnabled: false).ConsumeDownloadLink(result!.Url[BackupService.DownloadPath.Length..]), Is.Null);
    }

    [Test]
    public async Task TheEndOfADownload_IsRecordedWithItsSize()
    {
        var service = Service();

        await service.RecordDownloadAsync(new BackupDownloadGrant(_owner.Id, null), completed: true, 1_234_567, Network);
        _time.Advance(TimeSpan.FromSeconds(1));
        await service.RecordDownloadAsync(new BackupDownloadGrant(_owner.Id, DumpName), completed: false, 2048, Network);

        Assert.That((await AuditAsync()).Select(e => (e.Action, e.Detail)), Is.EqualTo(new[]
        {
            (InstanceAuditActions.BackupDownloaded, (string?)"Celá záloha, 1 234 567 B"),
            (InstanceAuditActions.BackupAborted, (string?)$"Záloha před aktualizací {DumpName}, přerušeno po 2 048 B"),
        }));
    }

    [Test]
    public async Task TheOverview_CountsWhatTheZipTakesAlong_WithoutTheOwnFilesOfTheDataFolder()
    {
        _sandbox.Upload("organizers/logo.png", "12345");
        _sandbox.Upload("applications/a/doc.pdf", "1234567890");
        _sandbox.Upload("secrets.json", "{}");
        _sandbox.Upload("setup-token", "token");
        _sandbox.Upload("keys/dataprotection/key-1.xml", "<key />");
        _sandbox.Upload("backups/" + DumpName, "PGDMP");
        _database.SizeBytes = 8_000_000;
        _preMigration.Files.Add(new PreMigrationBackupFile(DumpName, new DateTime(2026, 12, 12, 10, 15, 0, DateTimeKind.Utc), 4096, "20261211180525_Initial"));

        var (result, _, statusCode) = await Service().GetOverviewAsync(_owner.Id, isAdmin: false);

        Assert.Multiple(() =>
        {
            Assert.That(statusCode, Is.EqualTo(200));
            Assert.That(result!.DownloadEnabled, Is.True);
            Assert.That(result.UploadedFileCount, Is.EqualTo(2), "the keys, the token of the setup and the dumps are not uploads");
            Assert.That(result.UploadedBytes, Is.EqualTo(15));
            Assert.That(result.DatabaseBytes, Is.EqualTo(8_000_000));
            Assert.That(result.SecretsSource, Is.EqualTo(InstanceSecretsSource.Environment));
            Assert.That(result.PostgresServerVersion, Is.EqualTo(_database.Server.Text));
            Assert.That(result.PostgresServerUnsupported, Is.False);
            Assert.That(result.PreMigrationBackups.Select(f => (f.FileName, f.SizeBytes, f.FromMigration)),
                Is.EqualTo(new[] { (DumpName, 4096L, (string?)"20261211180525_Initial") }));
        });
    }

    [Test]
    public async Task TheOverview_WarnsOfAServerNewerThanTheTools()
    {
        _database.Server = new PostgresServerVersion("18.1", 18);

        var (result, _, _) = await Service().GetOverviewAsync(_owner.Id, isAdmin: false);

        Assert.That(result!.PostgresServerUnsupported, Is.True);
    }

    [Test]
    public async Task TheOverview_ListsTheLatestActions_NewestFirst_WithTheirCzechLabels()
    {
        var audit = new InstanceAuditService(_db.Context, _time);
        for (var i = 0; i < BackupService.RecentActionCount; i++)
        {
            await audit.RecordAsync(InstanceAuditActions.BackupLink, _owner.Id, "Celá záloha", Network);
            _time.Advance(TimeSpan.FromMinutes(1));
        }

        await audit.RecordAsync(InstanceAuditActions.AiSensitiveDataOn, _owner.Id, null, Network);
        _time.Advance(TimeSpan.FromMinutes(1));
        await audit.RecordAsync(InstanceAuditActions.AiSensitiveDataOff, _owner.Id, null, Network);
        _time.Advance(TimeSpan.FromMinutes(1));
        await audit.RecordAsync(InstanceAuditActions.UpdateDeployHook, _owner.Id, null, Network);
        _time.Advance(TimeSpan.FromMinutes(1));
        await audit.RecordAsync(InstanceAuditActions.BackupDownloaded, _owner.Id, "Celá záloha, 10 B", Network);

        var (result, _, _) = await Service().GetOverviewAsync(_owner.Id, isAdmin: false);

        var actions = result!.RecentActions;
        Assert.Multiple(() =>
        {
            Assert.That(actions, Has.Count.EqualTo(BackupService.RecentActionCount));
            Assert.That(actions.Select(a => a.CreatedAt), Is.Ordered.Descending);
            Assert.That(actions.Take(5).Select(a => (a.Action, a.Label)), Is.EqualTo(new[]
            {
                (InstanceAuditActions.BackupDownloaded, "Záloha stažena"),
                (InstanceAuditActions.UpdateDeployHook, "Spuštěna aktualizace"),
                (InstanceAuditActions.AiSensitiveDataOff, "Vypnut AI přístup ke všem údajům"),
                (InstanceAuditActions.AiSensitiveDataOn, "Povolen AI přístup ke všem údajům"),
                (InstanceAuditActions.BackupLink, "Odkaz ke stažení zálohy"),
            }));
            Assert.That(actions[0].Detail, Is.EqualTo("Celá záloha, 10 B"));
            Assert.That(actions[0].ClientNetwork, Is.EqualTo(Network));
        });
    }

    // Who acted: the sign-in e-mail of the account; an account deleted since (anonymized, or gone with its user id set to null) is „smazaný účet“, never the
    // made-up address of the anonymized account.
    [Test]
    public async Task TheOverview_SaysWhoActed_AndADeletedAccountAsSuch()
    {
        var deleted = new User
        {
            Id = Guid.NewGuid(), PasswordHash = "hash", Role = UserRole.Organizer, DeletedAt = _time.GetUtcNow().UtcDateTime.AddDays(-1),
        };
        deleted.Email = AnonymizedAccount.EmailFor(deleted.Id);
        await _db.SeedAsync(deleted);
        var audit = new InstanceAuditService(_db.Context, _time);
        await audit.RecordAsync(InstanceAuditActions.BackupLink, null, "Celá záloha", Network);
        _time.Advance(TimeSpan.FromMinutes(1));
        await audit.RecordAsync(InstanceAuditActions.AiAutoApplyOn, deleted.Id, null, Network);
        _time.Advance(TimeSpan.FromMinutes(1));
        await audit.RecordAsync(InstanceAuditActions.BackupDownloaded, _owner.Id, "Celá záloha, 10 B", Network);

        var (result, _, _) = await Service().GetOverviewAsync(_owner.Id, isAdmin: false);

        Assert.That(result!.RecentActions.Select(a => a.Actor), Is.EqualTo(new[] { "majitel@tabormat.test", BackupService.DeletedAccountActor, BackupService.DeletedAccountActor }));
        Assert.That(BackupService.DeletedAccountActor, Is.EqualTo("smazaný účet"));
    }

    [TestCase(InstanceAuditActions.BackupAborted, "Stahování zálohy přerušeno")]
    [TestCase(InstanceAuditActions.BackupWrongPassword, "Špatné heslo u zálohy")]
    [TestCase(InstanceAuditActions.AiAutoApplyOn, "Zapnuto automatické použití návrhů AI")]
    [TestCase(InstanceAuditActions.AiAutoApplyOff, "Vypnuto automatické použití návrhů AI")]
    [TestCase(InstanceAuditActions.AiAutoApplyWrongPassword, "Špatné heslo u návrhů AI")]
    [TestCase("nova.akce", "nova.akce", TestName = "AnUnknownAction_ShowsItsCode")]
    public void EveryAction_HasACzechLabel(string action, string label) =>
        Assert.That(BackupService.Label(action), Is.EqualTo(label));

    private sealed class FakePreMigrationBackups : IPreMigrationBackups
    {
        public List<PreMigrationBackupFile> Files { get; } = [];

        public IReadOnlyList<PreMigrationBackupFile> List() => Files;

        public Stream? OpenRead(string fileName) => null;
    }
}
