using System.Net;
using Bunit;
using Bunit.TestDoubles;
using Fluxor;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Components.Feedback;
using Tabormat.Frontend.Components.Layout;
using Tabormat.Frontend.Layout;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Store.Auth;
using Tabormat.Frontend.Store.CampDetail;
using Tabormat.Frontend.Store.Inbox;
using Tabormat.Frontend.Store.Catalog;
using Tabormat.Frontend.Store.UI;
using Tabormat.Frontend.Tests.TestDoubles;

namespace Tabormat.Frontend.Tests.Layout;

/// <summary>
/// Pages use four different layouts and none of them nests another, so ToastHost and OfflineBanner
/// must live once in <see cref="App"/>, outside every layout. These tests render the real App router
/// at a page of each layout and check that toasts / the offline banner show up there.
/// </summary>
[TestFixture]
public class ToastAcrossLayoutsTests
{
    private const string AppShellUrl = "/organizer/camps/3f2504e0-4f89-11d3-9a0c-0305e82c3301/custom-fields";
    // Registration has no @layout of its own (it draws AuthFrame itself), so the router puts it in the default MainLayout.
    private const string MainLayoutUrl = "/auth/register";
    private const string PublicLayoutUrl = "/auth/forgot-password";
    private const string PublicPageLayoutUrl = "/zasady-ochrany-osobnich-udaju";

    private BunitContext _ctx = null!;

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;

        _ctx.Services.AddSingleton<TimeProvider>(new FakeTimeProvider());
        _ctx.Services.AddScoped<IToastService, ToastService>();
        _ctx.Services.AddScoped<INotificationService, NotificationService>();
        _ctx.Services.AddScoped<IThemeService, ThemeService>();
        _ctx.Services.AddScoped<IApiErrorHandler, ApiErrorHandler>();

        // Real Fluxor store, but only the features the layouts read (no effects, so no API/storage dependencies).
        _ctx.Services.AddFluxor(options => options.ScanTypes(typeof(UIState), typeof(AuthState), typeof(AuthReducers), typeof(CampDetailState), typeof(CatalogState), typeof(InboxState)));

        // Pages that fetch or call the API on load get inert doubles; the facts of the instance stay unknown (the fake throws, the read is silent).
        _ctx.Services.AddScoped<ITabormatApiClient, FakeTabormatApiClientBase>();
        _ctx.Services.AddSingleton<IInstanceFeatures>(new FakeInstanceFeatures());
        _ctx.Services.AddSingleton<IBrandStyles>(new FakeBrandStyles());
        _ctx.Services.AddSingleton<ISetupAvailability>(new FakeSetupAvailability());
        _ctx.Services.AddInstanceInfo();
        var api = new StubHttpMessageHandler();
        api.Respond(HttpStatusCode.NotFound);
        _ctx.Services.AddScoped(_ => new HttpClient(api) { BaseAddress = new Uri("http://localhost/") });

        var auth = _ctx.AddAuthorization();
        auth.SetAuthorized("organizer@example.com");
        auth.SetRoles("Organizer");
    }

    [TearDown]
    public void TearDown()
    {
        _ctx.Dispose();
    }

    private IRenderedComponent<App> RenderAppAt(string relativeUrl)
    {
        _ctx.Services.GetRequiredService<NavigationManager>().NavigateTo(relativeUrl);
        var cut = _ctx.Render<App>();
        _ctx.Services.GetRequiredService<IDispatcher>().Dispatch(new AuthStoreInitializedAction());
        return cut;
    }

    private INotificationService Notifications => _ctx.Services.GetRequiredService<INotificationService>();

    // === Toasts on every layout ===

    [Test]
    public void AppShellPage_ShowsToastAfterShowError()
    {
        var cut = RenderAppAt(AppShellUrl);
        cut.WaitForAssertion(() => Assert.That(cut.FindComponents<AppShell>(), Has.Count.EqualTo(1), "page should render inside AppShell"));

        Notifications.ShowError("Uložení se nezdařilo");

        cut.WaitForAssertion(() =>
        {
            var toast = cut.Find("[data-toast][role='alert']");
            Assert.That(toast.TextContent, Does.Contain("Uložení se nezdařilo"));
        });
    }

    [Test]
    public void MainLayoutPage_ShowsToastAfterShowSuccess()
    {
        var cut = RenderAppAt(MainLayoutUrl);
        cut.WaitForAssertion(() => Assert.That(cut.FindComponents<MainLayout>(), Has.Count.EqualTo(1), "page should render inside MainLayout"));

        Notifications.ShowSuccess("Uloženo");

        cut.WaitForAssertion(() => Assert.That(cut.Find("[data-toast]").TextContent, Does.Contain("Uloženo")));
    }

    [Test]
    public void PublicLayoutPage_ShowsToastAfterShowWarning()
    {
        var cut = RenderAppAt(PublicLayoutUrl);
        cut.WaitForAssertion(() => Assert.That(cut.FindComponents<PublicLayout>(), Has.Count.EqualTo(1), "page should render inside PublicLayout"));

        Notifications.ShowWarning("Pozor");

        cut.WaitForAssertion(() => Assert.That(cut.Find("[data-toast]").TextContent, Does.Contain("Pozor")));
    }

    [Test]
    public void PublicPageLayoutPage_ShowsToastAfterShowInfo()
    {
        var cut = RenderAppAt(PublicPageLayoutUrl);
        cut.WaitForAssertion(() => Assert.That(cut.FindComponents<PublicPageLayout>(), Has.Count.EqualTo(1), "page should render inside PublicPageLayout"));

        Notifications.ShowInfo("Informace");

        cut.WaitForAssertion(() => Assert.That(cut.Find("[data-toast]").TextContent, Does.Contain("Informace")));
    }

    [TestCase(AppShellUrl)]
    [TestCase(MainLayoutUrl)]
    [TestCase(PublicLayoutUrl)]
    [TestCase(PublicPageLayoutUrl)]
    public void EveryLayout_HasExactlyOneToastHostAndOneOfflineBanner(string url)
    {
        var cut = RenderAppAt(url);

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindComponents<ToastHost>(), Has.Count.EqualTo(1));
            Assert.That(cut.FindComponents<OfflineBanner>(), Has.Count.EqualTo(1));
            Assert.That(cut.FindAll("[data-toast-host]"), Has.Count.EqualTo(1));
        });
    }

    [Test]
    public void AppShellPage_ShowsOfflineBannerWhenBrowserIsOffline()
    {
        _ctx.JSInterop.Setup<bool>("Tabormat.isOffline").SetResult(true);

        var cut = RenderAppAt(AppShellUrl);

        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[data-offline-banner]"), Has.Count.EqualTo(1)));
    }
}
