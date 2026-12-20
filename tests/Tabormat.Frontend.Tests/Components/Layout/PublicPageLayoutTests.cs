using Tabormat.Shared.Enums;
using Bunit;
using NUnit.Framework;
using Tabormat.Frontend.Components.Layout;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Store.Auth;
using Tabormat.Frontend.Store.Catalog;
using Tabormat.Frontend.Store.UI;
using Fluxor;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared.DTOs;

namespace Tabormat.Frontend.Tests.Components.Layout;

[TestFixture]
public class PublicPageLayoutTests
{
    private BunitContext _ctx = null!;
    private FakeInstanceFeatures _features = null!;
    private FakeState<UIState> _fakeUIState = null!;
    private FakeState<AuthState> _fakeAuthState = null!;
    private FakeState<CatalogState> _fakePlatformState = null!;
    private RecordingDispatcher _fakeDispatcher = null!;
    private FakeThemeService _fakeThemeService = null!;

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _features = new FakeInstanceFeatures();
        _ctx.Services.AddSingleton<IInstanceFeatures>(_features);
        _fakeUIState = new FakeState<UIState>();
        _fakeAuthState = new FakeState<AuthState>();
        _fakePlatformState = new FakeState<CatalogState>();
        _fakeDispatcher = new RecordingDispatcher();
        _fakeThemeService = new FakeThemeService();
        _ctx.Services.AddSingleton<IState<UIState>>(_fakeUIState);
        _ctx.Services.AddSingleton<IState<AuthState>>(_fakeAuthState);
        _ctx.Services.AddSingleton<IState<CatalogState>>(_fakePlatformState);
        _ctx.Services.AddSingleton<IDispatcher>(_fakeDispatcher);
        _ctx.Services.AddSingleton<IThemeService>(_fakeThemeService);
    }

    [TearDown]
    public void TearDown()
    {
        _ctx.Dispose();
    }

    [Test]
    public void RendersHeader_WithPublicHeaderAttribute()
    {
        var cut = RenderLayout();

        var header = cut.Find("header[data-public-header]");
        Assert.That(header, Is.Not.Null);
    }

    [Test]
    public void RendersLogo_WithTabormatText()
    {
        var cut = RenderLayout();

        var logoLink = cut.Find("header a[href='/']");
        Assert.That(logoLink, Is.Not.Null);
        Assert.That(logoLink.TextContent, Does.Contain("Tabormat"), "without a brand, the name of the software");
    }

    [Test]
    public void WithTheBrandOfTheInstance_TheHeaderNamesTheOrganization()
    {
        _ctx.Services.AddCascadingValue<InstanceInfoResponse?>(_ => FakeInstanceApiClient.Instance("Orlíci Brno z.s.", "Orlíci"));

        var logoLink = RenderLayout().Find("a[data-public-logo]");

        Assert.Multiple(() =>
        {
            Assert.That(logoLink.QuerySelector("[data-brand-name]")!.TextContent, Is.EqualTo("Orlíci Brno z.s."));
            Assert.That(logoLink.TextContent, Does.Not.Contain("Tabormat"));
        });
    }

    [Test]
    public void DoesNotRenderSidebar()
    {
        var cut = RenderLayout();

        var asides = cut.FindAll("aside");
        Assert.That(asides.Count, Is.EqualTo(0));
    }

    [Test]
    public void Anonymous_ShowsLoginLink()
    {
        _fakeAuthState.SetState(new AuthState());

        var cut = RenderLayout();

        var loginLink = cut.Find("a[data-login-link]");
        Assert.That(loginLink, Is.Not.Null);
        Assert.That(loginLink.TextContent, Does.Contain("Přihlásit se"));
        Assert.That(loginLink.GetAttribute("href"), Is.EqualTo("/auth/login"));
    }

    // The wizard's sign-in step (data-step="auth") has its own "Přihlásit se": the header link hides while that step is
    // on the page (CSS :has), and stays for every other page and wizard state (full camp, closed registration).
    [Test]
    public void Anonymous_LoginLink_HidesWhileTheWizardSignInStepIsShown()
    {
        _fakeAuthState.SetState(new AuthState());

        var cut = RenderLayout();

        Assert.That(cut.Find("a[data-login-link]").ClassList, Does.Contain("[body:has([data-step=auth])_&]:hidden"));
    }

    [Test]
    public void Anonymous_LoginLink_ReturnsToTheCurrentPage()
    {
        _fakeAuthState.SetState(new AuthState());
        var nav = _ctx.Services.GetRequiredService<NavigationManager>();
        var campId = Guid.NewGuid();
        nav.NavigateTo($"/parent/camps/{campId}");

        var cut = RenderLayout();

        // Signing in from a camp detail used to drop the parent on the start page, losing the camp.
        Assert.That(cut.Find("a[data-login-link]").GetAttribute("href"),
            Is.EqualTo($"/auth/login?returnUrl=%2Fparent%2Fcamps%2F{campId}"));

        // The layout outlives its pages: the link follows the next page.
        nav.NavigateTo("/zasady-ochrany-osobnich-udaju");
        cut.WaitForAssertion(() => Assert.That(cut.Find("a[data-login-link]").GetAttribute("href"),
            Is.EqualTo("/auth/login?returnUrl=%2Fzasady-ochrany-osobnich-udaju")));

        // An unknown address shows the 404 in this layout: signing in from it goes to the role's start page.
        nav.NavigateTo("/tato-stranka-neexistuje");
        cut.WaitForAssertion(() => Assert.That(cut.Find("a[data-login-link]").GetAttribute("href"),
            Is.EqualTo("/auth/login")));
    }

    [Test]
    public void Anonymous_DoesNotShowDashboardLink()
    {
        _fakeAuthState.SetState(new AuthState());

        var cut = RenderLayout();

        var dashLinks = cut.FindAll("a[data-dashboard-link]");
        Assert.That(dashLinks.Count, Is.EqualTo(0));
    }

    [Test]
    public void Authenticated_ShowsDashboardLink()
    {
        _fakeAuthState.SetState(new AuthState
        {
            Email = "user@test.cz",
            FullName = "Jan Novák",
            Role = "Parent"
        });

        var cut = RenderLayout();

        var dashLink = cut.Find("a[data-dashboard-link]");
        Assert.That(dashLink, Is.Not.Null);
        Assert.That(dashLink.TextContent, Does.Contain("Jan Novák"));
        Assert.That(dashLink.GetAttribute("href"), Is.EqualTo("/parent/camps"));
    }

    // Regression: the header showed a "dashboard" icon and the full e-mail, which made the document 462px wide on a
    // 390px phone and did not say where the link leads.
    [Test]
    public void Authenticated_AccountLink_SaysWhereItLeads_AndTruncatesTheName()
    {
        _fakeAuthState.SetState(new AuthState { Email = "velmi.dlouha.adresa.rodice@nejakadomena-skoly.cz", Role = "Parent" });

        var cut = RenderLayout();

        var link = cut.Find("a[data-dashboard-link]");
        Assert.That(link.TextContent, Does.Contain("Můj účet"));
        Assert.That(link.ClassList, Does.Contain("min-w-0"));
        var name = link.QuerySelectorAll("span").Single(s => s.TextContent.Contains("velmi.dlouha"));
        Assert.That(name.ClassList, Does.Contain("truncate"));
        Assert.That(name.ClassList, Does.Contain("hidden"));
        Assert.That(name.ClassList, Does.Contain("sm:block"));
    }

    [Test]
    public void HeaderControls_Are44pxTouchTargets()
    {
        var cut = RenderLayout();

        Assert.That(cut.Find("button[data-theme-toggle]").ClassList, Does.Contain("h-11"));
        Assert.That(cut.Find("a[data-login-link]").ClassList, Does.Contain("min-h-11"));
    }

    [Test]
    public void Authenticated_DoesNotShowLoginLink()
    {
        _fakeAuthState.SetState(new AuthState
        {
            Email = "user@test.cz",
            Role = "Organizer"
        });

        var cut = RenderLayout();

        var loginLinks = cut.FindAll("a[data-login-link]");
        Assert.That(loginLinks.Count, Is.EqualTo(0));
    }

    [Test]
    public void OrganizerRole_DashboardLinksToOrganizerDashboard()
    {
        _fakeAuthState.SetState(new AuthState
        {
            Email = "org@test.cz",
            Role = "Organizer"
        });

        var cut = RenderLayout();

        var dashLink = cut.Find("a[data-dashboard-link]");
        Assert.That(dashLink.GetAttribute("href"), Is.EqualTo("/organizer/dashboard"));
    }

    [Test]
    public void AdminRole_DashboardLinksToTheAiAssistant()
    {
        _fakeAuthState.SetState(new AuthState
        {
            Email = "admin@test.cz",
            Role = "Admin"
        });

        var cut = RenderLayout();

        var dashLink = cut.Find("a[data-dashboard-link]");
        Assert.That(dashLink.GetAttribute("href"), Is.EqualTo("/ai-asistent"));
    }

    [Test]
    public void RendersThemeToggle()
    {
        var cut = RenderLayout();

        var toggle = cut.Find("button[data-theme-toggle]");
        Assert.That(toggle, Is.Not.Null);
        Assert.That(toggle.GetAttribute("aria-label"), Is.EqualTo("Přepnout na tmavý režim"));
    }

    [Test]
    public void DarkMode_ShowsLightModeIcon()
    {
        _fakeUIState.SetState(new UIState { Theme = ThemeMode.Dark });

        var cut = RenderLayout();

        var toggle = cut.Find("button[data-theme-toggle]");
        Assert.That(toggle.TextContent, Does.Contain("light_mode"));
        Assert.That(toggle.GetAttribute("aria-label"), Is.EqualTo("Přepnout na světlý režim"));
    }

    // Regression: the System theme on a dark OS showed "Tmavý režim" and the first click changed nothing visible.
    [Test]
    public void SystemThemeOnDarkOs_ToggleOffersLightMode_AndFirstClickSwitchesToLight()
    {
        _fakeUIState.SetState(new UIState { Theme = ThemeMode.System, SystemPrefersDark = true });
        var cut = RenderLayout();

        var toggle = cut.Find("button[data-theme-toggle]");
        Assert.That(toggle.GetAttribute("aria-label"), Is.EqualTo("Přepnout na světlý režim"));
        Assert.That(toggle.TextContent, Does.Contain("light_mode"));

        toggle.Click();

        Assert.That(_fakeDispatcher.Actions.OfType<SetThemeAction>().Single().Theme, Is.EqualTo(ThemeMode.Light));
        Assert.That(_fakeThemeService.LastAppliedIsDark, Is.False);
    }

    [Test]
    public void ThemeLoadedAfterFirstRender_ToggleFollowsTheAppliedTheme()
    {
        var cut = RenderLayout();
        Assert.That(cut.Find("button[data-theme-toggle]").GetAttribute("aria-label"), Is.EqualTo("Přepnout na tmavý režim"));

        _fakeUIState.SetState(new UIState { Theme = ThemeMode.System, SystemPrefersDark = true });
        _fakeUIState.NotifyChanged();

        cut.WaitForAssertion(() =>
            Assert.That(cut.Find("button[data-theme-toggle]").GetAttribute("aria-label"), Is.EqualTo("Přepnout na světlý režim")));
    }

    [TestCase(ThemeMode.Light, true)]
    [TestCase(ThemeMode.Dark, false)]
    public void ToggleDarkMode_AppliesTheThemeItStores(ThemeMode current, bool expectDark)
    {
        _fakeUIState.SetState(new UIState { Theme = current });
        // Like Fluxor: the reducer runs synchronously inside Dispatch.
        _fakeDispatcher.OnDispatch = action =>
        {
            if (action is SetThemeAction set) _fakeUIState.SetState(_fakeUIState.Value with { Theme = set.Theme });
        };
        var cut = RenderLayout();

        cut.Find("button[data-theme-toggle]").Click();

        var stored = _fakeDispatcher.Actions.OfType<SetThemeAction>().Single().Theme;
        Assert.That(stored, Is.EqualTo(expectDark ? ThemeMode.Dark : ThemeMode.Light));
        Assert.That(_fakeThemeService.LastAppliedIsDark, Is.EqualTo(expectDark));
    }

    [Test]
    public void RendersBodyContent()
    {
        var cut = RenderLayout("<p>Obsah stránky</p>");

        Assert.That(cut.Markup, Does.Contain("Obsah stránky"));
    }

    [Test]
    public void Authenticated_ShowsEmailWhenNoFullName()
    {
        _fakeAuthState.SetState(new AuthState
        {
            Email = "user@test.cz",
            FullName = null,
            Role = "Parent"
        });

        var cut = RenderLayout();

        var dashLink = cut.Find("a[data-dashboard-link]");
        Assert.That(dashLink.TextContent, Does.Contain("user@test.cz"));
    }

    [Test]
    public void AuthStateChange_AnonymousToParent_SwitchesToDashboardLink()
    {
        _fakeAuthState.SetState(new AuthState());
        var cut = RenderLayout();

        // Initially shows login link
        Assert.That(cut.FindAll("a[data-login-link]").Count, Is.EqualTo(1));
        Assert.That(cut.FindAll("a[data-dashboard-link]").Count, Is.EqualTo(0));

        // Simulate auth state change (e.g., after inline registration + auto-login)
        _fakeAuthState.SetState(new AuthState
        {
            Email = "parent@test.cz",
            FullName = "Jana Nováková",
            Role = "Parent"
        });

        // After state change, should show dashboard link instead of login
        Assert.That(cut.FindAll("a[data-login-link]").Count, Is.EqualTo(0));
        var dashLink = cut.Find("a[data-dashboard-link]");
        Assert.That(dashLink.TextContent, Does.Contain("Jana Nováková"));
        Assert.That(dashLink.GetAttribute("href"), Is.EqualTo("/parent/camps"));
    }

    [Test]
    public void AuthStateChange_AnonymousToOrganizer_SwitchesToDashboardLink()
    {
        _fakeAuthState.SetState(new AuthState());
        var cut = RenderLayout();

        Assert.That(cut.FindAll("a[data-login-link]").Count, Is.EqualTo(1));

        _fakeAuthState.SetState(new AuthState
        {
            Email = "org@test.cz",
            Role = "Organizer"
        });

        var dashLink = cut.Find("a[data-dashboard-link]");
        Assert.That(dashLink.GetAttribute("href"), Is.EqualTo("/organizer/dashboard"));
    }

    [Test]
    public void AuthStateChange_AuthenticatedToAnonymous_SwitchesToLoginLink()
    {
        _fakeAuthState.SetState(new AuthState
        {
            Email = "user@test.cz",
            Role = "Parent"
        });
        var cut = RenderLayout();

        Assert.That(cut.FindAll("a[data-dashboard-link]").Count, Is.EqualTo(1));

        // Simulate logout
        _fakeAuthState.SetState(new AuthState());

        Assert.That(cut.FindAll("a[data-dashboard-link]").Count, Is.EqualTo(0));
        Assert.That(cut.FindAll("a[data-login-link]").Count, Is.EqualTo(1));
    }

    [Test]
    public async Task Dispose_UnsubscribesFromAuthStateChanged()
    {
        RenderLayout();
        Assert.That(_fakeAuthState.SubscriberCount, Is.EqualTo(1));

        await _ctx.DisposeComponentsAsync();

        Assert.That(_fakeAuthState.SubscriberCount, Is.EqualTo(0));
    }

    // The public pages carry the strip of the public demo above their header; an ordinary instance has none.
    [TestCase(true)]
    [TestCase(false)]
    public void ThePage_CarriesTheDemoStrip_OnlyOnTheDemo(bool demo)
    {
        _features.Demo = demo ? new Tabormat.Shared.DTOs.DemoInfoResponse() : null;

        var cut = RenderLayout();

        Assert.That(cut.FindAll("[data-demo-banner]"), demo ? Has.Count.EqualTo(1) : Is.Empty);
        if (demo)
        {
            Assert.That(cut.Markup.IndexOf("data-demo-banner", StringComparison.Ordinal),
                Is.LessThan(cut.Markup.IndexOf("data-public-header", StringComparison.Ordinal)), "the strip stands above the header");
        }
    }

    [Test]
    public void TeamMember_ReturnsFromPublicDetailToCampList()
    {
        _fakeAuthState.SetState(new AuthState { Role = "Organizer", TeamRole = TeamRole.Viewer, FullName = "Člen týmu" });
        var cut = RenderLayout();
        Assert.That(cut.Find("a[data-dashboard-link]").GetAttribute("href"), Is.EqualTo("/organizer/camps"));
    }

    private IRenderedComponent<PublicPageLayout> RenderLayout(string bodyContent = "<div>Body</div>")
    {
        return _ctx.Render<PublicPageLayout>(parameters => parameters
            .Add(p => p.Body, (RenderFragment)(builder =>
            {
                builder.AddMarkupContent(0, bodyContent);
            })));
    }
}
