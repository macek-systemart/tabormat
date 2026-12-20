using Bunit;
using Bunit.Rendering;
using Fluxor;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Pages;
using Tabormat.Frontend.Store.Auth;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.Pages;

/// <summary>
/// /o-aplikaci: public facts of the software (version, build, MIT, source, no telemetry, support) for everyone; the state of the update and the guide for
/// the platform only for the organizer and the admin, who alone ask the API for it. The button of the deploy hook of Render is the organizer's (the owner's),
/// only with a hook, behind a confirmation.
/// </summary>
[TestFixture]
public class AboutTests
{
    private BunitContext _ctx = null!;
    private FakeUpdateApi _api = null!;
    private FakeState<AuthState> _auth = null!;

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _api = new FakeUpdateApi();
        _auth = new FakeState<AuthState>();
        _ctx.Services.AddSingleton<ITabormatApiClient>(_api);
        _ctx.Services.AddSingleton<IState<AuthState>>(_auth);
    }

    [TearDown]
    public void TearDown() => _ctx.Dispose();

    private static InstanceInfoResponse Instance(bool showSupportLink = true) =>
        new(null, null, null, null, "1.2.0", "0123456789abcdef0123", showSupportLink);

    private static UpdateStatusResponse Status(
        HostingTarget target = HostingTarget.Docker, string current = "1.2.0", string? latest = "1.3.0", bool checkEnabled = true, bool hook = false) =>
        new(checkEnabled, current, latest, latest is not null && SemVersion.TryParse(latest, out var l) && SemVersion.TryParse(current, out var c) && l > c,
            latest is null ? null : new DateTime(2027, 1, 15, 9, 0, 0, DateTimeKind.Utc),
            latest is null ? null : ProjectLinks.ReleaseNotes(latest), target, hook);

    private void SignIn(string role) =>
        _auth.SetState(new AuthState { IsAuthenticated = true, Role = role, UserId = Guid.NewGuid(), IsStoreInitialized = true });

    private IRenderedComponent<ContainerFragment> RenderPage(InstanceInfoResponse? instance = null) =>
        _ctx.Render(builder =>
        {
            builder.OpenComponent<CascadingValue<InstanceInfoResponse?>>(0);
            builder.AddComponentParameter(1, "Value", instance ?? Instance());
            builder.AddComponentParameter(2, "ChildContent", (RenderFragment)(b =>
            {
                b.OpenComponent<About>(0);
                b.CloseComponent();
            }));
            builder.CloseComponent();
        });

    [Test]
    public void ForEveryone_TheFactsOfTheSoftware()
    {
        var cut = RenderPage();

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("h1").Select(h => h.TextContent), Is.EqualTo(new[] { "O aplikaci" }));
            Assert.That(cut.Find("[data-about-version-number]").TextContent, Is.EqualTo("1.2.0"));
            Assert.That(cut.Find("[data-about-git-sha]").TextContent, Is.EqualTo("0123456"), "the short build");
            Assert.That(cut.Find("[data-about-licence]").Id, Is.EqualTo("licence"));
            Assert.That(cut.Find("[data-about-license-link]").GetAttribute("href"), Is.EqualTo(ProjectLinks.License));
            Assert.That(cut.Find("[data-about-source-link]").GetAttribute("href"), Is.EqualTo(ProjectLinks.Source));
            Assert.That(cut.Find("[data-about-telemetry]").TextContent, Does.Contain("Updates__CheckEnabled=false").And.Contain("jednou za 12 hodin"));
            Assert.That(cut.Find("[data-about-support-link]").GetAttribute("href"), Is.EqualTo(ProjectLinks.Support));
            Assert.That(cut.FindAll("#aktualizace"), Has.Count.EqualTo(1), "the anchor stands before the role is known");
        });
    }

    // A link from another page (the banner, the footer): the router draws the page after the browser looked for the anchor, so the page brings it into view.
    [TestCase("aktualizace")]
    [TestCase("licence")]
    public void ALinkToASection_BringsItIntoView(string section)
    {
        _ctx.Services.GetRequiredService<NavigationManager>().NavigateTo($"/o-aplikaci#{section}");

        RenderPage();

        var reveal = _ctx.JSInterop.VerifyInvoke("Tabormat.revealStart");
        Assert.That(reveal.Arguments.Single(), Is.InstanceOf<ElementReference>());
    }

    [Test]
    public void WithoutALinkToASection_ThePageStaysAtItsTop()
    {
        _ctx.Services.GetRequiredService<NavigationManager>().NavigateTo("/o-aplikaci");

        RenderPage();

        _ctx.JSInterop.VerifyNotInvoke("Tabormat.revealStart");
    }

    [Test]
    public void TheSupport_IsHiddenByTheSetting_AndAnUnknownBuildIsSaid()
    {
        var cut = RenderPage(new InstanceInfoResponse(null, null, null, null, "0.0.0-dev", "unknown", false));

        Assert.That(cut.FindAll("[data-about-support]"), Is.Empty);
        Assert.That(cut.Find("[data-about-git-sha]").TextContent, Is.EqualTo("neznámé"));
    }

    [TestCase(null, TestName = "Anonymous")]
    [TestCase("Parent", TestName = "AParent")]
    [TestCase("Organizer", TeamRole.Leader)]
    [TestCase("Organizer", TeamRole.Viewer)]
    public void TheUpdate_IsNotShown_NorAsked(string? role, TeamRole? teamRole = null)
    {
        if (role is not null)
        {
            SignIn(role);
            _auth.SetState(_auth.Value with { TeamRole = teamRole });
        }

        var cut = RenderPage();

        Assert.That(cut.FindAll("[data-about-updates]"), Is.Empty);
        Assert.That(_api.StatusReads, Is.Zero);
    }

    [Test]
    public void TheOrganizer_SeesANewerVersion_AndTheGuideOfDocker()
    {
        SignIn("Organizer");
        _api.Status = Status();

        var cut = RenderPage();

        cut.WaitForElement("[data-about-update-state]");
        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-about-update-state]").GetAttribute("data-about-update-state"), Is.EqualTo("available"));
            Assert.That(cut.Find("[data-about-update-state]").TextContent, Is.EqualTo("Je k dispozici nová verze 1.3.0 (máte 1.2.0)."));
            Assert.That(cut.Find("[data-about-release-notes]").GetAttribute("href"), Is.EqualTo(ProjectLinks.ReleaseNotes("1.3.0")));
            Assert.That(cut.Find("[data-about-update-guide]").TextContent, Does.Contain("./update.sh"));
            Assert.That(cut.Find("[data-about-update-docs]").GetAttribute("href"), Is.EqualTo(ProjectLinks.DocsUpdates));
            Assert.That(cut.FindAll("[data-about-deploy]"), Is.Empty);
            Assert.That(_api.StatusReads, Is.EqualTo(1));
        });
    }

    [Test]
    public void TheSession_RestoredAfterThePageOpened_ShowsTheUpdate()
    {
        _api.Status = Status();
        var cut = RenderPage();
        Assert.That(cut.FindAll("[data-about-updates]"), Is.Empty);

        SignIn("Admin");

        cut.WaitForElement("[data-about-update-state]");
        Assert.That(_api.StatusReads, Is.EqualTo(1));
    }

    [TestCase("1.2.0", "1.2.0", true, "current", "Máte nejnovější verzi 1.2.0. Naposledy ověřeno 15.01.2027 10:00.")]
    [TestCase("1.2.0", null, true, "unknown", "Máte verzi 1.2.0. Nejnovější verze zatím není známá: server ji hledá 5 minut po startu a pak jednou za 12 hodin.")]
    [TestCase("1.2.0", null, false, "off", "Máte verzi 1.2.0. Kontrola nové verze je na této instalaci vypnutá.")]
    [TestCase("0.0.0-dev", null, false, "dev-build", "Tohle je vývojové sestavení (0.0.0-dev), nová verze se pro něj nehledá.")]
    public void TheState_IsSaid(string current, string? latest, bool checkEnabled, string key, string text)
    {
        SignIn("Organizer");
        _api.Status = Status(current: current, latest: latest, checkEnabled: checkEnabled);

        var cut = RenderPage();

        var state = cut.WaitForElement("[data-about-update-state]");
        Assert.That(state.GetAttribute("data-about-update-state"), Is.EqualTo(key));
        Assert.That(state.TextContent, Is.EqualTo(text));
        Assert.That(cut.FindAll("[data-about-release-notes]"), Is.Empty);
    }

    [Test]
    public void OnRailway_TheGuideIsAutoUpdates()
    {
        SignIn("Organizer");
        _api.Status = Status(HostingTarget.Railway);

        var cut = RenderPage();

        Assert.That(cut.WaitForElement("[data-about-update-guide]").TextContent, Does.Contain("Railway").And.Contain("Auto Updates"));
        Assert.That(cut.FindAll("[data-about-deploy]"), Is.Empty);
    }

    [Test]
    public void OnRenderWithoutAHook_TheOwnerIsToldWhereToSetIt()
    {
        SignIn("Organizer");
        _api.Status = Status(HostingTarget.Render, hook: false);

        var cut = RenderPage();

        Assert.That(cut.WaitForElement("[data-about-no-deploy-hook]").TextContent, Does.Contain("Updates__RenderDeployHookUrl"));
        Assert.That(cut.FindAll("[data-about-deploy]"), Is.Empty);
    }

    [Test]
    public void OnRenderWithAHook_TheAdminHasNoButton()
    {
        SignIn("Admin");
        _api.Status = Status(HostingTarget.Render, hook: true);

        var cut = RenderPage();

        cut.WaitForElement("[data-about-deploy-owner-only]");
        Assert.That(cut.FindAll("[data-about-deploy]"), Is.Empty);
    }

    [Test]
    public void TheOwner_StartsTheHook_AfterTheConfirmation()
    {
        SignIn("Organizer");
        _api.Status = Status(HostingTarget.Render, hook: true);
        var cut = RenderPage();

        cut.WaitForElement("[data-about-deploy]").Click();
        Assert.That(_api.DeployHookCalls, Is.Zero, "only after the confirmation");
        Assert.That(cut.Find("[data-confirm]").TextContent.Trim(), Is.EqualTo("Aktualizovat teď"));
        cut.Find("[data-confirm]").Click();

        cut.WaitForElement("[data-about-deploy-started]");
        Assert.That(_api.DeployHookCalls, Is.EqualTo(1));
        Assert.That(cut.Find("[data-about-deploy-started]").TextContent, Does.Contain("Render aktualizaci spustil"));
        Assert.That(cut.FindAll("[data-confirm]"), Is.Empty, "the question is closed");
    }

    [Test]
    public void TheOwner_CancelsTheConfirmation_AndNothingStarts()
    {
        SignIn("Organizer");
        _api.Status = Status(HostingTarget.Render, hook: true);
        var cut = RenderPage();

        cut.WaitForElement("[data-about-deploy]").Click();
        cut.Find("[data-cancel]").Click();

        Assert.That(_api.DeployHookCalls, Is.Zero);
        Assert.That(cut.FindAll("[data-about-deploy-started]"), Is.Empty);
    }

    [Test]
    public void ARefusedStart_SaysTheReasonOfTheServer()
    {
        SignIn("Organizer");
        _api.Status = Status(HostingTarget.Render, hook: true);
        _api.DeployFailure = ApiErrorResponses.ServiceError(429, "Aktualizaci jde spustit jednou za 10 minut. Zkuste to znovu za 7 min.");
        var cut = RenderPage();

        cut.WaitForElement("[data-about-deploy]").Click();
        cut.Find("[data-confirm]").Click();

        Assert.That(cut.WaitForElement("[data-about-deploy-error]").TextContent, Does.Contain("Zkuste to znovu za 7 min."));
        Assert.That(cut.FindAll("[data-about-deploy-started]"), Is.Empty);
    }

    [Test]
    public void AStateThatCannotBeRead_CanBeReadAgain()
    {
        SignIn("Organizer");
        _api.StatusFailure = new HttpRequestException("offline");
        var cut = RenderPage();

        cut.WaitForElement("[data-inline-error]");
        _api.StatusFailure = null;
        _api.Status = Status();
        cut.Find("[data-inline-retry]").Click();

        cut.WaitForElement("[data-about-update-state]");
        Assert.That(_api.StatusReads, Is.EqualTo(2));
    }

    private sealed class FakeUpdateApi : FakeTabormatApiClientBase
    {
        public UpdateStatusResponse? Status { get; set; }
        public Exception? StatusFailure { get; set; }
        public Exception? DeployFailure { get; set; }
        public int StatusReads { get; private set; }
        public int DeployHookCalls { get; private set; }

        public override Task<UpdateStatusResponse> GetUpdateStatusAsync(CancellationToken cancellationToken = default)
        {
            StatusReads++;
            return StatusFailure is not null ? Task.FromException<UpdateStatusResponse>(StatusFailure) : Task.FromResult(Status!);
        }

        public override Task TriggerDeployHookAsync(CancellationToken cancellationToken = default)
        {
            DeployHookCalls++;
            return DeployFailure is not null ? Task.FromException(DeployFailure) : Task.CompletedTask;
        }
    }
}
