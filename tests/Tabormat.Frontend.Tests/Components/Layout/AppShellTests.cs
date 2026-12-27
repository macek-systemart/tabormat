using Bunit;
using NUnit.Framework;
using Tabormat.Frontend.Auth;
using Tabormat.Frontend.Components.Layout;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Store.Auth;
using Tabormat.Frontend.Store.CampDetail;
using Tabormat.Frontend.Store.Inbox;
using Tabormat.Frontend.Store.Catalog;
using Tabormat.Frontend.Store.UI;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;
using Fluxor;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using AngleSharp.Dom;
using Tabormat.Frontend.Tests.TestDoubles;
using AppPages = Tabormat.Frontend.Pages;

namespace Tabormat.Frontend.Tests.Components.Layout;

[TestFixture]
public class AppShellTests
{
    private BunitContext _ctx = null!;
    private FakeInstanceFeatures _features = null!;
    private FakeState<UIState> _fakeUIState = null!;
    private FakeState<AuthState> _fakeAuthState = null!;
    private FakeState<CampDetailState> _fakeCampDetailState = null!;
    private FakeState<CatalogState> _fakePlatformState = null!;
    private FakeState<InboxState> _fakeInboxState = null!;
    private RecordingDispatcher _fakeDispatcher = null!;
    private FakeThemeService _fakeThemeService = null!;

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _features = new FakeInstanceFeatures();
        _fakeUIState = new FakeState<UIState>();
        _fakeAuthState = new FakeState<AuthState>(new AuthState
        {
            Email = "test@test.cz", Role = "Organizer", IsStoreInitialized = true, EventTypes = [EventType.Camp]
        });
        _fakeCampDetailState = new FakeState<CampDetailState>();
        _fakePlatformState = new FakeState<CatalogState>(new CatalogState { IsResolved = true, CatalogEventTypes = [EventType.Camp] });
        _fakeInboxState = new FakeState<InboxState>();
        _fakeDispatcher = new RecordingDispatcher();
        _ctx.Services.AddSingleton<IState<UIState>>(_fakeUIState);
        _ctx.Services.AddSingleton<IState<AuthState>>(_fakeAuthState);
        _ctx.Services.AddSingleton<IState<CampDetailState>>(_fakeCampDetailState);
        _ctx.Services.AddSingleton<IState<CatalogState>>(_fakePlatformState);
        _ctx.Services.AddSingleton<IState<InboxState>>(_fakeInboxState);
        _ctx.Services.AddSingleton<IDispatcher>(_fakeDispatcher);
        _fakeThemeService = new FakeThemeService();
        _ctx.Services.AddSingleton<IThemeService>(_fakeThemeService);
        _ctx.Services.AddSingleton<INotificationService>(new FakeNotificationService());
        _ctx.Services.AddSingleton<IInstanceFeatures>(_features);
        _ctx.Services.AddSingleton<Tabormat.Frontend.ApiClient.ITabormatApiClient>(new FakeTabormatApiClientBase());
    }

    [TearDown]
    public void TearDown()
    {
        _ctx.Dispose();
    }

    [Test]
    public void RendersSidebar_AsAside()
    {
        var cut = RenderAppShell();

        var aside = cut.Find("aside");
        Assert.That(aside, Is.Not.Null);
        Assert.That(aside.ClassList, Does.Contain("w-64"));
        Assert.That(aside.ClassList, Does.Contain("flex-shrink-0"));
        Assert.That(aside.ClassList, Does.Contain("bg-bg-sidebar"));
        Assert.That(aside.ClassList, Does.Contain("border-r"));
    }

    [Test]
    public void RendersHamburgerButton_VisibleOnMobile()
    {
        var cut = RenderAppShell();

        var button = cut.Find("header button");
        Assert.That(button, Is.Not.Null);
        Assert.That(button.ClassList, Does.Contain("lg:hidden"));
        var icon = button.QuerySelector("span.material-symbols-outlined");
        Assert.That(icon, Is.Not.Null);
        Assert.That(icon!.TextContent, Is.EqualTo("menu"));
    }

    [Test]
    public void HamburgerButton_HasAriaLabel()
    {
        var cut = RenderAppShell();

        var button = cut.Find("header button");
        Assert.That(button.GetAttribute("aria-label"), Is.Not.Null.And.Not.Empty);
    }

    [Test]
    public void RendersScrollableContentArea()
    {
        var cut = RenderAppShell();

        var scrollArea = cut.Find("main > [data-app-scroll]");
        Assert.That(scrollArea, Is.Not.Null);
        Assert.That(scrollArea.ClassList, Does.Contain("overflow-y-auto"));
    }

    // The e2e overflow check (tests/e2e/support/quality.ts) measures the content scroller by this marker.
    [Test]
    public void ScrollableContentArea_IsMarkedForTheOverflowCheck()
    {
        var cut = RenderAppShell();

        var marked = cut.FindAll("[data-app-scroll]");
        Assert.That(marked, Has.Count.EqualTo(1));
        Assert.That(marked[0].ParentElement!.TagName, Is.EqualTo("MAIN"));
        Assert.That(marked[0].ClassList, Does.Contain("overflow-y-auto"));
    }

    // Sticky action bars sit at the bottom of the scroller; scroll padding keeps a field focused by Tab above them
    // (WCAG 2.4.11). The Tab walk around such a bar, textareas included, is in tests/e2e/specs/flows/organizer.spec.ts.
    [Test]
    public void ScrollableContentArea_ReservesRoomForStickyActionBars()
    {
        var cut = RenderAppShell();

        Assert.That(cut.Find("[data-app-scroll]").ClassList, Does.Contain("scroll-pb-36"));
    }

    [Test]
    public void BodyContent_RenderedInsideScrollArea()
    {
        var cut = RenderAppShell("<p>Test body content</p>");

        var paragraph = cut.Find("p");
        Assert.That(paragraph.TextContent, Is.EqualTo("Test body content"));
    }

    private sealed class BadgeApi : FakeTabormatApiClientBase
    {
        public List<int?> PageSizes { get; } = [];

        public override Task<ConversationQueueResponse> ListApplicationConversationsAsync(Guid organizerId, Guid? campId = null,
            ConversationStatus? status = null, bool? unreadOnly = null, int? page = null, int? pageSize = null, CancellationToken cancellationToken = default)
        {
            PageSizes.Add(pageSize);
            return Task.FromResult(new ConversationQueueResponse([], 9, 1, 1, 2, 6));
        }
    }

    [TestCase(null)]
    [TestCase(TeamRole.Leader)]
    [TestCase(TeamRole.Viewer)]
    public void ConversationBadge_UsesUnreadThreadsNotNeedsReply_AndNeverQueriesAsViewer(TeamRole? role)
    {
        var api = new BadgeApi();
        _ctx.Services.AddSingleton<Tabormat.Frontend.ApiClient.ITabormatApiClient>(api);
        _fakeAuthState.SetState(_fakeAuthState.Value with { OrganizerId = Guid.NewGuid(), TeamRole = role });
        var cut = RenderAppShellWithDefaultSidebar();
        if (role == TeamRole.Viewer)
        {
            Assert.That(api.PageSizes, Is.Empty);
            Assert.That(cut.FindAll("a[href='/organizer/messages']"), Is.Empty);
            return;
        }
        Assert.That(api.PageSizes, Is.EqualTo(new int?[] { 1 }));
        var link = cut.Find("a[href='/organizer/messages']");
        Assert.That(link.QuerySelector("[data-nav-badge]")!.TextContent, Is.EqualTo("2"));
        Assert.That(link.TextContent, Does.Contain("2 nepřečtené konverzace"));
    }

    [TestCase(TeamRole.Leader, "Vedoucí")]
    [TestCase(TeamRole.Viewer, "Náhled")]
    public void TeamMember_OnlyLeaderHasMessages_AndNeverAsksForMail(TeamRole role, string label)
    {
        _fakeAuthState.SetState(_fakeAuthState.Value with { OrganizerId = Guid.NewGuid(), TeamRole = role });
        var cut = RenderAppShellWithDefaultSidebar();

        cut.Find("header button[aria-haspopup]").Click();

        Assert.That(cut.Find("[data-user-role]").TextContent, Is.EqualTo(label));
        Assert.That(cut.Find("[data-sidebar-logo]").GetAttribute("href"), Is.EqualTo("/organizer/camps"));
        Assert.That(cut.FindAll("nav a").Select(a => a.GetAttribute("href")), Is.EqualTo(role == TeamRole.Leader
            ? new[] { "/organizer/camps", "/organizer/messages" } : new[] { "/organizer/camps" }));
        Assert.That(cut.FindAll("a[role='menuitem']").Select(a => a.GetAttribute("href")), Is.EqualTo(new[] { "/auth/change-password" }));
        Assert.That(_fakeDispatcher.Actions.OfType<InboxUnreadCountRequestedAction>(), Is.Empty);
    }

    [TestCase(typeof(AppPages.Parent.CampDetail), true, true)]
    [TestCase(typeof(AppPages.Organizer.CampList), true, true)]
    [TestCase(typeof(AppPages.Auth.ChangePassword), true, true)]
    [TestCase(typeof(AppPages.Organizer.CampDetail), true, false)]
    [TestCase(typeof(AppPages.Organizer.CampCreate), true, false)]
    [TestCase(typeof(AppPages.Organizer.CampEdit), true, false)]
    [TestCase(typeof(AppPages.Organizer.CustomFieldBuilder), true, false)]
    [TestCase(typeof(AppPages.Organizer.ApplicationDetail), true, false)]
    [TestCase(typeof(AppPages.Organizer.Messages), true, false)]
    [TestCase(typeof(AppPages.Organizer.Dashboard), false, false)]
    [TestCase(typeof(AppPages.Organizer.InvoiceManagement), false, false)]
    [TestCase(typeof(AppPages.Organizer.EmailTemplateEditor), false, false)]
    [TestCase(typeof(AppPages.Organizer.ApplicationList), false, false)]
    [TestCase(typeof(AppPages.Organizer.Backups), false, false)]
    [TestCase(typeof(AppPages.Organizer.Inbox), false, false)]
    [TestCase(typeof(AppPages.Ai.ConnectAi), false, false)]
    public void DirectVisit_DoesNotMountForbiddenPages(Type page, bool leader, bool viewer)
    {
        _fakeAuthState.SetState(_fakeAuthState.Value with { TeamRole = TeamRole.Leader });
        var cut = _ctx.Render<TeamRouteGuard>(p => p.Add(x => x.PageType, page).AddChildContent("<p data-page-body></p>"));
        Assert.That(cut.FindAll("[data-page-body]").Any(), Is.EqualTo(leader));

        _fakeAuthState.SetState(_fakeAuthState.Value with { TeamRole = TeamRole.Viewer });
        cut.Render();
        Assert.That(cut.FindAll("[data-page-body]").Any(), Is.EqualTo(viewer));
        if (!viewer)
            Assert.That(cut.Find("[data-access-denied] a").GetAttribute("href"), Is.EqualTo("/organizer/camps"));
    }

    [Test]
    public void DirectVisit_WaitsForMembershipBeforeShowingThePage()
    {
        _fakeAuthState.SetState(new AuthState());
        var cut = _ctx.Render<TeamRouteGuard>(p => p.Add(x => x.PageType, typeof(AppPages.Organizer.Dashboard)).AddChildContent("<p data-dashboard></p>"));
        Assert.That(cut.FindAll("[data-dashboard]"), Is.Empty);

        _fakeAuthState.SetState(new AuthState { IsStoreInitialized = true, Role = "Organizer", TeamRole = TeamRole.Leader });
        Assert.That(cut.FindAll("[data-access-denied]"), Has.Count.EqualTo(1));
        Assert.That(cut.FindAll("[data-dashboard]"), Is.Empty);
    }

    [Test]
    public void ReturningToCampsFromAccessDenied_NeverMountsThePreviousBody()
    {
        _fakeAuthState.SetState(_fakeAuthState.Value with { TeamRole = TeamRole.Viewer });
        var deniedRenders = 0;
        void Page(ComponentParameterCollectionBuilder<TeamRouteGuard> p, Type page, RenderFragment content)
        {
            p.Add(x => x.PageType, page)
                .AddChildContent<LayoutView>(layout => layout.Add(x => x.Layout, typeof(AppShell)).AddChildContent(content));
        }

        var cut = _ctx.Render<TeamRouteGuard>(p => Page(p, typeof(AppPages.Organizer.Inbox), _ => deniedRenders++));
        Assert.That(cut.FindAll("[data-access-denied]"), Has.Count.EqualTo(1));
        cut.Render(p => Page(p, typeof(AppPages.Organizer.CampList), b => b.AddMarkupContent(0, "<p data-camps></p>")));
        Assert.That(cut.FindAll("[data-camps]"), Has.Count.EqualTo(1));
        Assert.That(deniedRenders, Is.Zero);
    }

    [Test]
    public void Body_NotRenderedUntilAuthStoreIsInitialized()
    {
        // F5 on /organizer/privacy-policy: the page must not run OnInitialized before OrganizerId is known.
        _fakeAuthState.SetState(new AuthState { IsStoreInitialized = false });

        var cut = RenderAppShell("<p data-page-body>Obsah stránky</p>");

        Assert.That(cut.FindAll("[data-page-body]"), Is.Empty);
        Assert.That(cut.FindAll("[data-app-shell-loading]"), Has.Count.EqualTo(1));
    }

    [Test]
    public void Body_RenderedOnceAuthStoreIsInitialized()
    {
        _fakeAuthState.SetState(new AuthState { IsStoreInitialized = false });
        var cut = RenderAppShell("<p data-page-body>Obsah stránky</p>");

        _fakeAuthState.SetState(new AuthState
        {
            IsAuthenticated = true, Role = "Organizer", OrganizerId = Guid.NewGuid(), IsStoreInitialized = true
        });
        cut.Render();

        Assert.That(cut.FindAll("[data-page-body]"), Has.Count.EqualTo(1));
        Assert.That(cut.FindAll("[data-app-shell-loading]"), Is.Empty);
    }

    [Test]
    public void SidebarSlot_RendersContent()
    {
        var cut = RenderAppShell(sidebarContent: "<nav>Sidebar nav</nav>");

        var aside = cut.Find("aside");
        var nav = aside.QuerySelector("nav");
        Assert.That(nav, Is.Not.Null);
        Assert.That(nav!.TextContent, Is.EqualTo("Sidebar nav"));
    }

    [Test]
    public void HeaderSlot_RendersContent()
    {
        var cut = RenderAppShell(headerContent: "<span class=\"test-header\">Header content</span>");

        var header = cut.Find("header");
        var testSpan = header.QuerySelector("span.test-header");
        Assert.That(testSpan, Is.Not.Null);
        Assert.That(testSpan!.TextContent, Is.EqualTo("Header content"));
    }

    [Test]
    public void ToggleSidebar_ShowsSidebarAndOverlay()
    {
        var cut = RenderAppShell();

        var button = cut.Find("header button");
        button.Click();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("aside").ClassList, Does.Not.Contain("hidden"));
            Assert.That(cut.FindAll("[data-sidebar-overlay]"), Has.Count.EqualTo(1));
            Assert.That(cut.Find("header button").GetAttribute("aria-expanded"), Is.EqualTo("true"));
        });
    }

    [Test]
    public void ToggleSidebar_IconChangesToClose()
    {
        var cut = RenderAppShell();

        var button = cut.Find("header button");
        button.Click();

        var icon = button.QuerySelector("span.material-symbols-outlined");
        Assert.That(icon!.TextContent, Is.EqualTo("close"));
    }

    [Test]
    public void OverlayClick_ClosesSidebar()
    {
        var cut = RenderAppShell();

        var button = cut.Find("header button");
        button.Click();

        var overlay = cut.Find("[data-sidebar-overlay]");
        Assert.That(overlay, Is.Not.Null);

        overlay.Click();

        var aside = cut.Find("aside");
        Assert.That(aside.ClassList, Does.Contain("hidden"));
        // The focus was on the menu's close button: it returns to the menu button instead of getting lost.
        Assert.That(_ctx.JSInterop.Invocations.Count(i => i.Identifier == "Blazor._internal.domWrapper.focus"), Is.EqualTo(2));
    }

    // Every role reaches its password page from the user menu; the parent deletes the account there too.
    [TestCase("Organizer", new[] { "Profil", "Změna hesla" })]
    [TestCase("Admin", new[] { "Změna hesla" })]
    [TestCase("Parent", new[] { "Heslo a účet" })]
    public void UserMenu_OffersThePasswordPageToEveryRole(string role, string[] expectedItems)
    {
        _fakeAuthState.SetState(new AuthState { Email = "test@test.cz", Role = role, IsStoreInitialized = true });
        var cut = RenderAppShellWithDefaultHeader();

        cut.Find("header button[aria-haspopup]").Click();

        var links = cut.FindAll("a[role='menuitem']");
        Assert.That(links.Select(a => a.QuerySelectorAll("span").Last().TextContent.Trim()), Is.EqualTo(expectedItems));
        Assert.That(cut.Find("[data-change-password-link]").GetAttribute("href"), Is.EqualTo("/auth/change-password"));
    }

    [Test]
    public void Navigation_ClosesOpenMobileMenu()
    {
        var cut = RenderAppShell();
        cut.Find("header button").Click();
        Assert.That(cut.FindAll("[data-sidebar-overlay]"), Has.Count.EqualTo(1));

        // A sidebar link click navigates within the same layout instance.
        var nav = _ctx.Services.GetRequiredService<NavigationManager>();
        cut.InvokeAsync(() => nav.NavigateTo("/organizer/camps/3f2504e0-4f89-11d3-9a0c-0305e82c3301/invoices"));

        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[data-sidebar-overlay]"), Is.Empty));
        Assert.That(cut.Find("aside").ClassList, Does.Contain("hidden"));
    }

    // Regression: the content scroller kept its scroll position across in-app navigation (Profil opened scrolled
    // down after leaving a long camp detail).
    [Test]
    public void Navigation_ToAnotherPage_ResetsTheContentScroll()
    {
        _ctx.JSInterop.SetupVoid("Tabormat.resetScroll", _ => true);
        var cut = RenderAppShell();
        var nav = _ctx.Services.GetRequiredService<NavigationManager>();

        cut.InvokeAsync(() => nav.NavigateTo("/organizer/profile"));

        cut.WaitForAssertion(() => Assert.That(ResetScrollCalls(), Is.EqualTo(1)));
        var invocation = _ctx.JSInterop.Invocations.Single(i => i.Identifier == "Tabormat.resetScroll");
        Assert.That(invocation.Arguments[0], Is.InstanceOf<ElementReference>());
    }

    [Test]
    public void Navigation_QueryOnly_KeepsTheContentScroll()
    {
        _ctx.JSInterop.SetupVoid("Tabormat.resetScroll", _ => true);
        var nav = _ctx.Services.GetRequiredService<NavigationManager>();
        nav.NavigateTo("/organizer/camps/3f2504e0-4f89-11d3-9a0c-0305e82c3301");
        var cut = RenderAppShell();

        cut.InvokeAsync(() => nav.NavigateTo("/organizer/camps/3f2504e0-4f89-11d3-9a0c-0305e82c3301?tab=participants"));
        cut.Render();

        Assert.That(ResetScrollCalls(), Is.Zero);
    }

    private int ResetScrollCalls() => _ctx.JSInterop.Invocations.Count(i => i.Identifier == "Tabormat.resetScroll");

    [Test]
    public void DoubleToggle_ClosesSidebar()
    {
        var cut = RenderAppShell();

        var button = cut.Find("header button");
        button.Click();
        Assert.That(cut.Find("aside").ClassList, Does.Not.Contain("hidden"));

        button.Click();
        Assert.That(cut.Find("aside").ClassList, Does.Contain("hidden"));
    }

    // Regression: with the System theme on a dark OS the page was dark, but the toggle showed the moon and
    // "Přepnout na tmavý režim", and its first click stored Dark without any visible change.
    [Test]
    public void ThemeToggle_SystemThemeOnDarkOs_OffersLightMode()
    {
        _fakeUIState.SetState(new UIState { Theme = ThemeMode.System, SystemPrefersDark = true });

        var cut = RenderAppShellWithDefaultHeader();

        var toggle = cut.Find("button[aria-label='Přepnout na světlý režim']");
        Assert.That(toggle.TextContent, Does.Contain("light_mode"));
    }

    [Test]
    public void ThemeToggle_SystemThemeOnDarkOs_FirstClickSwitchesToLight()
    {
        _fakeUIState.SetState(new UIState { Theme = ThemeMode.System, SystemPrefersDark = true });
        var cut = RenderAppShellWithDefaultHeader();

        cut.Find("button[aria-label='Přepnout na světlý režim']").Click();

        Assert.That(_fakeDispatcher.Actions.OfType<SetThemeAction>().Single().Theme, Is.EqualTo(ThemeMode.Light));
        Assert.That(_fakeThemeService.LastAppliedIsDark, Is.False);
    }

    [Test]
    public void ThemeToggle_SystemThemeOnLightOs_OffersDarkMode()
    {
        _fakeUIState.SetState(new UIState { Theme = ThemeMode.System, SystemPrefersDark = false });

        var cut = RenderAppShellWithDefaultHeader();

        Assert.That(cut.FindAll("button[aria-label='Přepnout na tmavý režim']"), Has.Count.EqualTo(1));
    }

    // The signed-in pages carry the strip of the public demo above their header; an ordinary instance has none.
    [TestCase(true)]
    [TestCase(false)]
    public void TheShell_CarriesTheDemoStrip_OnlyOnTheDemo(bool demo)
    {
        _features.Demo = demo ? new DemoInfoResponse() : null;

        var cut = RenderAppShellWithDefaultSidebar();

        cut.WaitForAssertion(() => Assert.That(cut.FindAll("main > [data-demo-banner]"), demo ? Has.Count.EqualTo(1) : Is.Empty));
    }

    private IRenderedComponent<AppShell> RenderAppShell(
        string bodyContent = "<div>Body</div>",
        string sidebarContent = "",
        string headerContent = "")
    {
        return _ctx.Render<AppShell>(parameters => parameters
            .Add(p => p.Body, (RenderFragment)(builder =>
            {
                builder.AddMarkupContent(0, bodyContent);
            }))
            .Add(p => p.SidebarContent, (RenderFragment)(builder =>
            {
                builder.AddMarkupContent(0, sidebarContent);
            }))
            .Add(p => p.HeaderContent, (RenderFragment)(builder =>
            {
                builder.AddMarkupContent(0, headerContent);
            })));
    }

    // === Breadcrumb tests ===

    private IRenderedComponent<AppShell> RenderAppShellWithDefaultSidebar()
    {
        return _ctx.Render<AppShell>(parameters => parameters
            .Add(p => p.Body, (RenderFragment)(builder =>
            {
                builder.AddMarkupContent(0, "<div>Body</div>");
            })));
    }

    private IRenderedComponent<AppShell> RenderAppShellWithDefaultHeader()
    {
        return _ctx.Render<AppShell>(parameters => parameters
            .Add(p => p.Body, (RenderFragment)(builder =>
            {
                builder.AddMarkupContent(0, "<div>Body</div>");
            }))
            .Add(p => p.SidebarContent, (RenderFragment)(builder =>
            {
                builder.AddMarkupContent(0, "");
            })));
    }

    [Test]
    public void Breadcrumb_QueryStringStripped_NoRawGuidShown()
    {
        var campId = Guid.NewGuid();
        _fakeCampDetailState.SetState(new CampDetailState
        {
            Camp = new CampDetailResponse { Id = campId, Name = "Letní tábor 2024" },
            ActiveTab = "participants"
        });

        var nav = _ctx.Services.GetRequiredService<NavigationManager>();
        nav.NavigateTo($"/organizer/camps/{campId}?tab=participants");

        var cut = RenderAppShellWithDefaultHeader();

        var breadcrumbNav = cut.Find("nav[aria-label]");
        var text = breadcrumbNav.TextContent;
        Assert.That(text, Does.Not.Contain(campId.ToString()));
        Assert.That(text, Does.Not.Contain("?tab="));
    }

    [Test]
    public void Breadcrumb_GuidReplacedWithCampName()
    {
        var campId = Guid.NewGuid();
        _fakeCampDetailState.SetState(new CampDetailState
        {
            Camp = new CampDetailResponse { Id = campId, Name = "Prázdninový kemp" },
            ActiveTab = "overview"
        });

        var nav = _ctx.Services.GetRequiredService<NavigationManager>();
        nav.NavigateTo($"/organizer/camps/{campId}");

        var cut = RenderAppShellWithDefaultHeader();

        var breadcrumbNav = cut.Find("nav[aria-label]");
        var text = breadcrumbNav.TextContent;
        Assert.That(text, Does.Contain("Prázdninový kemp"));
    }

    [Test]
    public void Breadcrumb_ApplicationDetail_ShowsCampNameOnlyForTheCampSegment()
    {
        var campId = Guid.NewGuid();
        var applicationId = Guid.NewGuid();
        _fakeCampDetailState.SetState(new CampDetailState
        {
            Camp = new CampDetailResponse { Id = campId, Name = "Letní tábor" }
        });
        var nav = _ctx.Services.GetRequiredService<NavigationManager>();
        nav.NavigateTo($"/organizer/camps/{campId}/participants/{applicationId}");

        var cut = RenderAppShellWithDefaultHeader();

        var labels = cut.Find("nav[aria-label]").QuerySelectorAll("li:not([aria-hidden])").Select(li => li.TextContent.Trim())
            .Where(t => t.Length > 0).ToList();
        Assert.That(labels.Count(l => l.Contains("Letní tábor")), Is.EqualTo(1), string.Join(" / ", labels));
        Assert.That(labels, Is.EqualTo(new[] { "Tábory", "Letní tábor", "Účastníci", "Detail přihlášky" }));
    }

    // "Účastníci" is a tab of the camp detail: its breadcrumb opens that tab (there is no participants page).
    [Test]
    public void Breadcrumb_ApplicationDetail_ParticipantsLinksToTheCampTab()
    {
        var campId = Guid.NewGuid();
        var nav = _ctx.Services.GetRequiredService<NavigationManager>();
        nav.NavigateTo($"/organizer/camps/{campId}/participants/{Guid.NewGuid()}");

        var cut = RenderAppShellWithDefaultHeader();

        var link = cut.FindAll("nav[aria-label] a").Single(a => a.TextContent.Trim() == "Účastníci");
        Assert.That(link.GetAttribute("href"), Is.EqualTo($"/organizer/camps/{campId}?tab=participants"));
    }

    // Regression: unknown segments showed the raw slug ("privacy-policy") and detail pages ended with the collection only.
    [TestCase("/organizer/privacy-policy", "Ochrana osobních údajů")]
    [TestCase("/organizer/mail-settings", "Nastavení pošty")]
    [TestCase("/organizer/inbox", "Pošta")]
    [TestCase("/organizer/messages", "Zprávy")]
    [TestCase("/organizer/backups", "Zálohy")]
    [TestCase("/organizer/api", "REST API")]
    [TestCase("/organizer/sign-in", "Přihlášení rodičů")]
    [TestCase("/organizer/inbox/3f2504e0-4f89-11d3-9a0c-0305e82c3301", "Detail zprávy")]
    [TestCase("/auth/change-password#profile-title", "Změna hesla")]
    [TestCase("/parent/children", "Moje děti")]
    [TestCase("/parent/applications", "Moje přihlášky")]
    [TestCase("/organizer/applications", "Přihlášky")]
    [TestCase("/organizer/documents", "Dokumenty ke kontrole")]
    [TestCase("/organizer/change-requests", "Žádosti o opravu")]
    [TestCase("/organizer/invoices?campId=3f2504e0-4f89-11d3-9a0c-0305e82c3301", "Neuhrazené faktury")]
    [TestCase("/organizer/camps/3f2504e0-4f89-11d3-9a0c-0305e82c3301/invoices", "Faktury")]
    [TestCase("/parent/applications/3f2504e0-4f89-11d3-9a0c-0305e82c3301", "Detail přihlášky")]
    [TestCase("/ai-asistent/nastroje", "Nástroje a nastavení")]
    [TestCase("/ukazka/posta", "Odeslaná pošta (ukázka)")]
    public void Breadcrumb_EveryAppShellSection_HasACzechLabel(string path, string expectedCurrent)
    {
        var nav = _ctx.Services.GetRequiredService<NavigationManager>();
        nav.NavigateTo(path);

        var cut = RenderAppShellWithDefaultHeader();

        var current = cut.Find("nav[aria-label] li[aria-current='page']");
        Assert.That(current.TextContent.Trim(), Is.EqualTo(expectedCurrent));
    }

    // B-200: the wizard completing an application continues its detail ("Zrušit" returns there), not the camp catalog.
    [Test]
    public void Breadcrumb_CompletingAnApplication_LeadsBackToItsDetail()
    {
        var applicationId = Guid.Parse("8b0d6c1e-3f4a-4c2b-9d7e-1a2b3c4d5e6f");
        var nav = _ctx.Services.GetRequiredService<NavigationManager>();
        nav.NavigateTo($"/parent/camps/3f2504e0-4f89-11d3-9a0c-0305e82c3301/apply?completion={applicationId}");

        var cut = RenderAppShellWithDefaultHeader();

        var items = cut.FindAll("nav[aria-label='Drobečková navigace'] li:not([aria-hidden])")
            .Select(li => (li.TextContent.Trim(), li.QuerySelector("a")?.GetAttribute("href")))
            .ToArray();
        Assert.That(items, Is.EqualTo(new (string, string?)[]
        {
            ("Moje přihlášky", "/parent/applications"),
            ("Detail přihlášky", $"/parent/applications/{applicationId}"),
            ("Doplnění", null),
        }));
    }

    [Test]
    public void MobileMenu_Escape_ClosesItAndReturnsFocusToTheMenuButton()
    {
        var cut = RenderAppShell();
        cut.Find("header button").Click();
        var focusCallsBefore = _ctx.JSInterop.Invocations.Count(i => i.Identifier == "Blazor._internal.domWrapper.focus");

        cut.Find("aside").KeyDown(new Microsoft.AspNetCore.Components.Web.KeyboardEventArgs { Key = "Escape" });

        Assert.That(cut.FindAll("[data-sidebar-overlay]"), Is.Empty);
        Assert.That(cut.Find("aside").ClassList, Does.Contain("hidden"));
        Assert.That(_ctx.JSInterop.Invocations.Count(i => i.Identifier == "Blazor._internal.domWrapper.focus"), Is.EqualTo(focusCallsBefore + 1));
    }

    // B-042: the open mobile menu covers the header's menu button, so it has its own close button and takes the focus.
    [Test]
    public void MobileMenu_Open_HasItsOwnCloseButtonWhichGetsTheFocus()
    {
        var cut = RenderAppShell();
        Assert.That(cut.FindAll("[data-sidebar-close]"), Is.Empty, "no close button while the menu is closed");

        cut.Find("header button").Click();

        var close = cut.Find("aside [data-sidebar-close]");
        Assert.That(close.GetAttribute("aria-label"), Is.EqualTo("Zavřít menu"));
        Assert.That(close.ClassList, Does.Contain("h-11").And.Contain("w-11"));
        Assert.That(_ctx.JSInterop.Invocations.Count(i => i.Identifier == "Blazor._internal.domWrapper.focus"), Is.EqualTo(1));
        // B-074: the covered header button is not a second "Zavřít menu" for the keyboard and screen readers.
        Assert.That(cut.Find("header button").HasAttribute("inert"), Is.True);
        Assert.That(cut.Find("main").HasAttribute("inert"), Is.True);
    }

    [Test]
    public void MobileMenu_Closed_HeaderMenuButtonIsReachable()
    {
        var cut = RenderAppShell();

        Assert.That(cut.Find("header button").HasAttribute("inert"), Is.False);
    }

    [Test]
    public void MobileMenu_CloseButton_ClosesItAndReturnsFocusToTheMenuButton()
    {
        var cut = RenderAppShell();
        cut.Find("header button").Click();

        cut.Find("[data-sidebar-close]").Click();

        Assert.That(cut.Find("aside").ClassList, Does.Contain("hidden"));
        Assert.That(cut.FindAll("[data-sidebar-overlay]"), Is.Empty);
        Assert.That(cut.Find("main").HasAttribute("inert"), Is.False);
        Assert.That(_ctx.JSInterop.Invocations.Count(i => i.Identifier == "Blazor._internal.domWrapper.focus"), Is.EqualTo(2));
    }

    [Test]
    public void HamburgerButton_IsA44pxTouchTarget()
    {
        var cut = RenderAppShell();
        var button = cut.Find("header button");
        Assert.That(button.ClassList, Does.Contain("h-11"));
        Assert.That(button.ClassList, Does.Contain("w-11"));
    }

    [TestCase("/parent/applications/{0}")]
    [TestCase("/organizer/camps/{0}")]
    public void Breadcrumb_GuidOfAnotherEntity_DoesNotShowPreviouslyLoadedCampName(string pathFormat)
    {
        _fakeCampDetailState.SetState(new CampDetailState
        {
            Camp = new CampDetailResponse { Id = Guid.NewGuid(), Name = "Cizí tábor z dřívější návštěvy" }
        });
        var nav = _ctx.Services.GetRequiredService<NavigationManager>();
        nav.NavigateTo(string.Format(pathFormat, Guid.NewGuid()));

        var cut = RenderAppShellWithDefaultHeader();

        Assert.That(cut.Find("nav[aria-label]").TextContent, Does.Not.Contain("Cizí tábor z dřívější návštěvy"));
    }

    [Test]
    public void Breadcrumb_OverviewTab_NoTabSegment()
    {
        var campId = Guid.NewGuid();
        _fakeCampDetailState.SetState(new CampDetailState
        {
            Camp = new CampDetailResponse { Id = campId, Name = "Letní tábor" },
            ActiveTab = "overview"
        });

        var nav = _ctx.Services.GetRequiredService<NavigationManager>();
        nav.NavigateTo($"/organizer/camps/{campId}");

        var cut = RenderAppShellWithDefaultHeader();

        var breadcrumbNav = cut.Find("nav[aria-label]");
        var text = breadcrumbNav.TextContent;
        Assert.That(text, Does.Not.Contain("Přehled"));
        Assert.That(text, Does.Contain("Letní tábor"));
    }

    [Test]
    public void Breadcrumb_ParticipantsTab_ShowsTabSegment()
    {
        var campId = Guid.NewGuid();
        _fakeCampDetailState.SetState(new CampDetailState
        {
            Camp = new CampDetailResponse { Id = campId, Name = "Letní tábor" },
            ActiveTab = "participants"
        });

        var nav = _ctx.Services.GetRequiredService<NavigationManager>();
        nav.NavigateTo($"/organizer/camps/{campId}");

        var cut = RenderAppShellWithDefaultHeader();

        var breadcrumbNav = cut.Find("nav[aria-label]");
        var text = breadcrumbNav.TextContent;
        Assert.That(text, Does.Contain("Letní tábor"));
        Assert.That(text, Does.Contain("Účastníci"));
    }

    [Test]
    public void Breadcrumb_InvoicesTab_ShowsTabSegment()
    {
        var campId = Guid.NewGuid();
        _fakeCampDetailState.SetState(new CampDetailState
        {
            Camp = new CampDetailResponse { Id = campId, Name = "Letní tábor" },
            ActiveTab = "invoices"
        });

        var nav = _ctx.Services.GetRequiredService<NavigationManager>();
        nav.NavigateTo($"/organizer/camps/{campId}");

        var cut = RenderAppShellWithDefaultHeader();

        var breadcrumbNav = cut.Find("nav[aria-label]");
        var text = breadcrumbNav.TextContent;
        Assert.That(text, Does.Contain("Faktury"));
    }

    [Test]
    public void Breadcrumb_SubPage_NoTabSegmentAdded()
    {
        var campId = Guid.NewGuid();
        _fakeCampDetailState.SetState(new CampDetailState
        {
            Camp = new CampDetailResponse { Id = campId, Name = "Letní tábor" },
            ActiveTab = "participants"
        });

        var nav = _ctx.Services.GetRequiredService<NavigationManager>();
        nav.NavigateTo($"/organizer/camps/{campId}/invoices");

        var cut = RenderAppShellWithDefaultHeader();

        var contentItems = cut.FindAll("nav[aria-label] ol li")
            .Where(li => li.GetAttribute("aria-hidden") == null)
            .ToList();
        // Should show: Tábory / Letní tábor / Faktury (from URL, not tab state)
        Assert.That(contentItems.Count, Is.EqualTo(3));
    }

    [Test]
    public void Breadcrumb_NoCampLoaded_GuidSkipped()
    {
        var campId = Guid.NewGuid();
        // No camp data loaded (default state)

        var nav = _ctx.Services.GetRequiredService<NavigationManager>();
        nav.NavigateTo($"/organizer/camps/{campId}");

        var cut = RenderAppShellWithDefaultHeader();

        var breadcrumbNav = cut.Find("nav[aria-label]");
        var text = breadcrumbNav.TextContent;
        Assert.That(text, Does.Not.Contain(campId.ToString()));
    }

    [Test]
    public void Breadcrumb_TabChange_UpdatesBreadcrumb()
    {
        var campId = Guid.NewGuid();
        _fakeCampDetailState.SetState(new CampDetailState
        {
            Camp = new CampDetailResponse { Id = campId, Name = "Letní tábor" },
            ActiveTab = "overview"
        });

        var nav = _ctx.Services.GetRequiredService<NavigationManager>();
        nav.NavigateTo($"/organizer/camps/{campId}");

        var cut = RenderAppShellWithDefaultHeader();

        // Initially no tab segment for overview
        var breadcrumbNav = cut.Find("nav[aria-label]");
        Assert.That(breadcrumbNav.TextContent, Does.Not.Contain("Dokumenty"));

        // Switch to documents tab via state change
        _fakeCampDetailState.SetState(new CampDetailState
        {
            Camp = new CampDetailResponse { Id = campId, Name = "Letní tábor" },
            ActiveTab = "documents"
        });

        cut.WaitForAssertion(() =>
        {
            breadcrumbNav = cut.Find("nav[aria-label]");
            Assert.That(breadcrumbNav.TextContent, Does.Contain("Dokumenty"));
        });
    }

    [Test]
    public void Breadcrumb_EmailTemplatesTab_ShowsTabSegment()
    {
        var campId = Guid.NewGuid();
        _fakeCampDetailState.SetState(new CampDetailState
        {
            Camp = new CampDetailResponse { Id = campId, Name = "Letní tábor" },
            ActiveTab = "email-templates"
        });

        var nav = _ctx.Services.GetRequiredService<NavigationManager>();
        nav.NavigateTo($"/organizer/camps/{campId}");

        var cut = RenderAppShellWithDefaultHeader();

        var breadcrumbNav = cut.Find("nav[aria-label]");
        Assert.That(breadcrumbNav.TextContent, Does.Contain("E-mailové šablony"));
    }

    [Test]
    public void Breadcrumb_CustomFieldsTab_ShowsTabSegment()
    {
        var campId = Guid.NewGuid();
        _fakeCampDetailState.SetState(new CampDetailState
        {
            Camp = new CampDetailResponse { Id = campId, Name = "Letní tábor" },
            ActiveTab = "custom-fields"
        });

        var nav = _ctx.Services.GetRequiredService<NavigationManager>();
        nav.NavigateTo($"/organizer/camps/{campId}");

        var cut = RenderAppShellWithDefaultHeader();

        var breadcrumbNav = cut.Find("nav[aria-label]");
        Assert.That(breadcrumbNav.TextContent, Does.Contain("Vlastní pole"));
    }

    // === Events named after the types in context (D-092) ===

    private static string MenuItemText(IRenderedComponent<AppShell> cut, string href) =>
        cut.Find($"aside nav a[href='{href}'] span:last-child").TextContent.Trim();

    private static List<string> BreadcrumbLabels(IRenderedComponent<AppShell> cut) =>
        cut.Find("nav[aria-label]").QuerySelectorAll("li:not([aria-hidden])").Select(li => li.TextContent.Trim())
            .Where(t => t.Length > 0).ToList();

    // An organizer: the item of the events is named after the types of their events: camps only → "Tábory", one other type → its plural, a mix → "Akce", no event yet → "Tábory".
    [TestCase("Organizer", "/organizer/camps", new[] { EventType.Camp }, "Tábory")]
    [TestCase("Organizer", "/organizer/camps", new[] { EventType.Training }, "Soustředění")]
    [TestCase("Organizer", "/organizer/camps", new[] { EventType.Camp, EventType.Training }, "Akce")]
    [TestCase("Organizer", "/organizer/camps", new[] { EventType.Camp, EventType.Camp }, "Tábory")]
    [TestCase("Organizer", "/organizer/camps", new EventType[0], "Tábory")]
    public void Menu_NamesTheEventsAfterTheTypesOfTheUsersEvents(string role, string href, EventType[] types, string expected)
    {
        _fakeAuthState.SetState(new AuthState { Email = "test@test.cz", Role = role, IsStoreInitialized = true, EventTypes = types });

        var cut = RenderAppShellWithDefaultSidebar();

        Assert.That(MenuItemText(cut, href), Is.EqualTo(expected));
    }

    // The layout tells the menu whether the instance offers the AI assistant; a parent loses the item while it is off.
    [TestCase(true, true)]
    [TestCase(false, false)]
    public void Menu_OfAParent_HasTheAiAssistant_OnlyWhileTheInstanceOffersIt(bool available, bool listed)
    {
        _features.McpAvailable = available;
        _fakeAuthState.SetState(new AuthState { Email = "test@test.cz", Role = "Parent", IsStoreInitialized = true });

        var cut = RenderAppShellWithDefaultSidebar();

        cut.WaitForAssertion(() => Assert.That(cut.FindAll("nav a[href='/ai-asistent']"), listed ? Has.Count.EqualTo(1) : Is.Empty));
    }

    // The layout tells the menu whether the instance is the public demo; only there the menu links the mail the demo kept.
    [TestCase("Organizer", true)]
    [TestCase("Parent", true)]
    [TestCase("Organizer", false)]
    [TestCase("Parent", false)]
    public void Menu_LinksTheKeptMail_OnlyOnTheDemo(string role, bool demo)
    {
        _features.Demo = demo ? new DemoInfoResponse() : null;
        _fakeAuthState.SetState(new AuthState { Email = "test@test.cz", Role = role, IsStoreInitialized = true });

        var cut = RenderAppShellWithDefaultSidebar();

        cut.WaitForAssertion(() => Assert.That(cut.FindAll("nav a[href='/ukazka/posta']"), demo ? Has.Count.EqualTo(1) : Is.Empty));
    }

    // An answer without the types (an older server) is no knowledge of the events: "akce" is right for any of them.
    [TestCase("Organizer", "/organizer/camps")]
    public void Menu_WithoutTheTypesFromTheServer_SaysAkce(string role, string href)
    {
        _fakeAuthState.SetState(new AuthState { Email = "test@test.cz", Role = role, IsStoreInitialized = true, EventTypes = null });

        var cut = RenderAppShellWithDefaultSidebar();

        Assert.That(MenuItemText(cut, href), Is.EqualTo("Akce"));
    }

    // A parent sees the events the catalog offers.
    [TestCase(new[] { EventType.Camp }, "Tábory")]
    [TestCase(new[] { EventType.Training }, "Soustředění")]
    [TestCase(new[] { EventType.Camp, EventType.Training }, "Akce")]
    [TestCase(new EventType[0], "Tábory")]
    public void Menu_OfAParent_NamesTheEventsAfterTheTypesTheCatalogOffers(EventType[] offered, string expected)
    {
        _fakeAuthState.SetState(new AuthState { Email = "rodic@test.cz", Role = "Parent", IsStoreInitialized = true });
        _fakePlatformState.SetState(new CatalogState { IsResolved = true, CatalogEventTypes = offered });

        var cut = RenderAppShellWithDefaultSidebar();

        Assert.That(MenuItemText(cut, "/parent/camps"), Is.EqualTo(expected));
    }

    // The catalog failed to load or the server sends no types: the parent's menu says "Akce" and stays that way.
    [Test]
    public void Menu_OfAParent_WhenThePlatformGivesNoTypes_SaysAkce()
    {
        _fakeAuthState.SetState(new AuthState { Email = "rodic@test.cz", Role = "Parent", IsStoreInitialized = true });
        _fakePlatformState.SetState(new CatalogState { IsResolved = true, CatalogEventTypes = null });

        var cut = RenderAppShellWithDefaultSidebar();

        Assert.That(MenuItemText(cut, "/parent/camps"), Is.EqualTo("Akce"));
    }

    // Right after a reload the sidebar is drawn before the store knows the user: the item shows a placeholder, then the
    // word, and never a word that changes.
    [Test]
    public void Menu_OfAnOrganizer_WhileTheStoreIsNotInitialized_ShowsAPlaceholder_ThenTheWord()
    {
        _fakeAuthState.SetState(new AuthState { Role = "Organizer", IsStoreInitialized = false });
        var cut = RenderAppShellWithDefaultSidebar();

        var item = cut.Find("aside nav a[href='/organizer/camps']");
        Assert.That(item.QuerySelector("[data-nav-pending]"), Is.Not.Null);
        Assert.That(item.TextContent, Does.Not.Contain("Tábory").And.Not.Contain("Akce"));

        _fakeAuthState.SetState(new AuthState
        {
            Email = "org@test.cz", Role = "Organizer", IsStoreInitialized = true, EventTypes = [EventType.Training]
        });

        Assert.That(MenuItemText(cut, "/organizer/camps"), Is.EqualTo("Soustředění"));
        Assert.That(cut.FindAll("aside nav [data-nav-pending]"), Is.Empty);
    }

    [Test]
    public void Menu_OfAParent_UntilThePlatformAnswers_ShowsAPlaceholder_ThenTheWord()
    {
        _fakeAuthState.SetState(new AuthState { Email = "rodic@test.cz", Role = "Parent", IsStoreInitialized = true });
        _fakePlatformState.SetState(new CatalogState());
        var cut = RenderAppShellWithDefaultSidebar();

        Assert.That(cut.Find("aside nav a[href='/parent/camps'] [data-nav-pending]"), Is.Not.Null);

        _fakePlatformState.SetState(new CatalogState { IsResolved = true, CatalogEventTypes = [EventType.Camp, EventType.Training] });

        Assert.That(MenuItemText(cut, "/parent/camps"), Is.EqualTo("Akce"));
    }

    // UX review B-233: right after a reload the role comes with the user. Until then an admin or a parent saw the organizer's
    // menu ("Přihlášky", "Profil", "Ochrana údajů", role "Pořadatel") swapped for their own a moment later; now the menu
    // waits with placeholders and no role label, and only the right menu appears.
    [TestCase("Admin", "/ai-asistent", "Administrátor")]
    [TestCase("Parent", "/parent/children", "Rodič")]
    [TestCase("Organizer", "/organizer/profile", "Pořadatel")]
    public void Menu_BeforeTheRoleIsKnown_ShowsPlaceholdersOnly_ThenTheMenuOfTheRole(string role, string href, string roleLabel)
    {
        _fakeAuthState.SetState(new AuthState { IsStoreInitialized = false });
        _fakePlatformState.SetState(new CatalogState { IsResolved = true, CatalogEventTypes = [EventType.Camp] });
        var cut = RenderAppShellWithDefaultSidebar();

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("aside nav a"), Is.Empty, "no item of another role's menu");
            Assert.That(cut.FindAll("aside nav [data-nav-pending]"), Is.Not.Empty);
            Assert.That(cut.Find("aside nav .sr-only").TextContent, Is.EqualTo("Načítání…"));
            Assert.That(cut.Find("[data-user-role]").TextContent.Trim(), Is.Empty, "no role label yet");
        });

        _fakeAuthState.SetState(new AuthState { Email = "user@test.cz", Role = role, IsStoreInitialized = true, EventTypes = [EventType.Camp] });

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll($"aside nav a[href='{href}']"), Has.Count.EqualTo(1));
            Assert.That(cut.FindAll("aside nav [data-nav-pending]"), Is.Empty);
            Assert.That(cut.Find("[data-user-role]").TextContent.Trim(), Is.EqualTo(roleLabel));
        });
    }

    // The organizer creates, changes or deletes an event: the types are read again and the menu follows at once.
    [Test]
    public void Menu_FollowsTheTypesWhenTheyChange()
    {
        var cut = RenderAppShellWithDefaultSidebar();
        Assert.That(MenuItemText(cut, "/organizer/camps"), Is.EqualTo("Tábory"));

        _fakeAuthState.SetState(_fakeAuthState.Value with { EventTypes = [EventType.Camp, EventType.Training] });

        Assert.That(MenuItemText(cut, "/organizer/camps"), Is.EqualTo("Akce"));
    }

    [TestCase(new[] { EventType.Camp }, "Tábory", "Detail tábora")]
    [TestCase(new[] { EventType.Training }, "Soustředění", "Detail soustředění")]
    [TestCase(new[] { EventType.Camp, EventType.Training }, "Akce", "Detail akce")]
    public void Breadcrumb_NamesTheEventsAfterTheTypesInContext(EventType[] types, string collection, string detail)
    {
        _fakeAuthState.SetState(_fakeAuthState.Value with { EventTypes = types });
        var campId = Guid.NewGuid();
        _ctx.Services.GetRequiredService<NavigationManager>().NavigateTo($"/organizer/camps/{campId}/invoices");

        var cut = RenderAppShellWithDefaultHeader();

        Assert.That(BreadcrumbLabels(cut), Is.EqualTo(new[] { collection, detail, "Faktury" }));
    }

    // While the word is not known yet the breadcrumbs leave the items of the events out instead of changing them later.
    [Test]
    public void Breadcrumb_WhileTheStoreIsNotInitialized_LeavesTheEventsOut_ThenNamesThem()
    {
        _fakeAuthState.SetState(new AuthState { Role = "Organizer", IsStoreInitialized = false });
        _ctx.Services.GetRequiredService<NavigationManager>().NavigateTo($"/organizer/camps/{Guid.NewGuid()}/invoices");

        var cut = RenderAppShellWithDefaultHeader();

        Assert.That(BreadcrumbLabels(cut), Is.EqualTo(new[] { "Faktury" }));

        _fakeAuthState.SetState(new AuthState
        {
            Email = "org@test.cz", Role = "Organizer", IsStoreInitialized = true, EventTypes = [EventType.Training]
        });

        Assert.That(BreadcrumbLabels(cut), Is.EqualTo(new[] { "Soustředění", "Detail soustředění", "Faktury" }));
    }

    // === The mailbox badge and its refresh (D-101) ===

    private static AuthState SignedInOrganizer(string role = "Organizer", Guid? organizerId = null) => new()
    {
        Email = "test@test.cz", Role = role, IsStoreInitialized = true, EventTypes = [EventType.Camp],
        OrganizerId = organizerId ?? Guid.NewGuid()
    };

    [Test]
    public void Inbox_AnOrganizerOpeningAPage_AsksForTheUnreadCount_AParentOrTheAdminDoesNot()
    {
        _fakeAuthState.SetStateWithoutNotify(SignedInOrganizer());
        RenderAppShellWithDefaultSidebar();
        Assert.That(_fakeDispatcher.OfType<InboxUnreadCountRequestedAction>().Select(a => a.Force), Is.EqualTo(new[] { false }));

        _fakeDispatcher.Clear();
        _fakeAuthState.SetStateWithoutNotify(new AuthState { Email = "p@test.cz", Role = "Parent", UserId = Guid.NewGuid(), IsStoreInitialized = true });
        RenderAppShellWithDefaultSidebar();
        _fakeAuthState.SetStateWithoutNotify(new AuthState { Email = "a@test.cz", Role = "Admin", UserId = Guid.NewGuid(), IsStoreInitialized = true });
        RenderAppShellWithDefaultSidebar();
        Assert.That(_fakeDispatcher.OfType<InboxUnreadCountRequestedAction>(), Is.Empty);
    }

    [Test]
    public void Inbox_TheOrganizerBecomingKnownAfterAReload_AsksForTheUnreadCount()
    {
        _fakeAuthState.SetStateWithoutNotify(new AuthState { IsStoreInitialized = false });
        RenderAppShellWithDefaultSidebar();
        Assert.That(_fakeDispatcher.OfType<InboxUnreadCountRequestedAction>(), Is.Empty);

        _fakeAuthState.SetState(SignedInOrganizer());

        Assert.That(_fakeDispatcher.OfType<InboxUnreadCountRequestedAction>().Count(), Is.EqualTo(1));
    }

    [Test]
    public void Inbox_ANewPage_AsksAgain_AFilterInTheQueryDoesNot()
    {
        _fakeAuthState.SetStateWithoutNotify(SignedInOrganizer());
        var nav = _ctx.Services.GetRequiredService<NavigationManager>();
        nav.NavigateTo("/organizer/inbox");
        RenderAppShellWithDefaultSidebar();
        _fakeDispatcher.Clear();

        nav.NavigateTo("/organizer/inbox?unread=true");
        Assert.That(_fakeDispatcher.OfType<InboxUnreadCountRequestedAction>(), Is.Empty, "the same page, another filter");

        nav.NavigateTo("/organizer/dashboard");
        Assert.That(_fakeDispatcher.OfType<InboxUnreadCountRequestedAction>().Count(), Is.EqualTo(1));
    }

    [Test]
    public void Inbox_TheMenuShowsTheBadgeOnceTheServerAnswered_AndFollowsTheStore()
    {
        _fakeAuthState.SetStateWithoutNotify(SignedInOrganizer());
        var cut = RenderAppShellWithDefaultSidebar();
        Assert.That(cut.FindAll("[data-nav-badge]"), Is.Empty, "no number before the first answer");

        _fakeInboxState.SetState(new InboxState { IsLoaded = true, UnreadCount = 3 });
        Assert.That(cut.Find("aside nav a[href='/organizer/inbox'] [data-nav-badge]").TextContent.Trim(), Is.EqualTo("3"));

        _fakeInboxState.SetState(new InboxState { IsLoaded = true, UnreadCount = 0 });
        Assert.That(cut.FindAll("[data-nav-badge]"), Is.Empty, "nothing unread, no badge");
    }

    [Test]
    public void Inbox_ANumberLeftInTheStoreIsNeverShownToAnotherRole()
    {
        _fakeAuthState.SetStateWithoutNotify(new AuthState { Email = "a@test.cz", Role = "Admin", UserId = Guid.NewGuid(), IsStoreInitialized = true });
        _fakeInboxState.SetStateWithoutNotify(new InboxState { IsLoaded = true, UnreadCount = 5 });

        var cut = RenderAppShellWithDefaultSidebar();

        Assert.That(cut.FindAll("[data-nav-badge]"), Is.Empty);
    }

    [Test]
    public void Breadcrumb_InboxDetail_LeadsBackToTheList()
    {
        var nav = _ctx.Services.GetRequiredService<NavigationManager>();
        nav.NavigateTo("/organizer/inbox/3f2504e0-4f89-11d3-9a0c-0305e82c3301");

        var cut = RenderAppShellWithDefaultHeader();

        Assert.That(BreadcrumbLabels(cut), Is.EqualTo(new[] { "Pošta", "Detail zprávy" }));
        var list = cut.FindAll("nav[aria-label] a").Single(a => a.TextContent.Trim() == "Pošta");
        Assert.That(list.GetAttribute("href"), Is.EqualTo("/organizer/inbox"));
    }

    // The way back from a message goes to the list as the organizer left it (the Inbox store remembers its address).
    [Test]
    public void Breadcrumb_InboxDetail_LeadsBackToTheListWithItsFilters()
    {
        _fakeInboxState.Value = new InboxState { ListUri = "/organizer/inbox?view=unread&page=2" };
        var nav = _ctx.Services.GetRequiredService<NavigationManager>();
        nav.NavigateTo("/organizer/inbox/3f2504e0-4f89-11d3-9a0c-0305e82c3301");

        var cut = RenderAppShellWithDefaultHeader();

        var list = cut.FindAll("nav[aria-label] a").Single(a => a.TextContent.Trim() == "Pošta");
        Assert.That(list.GetAttribute("href"), Is.EqualTo("/organizer/inbox?view=unread&page=2"));
    }

    // On the list itself the crumb is the list: nothing follows it, the address of the page stays.
    [Test]
    public void Breadcrumb_InboxList_KeepsItsOwnAddress()
    {
        _fakeInboxState.Value = new InboxState { ListUri = "/organizer/inbox?view=unread" };
        var nav = _ctx.Services.GetRequiredService<NavigationManager>();
        nav.NavigateTo("/organizer/inbox?view=archive");

        var cut = RenderAppShellWithDefaultHeader();

        Assert.That(BreadcrumbLabels(cut), Is.EqualTo(new[] { "Pošta" }));
        Assert.That(cut.FindAll("nav[aria-label] a"), Is.Empty, "the current page is not a link");
    }

    [Test]
    public async Task Dispose_UnsubscribesFromEveryStore()
    {
        RenderAppShell();
        // Every store has one listener, the shell (the catalog is the parent's menu, D-092).
        Assert.That(new[]
            {
                _fakeUIState.SubscriberCount, _fakeAuthState.SubscriberCount, _fakeCampDetailState.SubscriberCount,
                _fakePlatformState.SubscriberCount, _fakeInboxState.SubscriberCount
            },
            Is.EqualTo(new[] { 1, 1, 1, 1, 1 }), "the shell listens to the stores while rendered");

        await _ctx.DisposeComponentsAsync();

        Assert.That(new[]
            {
                _fakeUIState.SubscriberCount, _fakeAuthState.SubscriberCount, _fakeCampDetailState.SubscriberCount,
                _fakePlatformState.SubscriberCount, _fakeInboxState.SubscriberCount
            },
            Is.All.EqualTo(0));
    }
}
