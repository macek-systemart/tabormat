using Bunit;
using Fluxor;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Components.Layout;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Store.Auth;
using Tabormat.Frontend.Store.CampDetail;
using Tabormat.Frontend.Store.Inbox;
using Tabormat.Frontend.Store.Catalog;
using Tabormat.Frontend.Store.UI;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.Components.Layout;

/// <summary>
/// D-058: the camp detail and the application wizard are in the AppShell for a signed-in parent and in the public layout
/// for anyone else; the layout is chosen once per page, so a sign-in or an ended session inside the page never
/// re-creates the page (the wizard would lose what the parent typed).
/// </summary>
[TestFixture]
public class CampPageLayoutTests
{
    private BunitContext _ctx = null!;
    private FakeInstanceFeatures _features = null!;
    private FakeState<AuthState> _authState = null!;
    private FakeState<CatalogState> _catalogState = null!;
    private PageCounter _counter = null!;

    private static readonly AuthState Anonymous = new() { IsStoreInitialized = true };

    private static AuthState SignedIn(string role) => new()
    {
        IsAuthenticated = true,
        UserId = Guid.NewGuid(),
        Email = "rodic@example.cz",
        Role = role,
        IsStoreInitialized = true,
    };

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _features = new FakeInstanceFeatures();
        _authState = new FakeState<AuthState>();
        _ctx.Services.AddSingleton<IState<UIState>>(new FakeState<UIState>());
        _ctx.Services.AddSingleton<IState<AuthState>>(_authState);
        _ctx.Services.AddSingleton<IState<CampDetailState>>(new FakeState<CampDetailState>());
        _catalogState = new FakeState<CatalogState>();
        _ctx.Services.AddSingleton<IState<CatalogState>>(_catalogState);
        _ctx.Services.AddSingleton<IState<InboxState>>(new FakeState<InboxState>());
        _ctx.Services.AddSingleton<IDispatcher>(new RecordingDispatcher());
        _ctx.Services.AddSingleton<IThemeService>(new FakeThemeService());
        _ctx.Services.AddSingleton<INotificationService>(new FakeNotificationService());
        _ctx.Services.AddSingleton<IInstanceFeatures>(_features);
        _ctx.Services.AddSingleton<ITabormatApiClient>(new FakeTabormatApiClientBase());
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _ctx.Services.GetRequiredService<NavigationManager>().NavigateTo($"/parent/camps/{Guid.NewGuid()}");
        _counter = new PageCounter();
    }

    [TearDown]
    public void TearDown() => _ctx.Dispose();

    /// <summary>Per test instance, so tests running in parallel share no static state.</summary>
    private sealed class PageCounter
    {
        public int Initializations;
    }

    /// <summary>A page that counts how often it is created: a layout swap under it would create it again.</summary>
    private sealed class CountingPage : ComponentBase
    {
        [Parameter] public PageCounter Counter { get; set; } = null!;

        protected override void OnInitialized() => Counter.Initializations++;

        protected override void BuildRenderTree(RenderTreeBuilder builder) =>
            builder.AddMarkupContent(0, "<p data-page-body>Detail tábora</p>");
    }

    private RenderFragment Page => builder =>
    {
        builder.OpenComponent<CountingPage>(0);
        builder.AddAttribute(1, nameof(CountingPage.Counter), _counter);
        builder.CloseComponent();
    };

    private IRenderedComponent<CampPageLayout> Render() =>
        _ctx.Render<CampPageLayout>(p => p.Add(x => x.Body, Page));

    [Test]
    public void SignedInParent_GetsTheAppShellWithTheParentMenu()
    {
        _authState.Value = SignedIn("Parent");

        var cut = Render();

        Assert.That(cut.FindComponents<AppShell>(), Has.Count.EqualTo(1));
        Assert.That(cut.FindComponents<PublicPageLayout>(), Is.Empty);
        var menu = cut.Find("nav[aria-label='Hlavní navigace']");
        Assert.That(menu.QuerySelector("a[href='/parent/applications']")!.TextContent, Does.Contain("Moje přihlášky"));
        Assert.That(menu.QuerySelector("a[href='/parent/children']")!.TextContent, Does.Contain("Moje děti"));
        Assert.That(cut.FindAll("[data-page-body]"), Has.Count.EqualTo(1));
    }

    // UX review P5: the menu names the events after the catalog like the parent menu of the other pages (D-092): a placeholder until the
    // catalog is known, then its word ("Tábory" for a catalog of camps), not the neutral "Akce" of a menu without the catalog.
    [Test]
    public void SignedInParent_TheMenuNamesTheEventsAfterTheCatalog()
    {
        _authState.Value = SignedIn("Parent");

        var cut = Render();

        var item = cut.Find("nav[aria-label='Hlavní navigace'] a[href='/parent/camps']");
        Assert.That(item.QuerySelectorAll("[data-nav-pending]"), Has.Length.EqualTo(1), "the word waits for the catalog");

        cut.InvokeAsync(() => _catalogState.SetState(new CatalogState { IsResolved = true, CatalogEventTypes = [EventType.Camp] }));

        cut.WaitForAssertion(() =>
        {
            var resolved = cut.Find("nav[aria-label='Hlavní navigace'] a[href='/parent/camps']");
            Assert.That(resolved.TextContent, Does.Contain("Tábory").And.Not.Contain("Akce"));
            Assert.That(resolved.QuerySelectorAll("[data-nav-pending]"), Is.Empty);
        });
    }

    [TestCase(null)]
    [TestCase("Organizer")]
    [TestCase("Admin")]
    public void AnyoneElse_KeepsThePublicLayout(string? role)
    {
        _authState.Value = role is null ? Anonymous : SignedIn(role);

        var cut = Render();

        Assert.That(cut.FindComponents<PublicPageLayout>(), Has.Count.EqualTo(1));
        Assert.That(cut.FindComponents<AppShell>(), Is.Empty);
        Assert.That(cut.FindAll("[data-page-body]"), Has.Count.EqualTo(1));
    }

    // After F5 or a direct link the auth store reads the session first: no page until the layout is known, so the page
    // is created once, in the right layout.
    [Test]
    public void BeforeTheAuthStoreKnowsTheUser_ShowsOnlyLoading_ThenThePageOnce()
    {
        _authState.Value = new AuthState();

        var cut = Render();

        Assert.That(cut.FindAll("[data-camp-layout-loading][role='status']"), Has.Count.EqualTo(1));
        Assert.That(cut.FindAll("[data-page-body]"), Is.Empty);
        Assert.That(_counter.Initializations, Is.EqualTo(0));

        _authState.SetState(SignedIn("Parent"));

        cut.WaitForAssertion(() => Assert.That(cut.FindComponents<AppShell>(), Has.Count.EqualTo(1)));
        Assert.That(cut.FindAll("[data-camp-layout-loading]"), Is.Empty);
        Assert.That(_counter.Initializations, Is.EqualTo(1));
    }

    // The visitor signs in (or registers) inside the wizard: the page stays the same instance in the public layout.
    [Test]
    public void SignInInsideThePage_KeepsTheLayoutAndThePage()
    {
        _authState.Value = Anonymous;
        var cut = Render();

        _authState.SetState(SignedIn("Parent"));

        cut.WaitForAssertion(() => Assert.That(cut.FindComponents<PublicPageLayout>(), Has.Count.EqualTo(1)));
        Assert.That(cut.FindComponents<AppShell>(), Is.Empty);
        Assert.That(_counter.Initializations, Is.EqualTo(1), "the page is not created again");
    }

    // The session ends while the parent fills in the wizard: the page (with its recovery) stays, and so does the parent
    // menu instead of AppShell's fallback to the organizer's.
    [Test]
    public void SessionEndingInsideThePage_KeepsTheAppShellWithTheParentMenu()
    {
        _authState.Value = SignedIn("Parent");
        var cut = Render();

        _authState.SetState(new AuthState { IsStoreInitialized = true });

        cut.WaitForAssertion(() => Assert.That(cut.FindComponents<AppShell>(), Has.Count.EqualTo(1)));
        var menu = cut.Find("nav[aria-label='Hlavní navigace']");
        Assert.That(menu.QuerySelector("a[href='/parent/applications']"), Is.Not.Null);
        Assert.That(menu.QuerySelector("a[href='/organizer/dashboard']"), Is.Null);
        Assert.That(_counter.Initializations, Is.EqualTo(1));
    }

    // The next page (the wizard after the detail, the detail after "Zrušit") chooses again.
    [Test]
    public void TheNextPage_ChoosesAgain()
    {
        _authState.Value = Anonymous;
        var cut = Render();
        _authState.SetState(SignedIn("Parent"));

        _ctx.Services.GetRequiredService<NavigationManager>().NavigateTo($"/parent/camps/{Guid.NewGuid()}/apply");
        cut.Render(p => p.Add(x => x.Body, Page));

        Assert.That(cut.FindComponents<AppShell>(), Has.Count.EqualTo(1));
        Assert.That(cut.FindComponents<PublicPageLayout>(), Is.Empty);
    }

    // A query change (?draft=) stays on the same page and in the same layout.
    [Test]
    public void AQueryChange_KeepsTheLayout()
    {
        _authState.Value = Anonymous;
        var navigation = _ctx.Services.GetRequiredService<NavigationManager>();
        var path = new Uri(navigation.Uri).AbsolutePath;
        var cut = Render();
        _authState.SetState(SignedIn("Parent"));

        navigation.NavigateTo($"{path}?draft={Guid.NewGuid()}");
        cut.Render(p => p.Add(x => x.Body, Page));

        Assert.That(cut.FindComponents<PublicPageLayout>(), Has.Count.EqualTo(1));
        Assert.That(_counter.Initializations, Is.EqualTo(1));
    }
}
