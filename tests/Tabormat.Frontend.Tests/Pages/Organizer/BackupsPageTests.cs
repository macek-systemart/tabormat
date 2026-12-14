using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Pages.Organizer;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.Pages.Organizer;

/// <summary>
/// The page of backups of the owner (<see cref="Backups"/>): the warning about what a backup holds comes first; a download wants the password and the box
/// "Rozumím", then the browser opens the one-time link itself; the errors of the server stay on the page; the audit and the dumps before updates are listed;
/// a switched-off download shows why and no form, and the demo says so without asking the API.
/// </summary>
[TestFixture]
public class BackupsPageTests
{
    private const string Link = "/api/backups/download/tmatb_odkaz";
    private const string DumpName = "pre-migration-20261212T101500Z-20261211180525_Initial.dump";

    private BunitContext _ctx = null!;
    private FakeBackupsClient _api = null!;
    private FakeInstanceFeatures _features = null!;
    private BunitJSInterop _js = null!;

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _api = new FakeBackupsClient();
        _features = new FakeInstanceFeatures();
        _ctx.Services.AddSingleton<ITabormatApiClient>(_api);
        _ctx.Services.AddSingleton<IInstanceFeatures>(_features);
        _ctx.Services.AddSingleton(new ApiUrlProvider("http://localhost:5269"));
        _js = _ctx.JSInterop;
        _js.SetupVoid("Tabormat.startDownload", _ => true).SetVoidResult();
    }

    [TearDown]
    public void TearDown() => _ctx.Dispose();

    private IRenderedComponent<Backups> RenderPage()
    {
        var auth = _ctx.AddAuthorization();
        auth.SetAuthorized("majitel@tabormat.test");
        auth.SetRoles("Organizer");
        return _ctx.Render<Backups>();
    }

    private static void Fill(IRenderedComponent<Backups> cut, string password = "Heslo-123", bool understood = true)
    {
        cut.Find("[data-backup-download] input[type='password']").Input(password);
        cut.Find("[data-backup-understood] input[type='checkbox']").Change(understood);
    }

    private IEnumerable<string?> StartedDownloads() =>
        _js.Invocations.Where(i => i.Identifier == "Tabormat.startDownload").Select(i => i.Arguments[0] as string);

    [Test]
    public void TheWarning_NamesTheDataOfTheChildren_AndTheKeys_AndSaysToStoreItEncrypted()
    {
        var cut = RenderPage();

        var warning = cut.Find("[data-backups-warning]").TextContent;
        Assert.Multiple(() =>
        {
            Assert.That(warning, Does.Contain("rodných čísel").And.Contain("zdravotních údajů"));
            Assert.That(warning, Does.Contain("klíče instance"));
            Assert.That(warning, Does.Contain("šifrované úložiště"));
        });
    }

    [Test]
    public void TheFacts_ShowTheSizes_AndWhereTheKeysComeFrom()
    {
        var cut = RenderPage();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-backup-database]").TextContent, Does.Contain(FileSize.Format(_api.Overview.DatabaseBytes)));
            Assert.That(cut.Find("[data-backup-files]").TextContent, Does.Contain("3 soubory").And.Contain(FileSize.Format(_api.Overview.UploadedBytes)));
            Assert.That(cut.Find("[data-backup-secrets]").TextContent, Does.Contain("secrets.json"));
            Assert.That(cut.FindAll("[data-backup-postgres-unsupported]"), Is.Empty);
        });
    }

    [Test]
    public void KeysFromTheEnvironment_SayTheRestoredInstanceNeedsTheSameVariables()
    {
        _api.Overview.SecretsSource = InstanceSecretsSource.Environment;

        var cut = RenderPage();

        Assert.That(cut.Find("[data-backup-secrets]").TextContent, Does.Contain("stejné proměnné"));
    }

    [Test]
    public void AServerNewerThanTheTools_IsAWarningWithItsVersion()
    {
        _api.Overview.PostgresServerVersion = "18.1";
        _api.Overview.PostgresServerUnsupported = true;

        var cut = RenderPage();

        Assert.That(cut.Find("[data-backup-postgres-unsupported]").TextContent, Does.Contain("PostgreSQL 18.1").And.Contain("PostgreSQL 17"));
    }

    // The tools of the app cannot dump a newer server, so the whole backup would break off: its button waits. The dumps before updates are files and still download.
    [Test]
    public void AServerNewerThanTheTools_DisablesTheWholeBackup_ButNotTheDumpsBeforeUpdates()
    {
        _api.Overview.PostgresServerVersion = "18.1";
        _api.Overview.PostgresServerUnsupported = true;
        _api.Overview.PreMigrationBackups.Add(new PreMigrationBackupResponse
        {
            FileName = DumpName, CreatedAt = new DateTime(2026, 12, 12, 10, 15, 0, DateTimeKind.Utc), SizeBytes = 4096, FromMigration = "20261211180525_Initial",
        });
        var cut = RenderPage();

        Fill(cut);

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-backup-download-button]").HasAttribute("disabled"), Is.True);
            Assert.That(cut.Find($"[data-premigration-backup='{DumpName}'] button").HasAttribute("disabled"), Is.False);
        });
    }

    [Test]
    public void TheButton_WantsThePassword_AndTheBox()
    {
        var cut = RenderPage();
        var button = () => cut.Find("[data-backup-download-button]");
        var password = cut.Find("[data-backup-download] input[type='password']");

        Assert.Multiple(() =>
        {
            Assert.That(button().HasAttribute("disabled"), Is.True);
            Assert.That(password.GetAttribute("aria-required"), Is.EqualTo("true"));
            Assert.That(cut.Find("[data-backup-understood]").ClassList, Does.Contain("[&_label]:py-3"), "a tall target for the small box");
        });

        Fill(cut, understood: false);
        Assert.That(button().HasAttribute("disabled"), Is.True, "the password alone is not enough");

        cut.Find("[data-backup-understood] input[type='checkbox']").Change(true);
        Assert.That(button().HasAttribute("disabled"), Is.False);
    }

    [Test]
    public void TheRightPassword_OpensTheLinkInTheBrowser_ClearsThePassword_AndReloadsTheAudit()
    {
        var cut = RenderPage();
        Fill(cut);
        _api.Overview.RecentActions.Insert(0, new InstanceAuditEntryResponse
        {
            CreatedAt = new DateTime(2026, 12, 12, 11, 0, 0, DateTimeKind.Utc), Action = "backup.link", Label = "Odkaz ke stažení zálohy", Detail = "Celá záloha",
        });

        cut.Find("[data-backup-download-button]").Click();

        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[data-backup-started]"), Has.Count.EqualTo(1)));
        Assert.Multiple(() =>
        {
            Assert.That(_api.Requests.Select(r => (r.Password, r.PreMigrationFile)), Is.EqualTo(new[] { ("Heslo-123", (string?)null) }));
            Assert.That(StartedDownloads(), Is.EqualTo(new[] { "http://localhost:5269" + Link }));
            Assert.That(cut.Find("[data-backup-download] input[type='password']").GetAttribute("value"), Is.Empty);
            Assert.That(cut.Find("[data-backup-download-button]").HasAttribute("disabled"), Is.True, "the next download wants the password again");
            Assert.That(cut.FindAll("[data-audit-label]").Select(l => l.TextContent), Does.Contain("Odkaz ke stažení zálohy"));
            Assert.That(_api.OverviewLoads, Is.EqualTo(2));
        });
    }

    [Test]
    public void AWrongPassword_ShowsTheMessageOfTheServer_AndOpensNothing()
    {
        _api.LinkError = ApiErrorResponses.ServiceError(400, "Heslo je nesprávné.");
        var cut = RenderPage();
        Fill(cut);

        cut.Find("[data-backup-download-button]").Click();

        cut.WaitForAssertion(() => Assert.That(cut.Find("[data-backup-error]").TextContent, Does.Contain("Heslo je nesprávné.")));
        Assert.Multiple(() =>
        {
            Assert.That(StartedDownloads(), Is.Empty);
            Assert.That(cut.FindAll("[data-backup-started]"), Is.Empty);
        });
    }

    // The limiter of the password checks answers 429 without a body: the page says when to try again instead of "Zkuste to prosím znovu",
    // which would only extend the block.
    [Test]
    public void TheLimiterOfThePasswordChecks_SaysWhenToTryAgain()
    {
        _api.LinkError = new ApiException("Response was null which was not expected.", 429, "", new Dictionary<string, IEnumerable<string>>(), null);
        var cut = RenderPage();
        Fill(cut);

        cut.Find("[data-backup-download-button]").Click();

        cut.WaitForAssertion(() => Assert.That(cut.Find("[data-backup-error]").TextContent,
            Does.Contain(ApiServerError.PasswordCheckLimited).And.Not.Contain("Zkuste to prosím znovu")));
    }

    [Test]
    public void ADumpBeforeAnUpdate_IsListed_AndDownloadsWithTheSamePassword()
    {
        _api.Overview.PreMigrationBackups.Add(new PreMigrationBackupResponse
        {
            FileName = DumpName, CreatedAt = new DateTime(2026, 12, 12, 10, 15, 0, DateTimeKind.Utc), SizeBytes = 4096, FromMigration = "20261211180525_Initial",
        });
        var cut = RenderPage();
        var row = () => cut.Find($"[data-premigration-backup='{DumpName}']");
        Assert.That(row().QuerySelector("button")!.HasAttribute("disabled"), Is.True);
        Fill(cut);

        row().QuerySelector("button")!.Click();

        cut.WaitForAssertion(() => Assert.That(_api.Requests.Select(r => (r.Password, r.PreMigrationFile)), Is.EqualTo(new[] { ("Heslo-123", (string?)DumpName) })));
        Assert.That(row().TextContent, Does.Contain("12.12.2026 11:15"), "the time of Prague");
    }

    [Test]
    public void NoDumpBeforeAnUpdateYet_SaysWhenOneComes_AndHowLongOneStays()
    {
        var cut = RenderPage();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-premigration-empty]").TextContent, Does.Contain("Vznikne sama"));
            Assert.That(cut.Find("[data-premigration-backups] p").TextContent, Does.Contain("žádný déle než 90 dní"));
        });
    }

    [Test]
    public void TheAudit_ListsTheActionsWithTheirTime_WhoActed_DetailAndNetwork()
    {
        var cut = RenderPage();

        var items = cut.FindAll("[data-audit-action]");
        Assert.Multiple(() =>
        {
            Assert.That(items.Select(i => i.GetAttribute("data-audit-action")), Is.EqualTo(new[] { "backup.downloaded", "backup.wrong-password" }));
            Assert.That(items[0].TextContent, Does.Contain("Záloha stažena").And.Contain("12.12.2026 10:30").And.Contain("Celá záloha, 1 024 B").And.Contain("203.0.113.7"));
            Assert.That(items[1].QuerySelectorAll("[data-audit-detail]"), Is.Empty);
            Assert.That(items.Select(i => i.QuerySelector("[data-audit-actor]")?.TextContent), Is.EqualTo(new[] { "majitel@tabormat.test", "smazaný účet" }));
            Assert.That(cut.Find("[data-backup-audit] p").TextContent, Does.Contain("kdo"), "the card says it tells who acted");
        });
    }

    [Test]
    public void NoActionsYet_IsSaid()
    {
        _api.Overview.RecentActions.Clear();

        var cut = RenderPage();

        Assert.That(cut.FindAll("[data-backup-audit-empty]"), Has.Count.EqualTo(1));
    }

    [Test]
    public void TheRestore_HasItsStepsAndTheLinkToTheDocs()
    {
        var cut = RenderPage();

        var restore = cut.Find("[data-backup-restore]");
        Assert.Multiple(() =>
        {
            Assert.That(restore.TextContent, Does.Contain("restore.sh").And.Contain("dotnet Tabormat.Api.dll restore"));
            Assert.That(cut.Find("[data-backup-docs]").GetAttribute("href"), Is.EqualTo(ProjectLinks.DocsBackups));
        });
    }

    [Test]
    public void ASwitchedOffDownload_ShowsWhy_AndNoForm_ButTheAuditStays()
    {
        _api.Overview.DownloadEnabled = false;

        var cut = RenderPage();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-backups-disabled]").TextContent, Does.Contain("vypnuté").And.Contain("Backups__DownloadEnabled"));
            Assert.That(cut.FindAll("input[type='password']"), Is.Empty);
            Assert.That(cut.FindAll("[data-backup-download-button]"), Is.Empty);
            Assert.That(cut.FindAll("[data-premigration-backups]"), Is.Empty);
            Assert.That(cut.FindAll("[data-audit-action]"), Has.Count.EqualTo(2));
        });
    }

    [Test]
    public void TheDemo_SaysBackupsAreNotDownloaded_WithoutAskingTheApi()
    {
        _features.Demo = new DemoInfoResponse();

        var cut = RenderPage();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-backups-demo]").TextContent, Does.Contain("V ukázce se zálohy nestahují"));
            Assert.That(_api.OverviewLoads, Is.Zero);
            Assert.That(cut.FindAll("[data-backups-warning]"), Is.Empty);
        });
    }

    [Test]
    public void AFailedLoad_IsAnErrorStateWithARetry()
    {
        _api.OverviewError = new HttpRequestException("offline");

        var cut = RenderPage();

        Assert.That(cut.Markup, Does.Contain("Nepodařilo se načíst zálohy"));
        _api.OverviewError = null;
        cut.Find("[data-retry-button]").Click();
        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[data-backups-warning]"), Has.Count.EqualTo(1)));
    }

    private sealed class FakeBackupsClient : FakeTabormatApiClientBase
    {
        public BackupOverviewResponse Overview { get; } = new()
        {
            DownloadEnabled = true,
            DatabaseBytes = 8_000_000,
            UploadedFileCount = 3,
            UploadedBytes = 2_500_000,
            SecretsSource = InstanceSecretsSource.File,
            PostgresServerVersion = "17.4",
            PostgresServerUnsupported = false,
            PreMigrationBackups = [],
            RecentActions =
            [
                new InstanceAuditEntryResponse
                {
                    CreatedAt = new DateTime(2026, 12, 12, 9, 30, 0, DateTimeKind.Utc), Action = "backup.downloaded", Label = "Záloha stažena",
                    Detail = "Celá záloha, 1 024 B", ClientNetwork = "203.0.113.7", Actor = "majitel@tabormat.test",
                },
                new InstanceAuditEntryResponse
                {
                    CreatedAt = new DateTime(2026, 12, 12, 9, 0, 0, DateTimeKind.Utc), Action = "backup.wrong-password", Label = "Špatné heslo u zálohy",
                    ClientNetwork = "203.0.113.7", Actor = "smazaný účet",
                },
            ],
        };

        public Exception? OverviewError { get; set; }
        public Exception? LinkError { get; set; }
        public int OverviewLoads { get; private set; }
        public List<CreateBackupDownloadLinkRequest> Requests { get; } = [];

        public override Task<BackupOverviewResponse> GetBackupOverviewAsync(CancellationToken cancellationToken = default)
        {
            OverviewLoads++;
            return OverviewError is { } error ? Task.FromException<BackupOverviewResponse>(error) : Task.FromResult(Overview);
        }

        public override Task<BackupDownloadLinkResponse> CreateBackupDownloadLinkAsync(CreateBackupDownloadLinkRequest body, CancellationToken cancellationToken = default)
        {
            Requests.Add(body);
            return LinkError is { } error
                ? Task.FromException<BackupDownloadLinkResponse>(error)
                : Task.FromResult(new BackupDownloadLinkResponse { Url = Link, ExpiresAt = DateTime.UtcNow.AddMinutes(5) });
        }
    }
}
