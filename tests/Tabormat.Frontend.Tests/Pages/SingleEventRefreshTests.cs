using Bunit;
using Fluxor;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Store.Auth;
using Tabormat.Frontend.Store.Catalog;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;
using CampCatalogPage = Tabormat.Frontend.Pages.Parent.CampCatalog;
using IndexPage = Tabormat.Frontend.Pages.Index;

namespace Tabormat.Frontend.Tests.Pages;

/// <summary>
/// The single event mode is live data (the registration opens, the event fills up, the organizer switches the mode on), but the store learns it at the start of
/// the app. The two pages that show it (the public "/" and the parent's "/parent/camps") therefore ask <c>GET api/system/catalog</c> again whenever they open
/// over an answer the store already has: a second visit shows the new answer, while the new answer is on the way the old one stays (no skeleton, no flash of the
/// catalog), and a visit that opens while the start is still asking does not ask twice. These tests run the real store, its effect and its reducer over a fake API.
/// </summary>
[TestFixture]
public class SingleEventRefreshTests
{
    public enum Page
    {
        PublicHome,
        ParentCatalog
    }

    private BunitContext _ctx = null!;
    private CatalogApiClient _api = null!;

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _api = new CatalogApiClient();
        var notifications = new FakeNotificationService();
        _ctx.Services.AddSingleton<ITabormatApiClient>(_api);
        _ctx.Services.AddSingleton<INotificationService>(notifications);
        _ctx.Services.AddSingleton<IApiErrorHandler>(new ApiErrorHandler(notifications));
        _ctx.Services.AddSingleton(new ApiUrlProvider("http://localhost:5269"));
        _ctx.Services.AddSingleton<IState<AuthState>>(new FakeState<AuthState>(new AuthState { IsStoreInitialized = true }));
        _ctx.Services.AddSingleton<ISetupAvailability>(new FakeSetupAvailability());
        _ctx.Services.AddSingleton<IInstanceFeatures>(new FakeInstanceFeatures());
        _ctx.Services.AddFluxor(options => options.ScanTypes(typeof(CatalogState), typeof(CatalogReducers), typeof(CatalogEffects)));
    }

    [TearDown]
    public void TearDown() => _ctx.Dispose();

    /// <summary>The start of the app: the store initializes and its effect asks for the catalog, as in the browser.</summary>
    private Task StartAppAsync() => _ctx.Services.GetRequiredService<IStore>().InitializeAsync();

    private IRenderedComponent<IComponent> Visit(Page page) => page == Page.PublicHome ? _ctx.Render<IndexPage>() : _ctx.Render<CampCatalogPage>();

    private static CatalogInfoResponse OneEvent(string name, bool open = true) => new([EventType.Camp], new SingleEventHomeResponse
    {
        Camp = new PublicCampListItemResponse
        {
            Id = Guid.NewGuid(),
            Name = name,
            StartDate = new DateTime(2026, 7, 20),
            EndDate = new DateTime(2026, 7, 27),
            Price = 4500,
            Currency = "CZK",
            OrganizerName = "Orlíci z.s.",
            IsRegistrationOpen = open
        },
        OrganizationName = "Orlíci z.s.",
        Text = "Teď nic nevypisujeme."
    });

    private static CatalogInfoResponse TheCatalog() => new([EventType.Camp]);

    private static void ShowsTheEvent(IRenderedComponent<IComponent> cut, string name) =>
        cut.WaitForAssertion(() => Assert.That(cut.Find("[data-camp-id] h2").TextContent, Is.EqualTo(name)));

    [Test]
    public async Task ASecondVisit_ShowsTheNewAnswerOfTheApi([Values] Page page)
    {
        _api.Catalog = OneEvent("Letní tábor", open: false);
        await StartAppAsync();
        var first = Visit(page);
        ShowsTheEvent(first, "Letní tábor");
        Assert.That(first.Find("[data-registration-status]").TextContent.Trim(), Is.EqualTo("Registrace uzavřena"));
        await _ctx.DisposeComponentsAsync();
        _api.Catalog = OneEvent("Letní tábor", open: true);

        var second = Visit(page);

        second.WaitForAssertion(() => Assert.That(second.Find("[data-registration-status]").TextContent.Trim(), Is.EqualTo("Registrace otevřena")));
    }

    // The organizer switches the mode on and signs out in the same tab: "/" is the event now, not the catalog the tab started with.
    [Test]
    public async Task TheModeSwitchedOnMeanwhile_IsTheEventOnTheNextVisit([Values] Page page)
    {
        _api.Catalog = TheCatalog();
        await StartAppAsync();
        await _ctx.DisposeComponentsAsync();
        Visit(page);
        await _ctx.DisposeComponentsAsync();
        _api.Catalog = OneEvent("Letní tábor");

        var again = Visit(page);

        ShowsTheEvent(again, "Letní tábor");
        Assert.That(again.FindAll("[data-catalog-filters]"), Is.Empty);
    }

    // The old answer stays until the new one comes: neither the skeleton of an unknown catalog nor the catalog the event gives way to.
    [Test]
    public async Task WhileTheNewAnswerIsOnTheWay_TheOldEventStays([Values] Page page)
    {
        _api.Catalog = OneEvent("Letní tábor");
        await StartAppAsync();
        await _ctx.DisposeComponentsAsync();
        var gate = new TaskCompletionSource();
        _api.Gate = gate;
        _api.Catalog = OneEvent("Podzimní tábor");

        var cut = Visit(page);

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-camp-id] h2").TextContent, Is.EqualTo("Letní tábor"));
            Assert.That(cut.FindAll("[data-catalog-heading-pending]"), Is.Empty, "no skeleton on a reload");
            Assert.That(cut.FindAll("[data-catalog-filters]"), Is.Empty, "no flash of the catalog");
        });

        gate.SetResult();

        ShowsTheEvent(cut, "Podzimní tábor");
    }

    // A failed read does not take the event away: it is the answer the page already has.
    [Test]
    public async Task AFailedNewAnswer_LeavesTheOldEvent([Values] Page page)
    {
        _api.Catalog = OneEvent("Letní tábor");
        await StartAppAsync();
        await _ctx.DisposeComponentsAsync();
        _api.Failure = new HttpRequestException("offline");
        var callsBefore = _api.Calls;

        var cut = Visit(page);

        cut.WaitForAssertion(() => Assert.That(_api.Calls, Is.EqualTo(callsBefore + 1)));
        Assert.That(cut.Find("[data-camp-id] h2").TextContent, Is.EqualTo("Letní tábor"));
    }

    // The first visit of an app that is still asking at its start does not ask a second time: the start's answer is the one that comes.
    [Test]
    public async Task AVisitWhileTheStartIsStillAsking_DoesNotAskAgain([Values] Page page)
    {
        var gate = new TaskCompletionSource();
        _api.Gate = gate;
        _api.Catalog = OneEvent("Letní tábor");
        await StartAppAsync();

        var cut = Visit(page);
        Assert.That(cut.FindAll("[data-camp-id]"), Is.Empty, "unknown until the start's answer comes");
        gate.SetResult();

        ShowsTheEvent(cut, "Letní tábor");
        Assert.That(_api.Calls, Is.EqualTo(1));
    }

    private sealed class CatalogApiClient : FakeTabormatApiClientBase
    {
        public CatalogInfoResponse Catalog { get; set; } = new();

        public TaskCompletionSource? Gate { get; set; }

        public Exception? Failure { get; set; }

        public int Calls { get; private set; }

        public override async Task<CatalogInfoResponse> GetCatalogAsync(CancellationToken cancellationToken = default)
        {
            Calls++;
            var answer = Catalog;
            if (Gate is { } gate)
            {
                await gate.Task;
            }

            return Failure is null ? answer : throw Failure;
        }

        public override Task<PaginatedResponseOfPublicCampListItemResponse> GetPublicCampsAsync(
            string? search = null, int? minAge = null, int? maxAge = null,
            DateTimeOffset? dateFrom = null, DateTimeOffset? dateTo = null,
            string? location = null, int? page = null, int? pageSize = null,
            string? sortBy = null, CancellationToken ct = default) =>
            Task.FromResult(new PaginatedResponseOfPublicCampListItemResponse { Items = [], TotalCount = 0, Page = 1, PageSize = 12 });
    }
}
