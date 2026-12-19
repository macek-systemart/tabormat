using Bunit;
using Fluxor;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Store.Auth;
using Tabormat.Frontend.Store.Catalog;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using CampCatalogPage = Tabormat.Frontend.Pages.Parent.CampCatalog;
using IndexPage = Tabormat.Frontend.Pages.Index;

namespace Tabormat.Frontend.Tests.Pages;

/// <summary>
/// The single event mode on the two pages that show the catalog, the public "/" and the parent's "/parent/camps": while the instance answered that it has one
/// event (or the text for the time it has none), the page is that card or text instead of the heading, the filters and the grid. The mode is the answer of
/// <c>GET api/system/catalog</c> kept in <see cref="CatalogState"/>; the list of the catalog still loads, but nothing of it shows.
/// </summary>
[TestFixture]
public class SingleEventHomeTests
{
    public enum Page
    {
        PublicHome,
        ParentCatalog
    }

    private BunitContext _ctx = null!;
    private ListApiClient _apiClient = null!;
    private FakeState<CatalogState> _platform = null!;
    private FakeInstanceFeatures _features = null!;
    private FakeSetupAvailability _setup = null!;

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _apiClient = new ListApiClient();
        var notifications = new FakeNotificationService();
        _ctx.Services.AddSingleton<ITabormatApiClient>(_apiClient);
        _platform = _ctx.Services.AddPlatformOfEvents();
        _ctx.Services.AddSingleton<INotificationService>(notifications);
        _ctx.Services.AddSingleton<IApiErrorHandler>(new ApiErrorHandler(notifications));
        _ctx.Services.AddSingleton(new ApiUrlProvider("http://localhost:5269"));
        _ctx.Services.AddSingleton<IState<AuthState>>(new FakeState<AuthState>(new AuthState { IsStoreInitialized = true }));
        _ctx.Services.AddSingleton<IDispatcher>(new RecordingDispatcher());
        _setup = new FakeSetupAvailability();
        _ctx.Services.AddSingleton<ISetupAvailability>(_setup);
        _features = new FakeInstanceFeatures();
        _ctx.Services.AddSingleton<IInstanceFeatures>(_features);
    }

    [TearDown]
    public void TearDown() => _ctx.Dispose();

    private IRenderedComponent<IComponent> RenderPage(Page page) => page == Page.PublicHome ? _ctx.Render<IndexPage>() : _ctx.Render<CampCatalogPage>();

    private static PublicCampListItemResponse Camp(string name = "Letní tábor", bool open = true, DateTime? opensAt = null) => new()
    {
        Id = Guid.NewGuid(),
        Name = name,
        StartDate = new DateTime(2026, 7, 20),
        EndDate = new DateTime(2026, 7, 27),
        Price = 4500,
        Currency = "CZK",
        OrganizerName = "Orlíci z.s.",
        IsRegistrationOpen = open,
        RegistrationOpensAt = opensAt
    };

    private void SingleEventMode(PublicCampListItemResponse? camp, string text = SingleEventHome.DefaultNoEventText, string? website = "https://orlici.example/") =>
        _platform.SetStateWithoutNotify(new CatalogState
        {
            IsResolved = true,
            CatalogEventTypes = [Tabormat.Shared.Enums.EventType.Camp],
            SingleEvent = new SingleEventHomeResponse { Camp = camp, Text = text, OrganizationName = "Orlíci z.s.", WebsiteUrl = website }
        });

    [Test]
    public void WithOneEvent_ThePageIsItsCard_WithoutTheCatalog([Values] Page page)
    {
        var camp = Camp();
        SingleEventMode(camp);
        _apiClient.Result = ListOf(Camp("Jiný tábor"));

        var cut = RenderPage(page);

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-camp-id]"), Has.Count.EqualTo(1));
            Assert.That(cut.Find("[data-camp-id]").GetAttribute("data-camp-id"), Is.EqualTo(camp.Id.ToString()));
            Assert.That(cut.Find("[data-camp-id] h2").TextContent, Is.EqualTo("Letní tábor"));
            Assert.That(cut.FindAll("input"), Is.Empty, "no search and no filters");
            Assert.That(cut.FindAll("[data-catalog-filters]"), Is.Empty);
            Assert.That(cut.Markup, Does.Not.Contain("Katalog"));
            Assert.That(cut.Markup, Does.Not.Contain("Jiný tábor"), "the list of the catalog does not show in the mode");
            Assert.That(cut.FindAll("h1"), Has.Count.EqualTo(1));
            Assert.That(cut.Find("h1").ClassList, Does.Contain("sr-only"));
            Assert.That(cut.Find("h1").TextContent, Is.EqualTo("Orlíci z.s."));
        });
    }

    [Test]
    public void WithOneEventThatOpensLater_TheCardSaysWhen([Values] Page page)
    {
        SingleEventMode(Camp(open: false, opensAt: new DateTime(2026, 6, 1, 7, 0, 0, DateTimeKind.Utc)));

        var cut = RenderPage(page);

        Assert.That(cut.Find("[data-registration-status][data-registration-opens]").TextContent.Trim(), Is.EqualTo("Registrace se otevře 01.06.2026 09:00"));
    }

    [Test]
    public void WithoutAnEvent_ThePageIsTheTextOfTheOrganizer_AndTheLinkToItsWeb([Values] Page page)
    {
        SingleEventMode(camp: null, text: "Teď nic nevypisujeme.\nPodívejte se na web.");
        _apiClient.Result = ListOf(Camp("Jiný tábor"));

        var cut = RenderPage(page);

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-single-event-text]").TextContent, Is.EqualTo("Teď nic nevypisujeme.\nPodívejte se na web."));
            Assert.That(cut.Find("a[data-single-event-website]").GetAttribute("href"), Is.EqualTo("https://orlici.example/"));
            Assert.That(cut.FindAll("[data-camp-id]"), Is.Empty);
            Assert.That(cut.FindAll("input"), Is.Empty);
            Assert.That(cut.Markup, Does.Not.Contain("Jiný tábor"));
            Assert.That(cut.Markup, Does.Not.Contain("Katalog"));
        });
    }

    [Test]
    public void WithoutAnEventAndWithoutAWeb_ThereIsOnlyTheText([Values] Page page)
    {
        SingleEventMode(camp: null, website: null);

        var cut = RenderPage(page);

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-single-event-text]").TextContent, Is.EqualTo(SingleEventHome.DefaultNoEventText));
            Assert.That(cut.FindAll("a[data-single-event-website]"), Is.Empty);
        });
    }

    [Test]
    public void AFailedListOfTheCatalog_DoesNotHideTheEvent([Values] Page page)
    {
        SingleEventMode(Camp());
        _apiClient.Failure = new HttpRequestException("offline");

        var cut = RenderPage(page);

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-camp-id]"), Has.Count.EqualTo(1));
            Assert.That(cut.FindAll("[data-error-state]"), Is.Empty, "the list is not what the page shows");
        });
    }

    [Test]
    public void UntilThePlatformAnswers_ThePageShowsNeitherTheCatalogNorTheEvent_ThenTheEvent([Values] Page page)
    {
        _platform.SetStateWithoutNotify(new CatalogState());
        _apiClient.Result = ListOf(Camp("Jiný tábor"));

        var cut = RenderPage(page);

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-camp-id]"), Is.Empty, "the catalog would give way to the event in a moment");
            Assert.That(cut.FindAll("input"), Is.Empty);
            Assert.That(cut.FindAll("[data-single-event]"), Is.Empty);
        });

        var camp = Camp();
        SingleEventMode(camp);
        _platform.NotifyChanged();

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-camp-id]"), Has.Count.EqualTo(1));
            Assert.That(cut.Find("[data-camp-id]").GetAttribute("data-camp-id"), Is.EqualTo(camp.Id.ToString()));
        });
    }

    [Test]
    public void WithoutTheMode_ThePageIsTheCatalog([Values] Page page)
    {
        _apiClient.Result = ListOf(Camp("Letní tábor"));

        var cut = RenderPage(page);

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-single-event]"), Is.Empty);
            Assert.That(cut.Find("h1").TextContent, Does.Contain("Katalog"));
            Assert.That(cut.FindAll("[data-catalog-filters]"), Has.Count.EqualTo(1));
            Assert.That(cut.FindAll("[data-camp-id]"), Has.Count.EqualTo(1));
        });
    }

    [Test]
    public void ThePublicHome_StillShowsTheSetupNoticeAndTheDemoInvitation_InTheMode()
    {
        SingleEventMode(Camp());
        _setup.Open = true;
        _features.Demo = DemoTestAccounts.Info();

        var cut = RenderPage(Page.PublicHome);

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-setup-notice]"), Has.Count.EqualTo(1));
            Assert.That(cut.FindAll("[data-demo-invitation]"), Has.Count.EqualTo(1));
            Assert.That(cut.FindAll("[data-camp-id]"), Has.Count.EqualTo(1));
        });
    }

    // The title of the tab names the event (the name of the organization comes behind it), or the home page when there is no event.
    [TestCase(Page.PublicHome, "Letní tábor", true)]
    [TestCase(Page.ParentCatalog, "Letní tábor", true)]
    [TestCase(Page.PublicHome, "Úvodní stránka", false)]
    [TestCase(Page.ParentCatalog, "Úvodní stránka", false)]
    public void TheTitleOfThePage_IsTheEvent_OrTheHomePage(Page page, string expected, bool withEvent)
    {
        SingleEventMode(withEvent ? Camp("Letní tábor") : null);
        var head = _ctx.Render<HeadOutlet>();

        RenderPage(page);

        Assert.That(head.Find("title").TextContent, Does.StartWith($"{expected} –"));
    }

    [TestCase(Page.PublicHome)]
    [TestCase(Page.ParentCatalog)]
    public void WithoutTheMode_TheTitleOfThePage_IsTheCatalog(Page page)
    {
        var head = _ctx.Render<HeadOutlet>();

        RenderPage(page);

        Assert.That(head.Find("title").TextContent, Does.StartWith("Katalog táborů –"));
    }

    private static PaginatedResponseOfPublicCampListItemResponse ListOf(params PublicCampListItemResponse[] camps) => new()
    {
        Items = camps.ToList(),
        TotalCount = camps.Length,
        Page = 1,
        PageSize = 12
    };

    private sealed class ListApiClient : FakeTabormatApiClientBase
    {
        public PaginatedResponseOfPublicCampListItemResponse Result { get; set; } = ListOf();
        public Exception? Failure { get; set; }

        public override Task<PaginatedResponseOfPublicCampListItemResponse> GetPublicCampsAsync(
            string? search = null, int? minAge = null, int? maxAge = null,
            DateTimeOffset? dateFrom = null, DateTimeOffset? dateTo = null,
            string? location = null, int? page = null, int? pageSize = null,
            string? sortBy = null, CancellationToken ct = default) =>
            Failure is null ? Task.FromResult(Result) : Task.FromException<PaginatedResponseOfPublicCampListItemResponse>(Failure);
    }
}
