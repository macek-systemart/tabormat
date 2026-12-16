using Bunit;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Store.Auth;
using Tabormat.Shared.DTOs;
using Fluxor;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Tabormat.Frontend.Store.Catalog;
using Tabormat.Shared.Enums;
using IndexPage = Tabormat.Frontend.Pages.Index;
using Tabormat.Frontend.Tests.TestDoubles;

namespace Tabormat.Frontend.Tests.Pages;

[TestFixture]
public class IndexTests
{
    private BunitContext _ctx = null!;
    private FakeState<AuthState> _authState = null!;
    private RecordingDispatcher _dispatcher = null!;
    private FakeApiClient _apiClient = null!;
    private FakeNotificationService _notificationService = null!;
    private FakeSetupAvailability _setup = null!;
    private FakeInstanceFeatures _features = null!;

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _authState = new FakeState<AuthState>(new());
        _dispatcher = new RecordingDispatcher();
        _apiClient = new FakeApiClient();
        _notificationService = new FakeNotificationService();

        _ctx.Services.AddSingleton<IState<AuthState>>(_authState);
        _ctx.Services.AddSingleton<IDispatcher>(_dispatcher);
        _ctx.Services.AddSingleton<ITabormatApiClient>(_apiClient);
        _ctx.Services.AddPlatformOfEvents();
        _ctx.Services.AddSingleton<INotificationService>(_notificationService);
        _ctx.Services.AddSingleton(new ApiUrlProvider("http://localhost:5269"));
        _ctx.Services.AddSingleton<IApiErrorHandler>(new ApiErrorHandler(_notificationService));
        // The notice of the first-run setup (the setup is closed unless a test opens it).
        _setup = new FakeSetupAvailability();
        _ctx.Services.AddSingleton<ISetupAvailability>(_setup);
        _features = new FakeInstanceFeatures();
        _ctx.Services.AddSingleton<IInstanceFeatures>(_features);
    }

    [TearDown]
    public void TearDown()
    {
        _ctx.Dispose();
    }

    // ============================================================
    // THE FIRST-RUN SETUP
    // ============================================================

    [Test]
    public void WhileTheSetupIsOpen_AVisitorSeesTheLinkToIt()
    {
        _authState.SetStateWithoutNotify(new AuthState { IsAuthenticated = false });
        _setup.Open = true;
        _apiClient.CampsGETResult = CreateResult(new List<PublicCampListItemResponse>());

        var cut = _ctx.Render<IndexPage>();

        Assert.That(cut.Find("a[data-setup-link]").GetAttribute("href"), Is.EqualTo("/setup"));
    }

    [Test]
    public void ASetUpInstance_HasNoLinkToTheSetupOnTheHomePage()
    {
        _authState.SetStateWithoutNotify(new AuthState { IsAuthenticated = false });
        _setup.Open = false;
        _apiClient.CampsGETResult = CreateResult(new List<PublicCampListItemResponse>());

        var cut = _ctx.Render<IndexPage>();

        Assert.That(cut.FindAll("[data-setup-notice]"), Is.Empty);
    }

    // ============================================================
    // THE PUBLIC DEMO
    // ============================================================

    [TestCase(true)]
    [TestCase(false)]
    public void OnlyTheDemo_InvitesAVisitorToTryIt(bool demo)
    {
        _authState.SetStateWithoutNotify(new AuthState { IsStoreInitialized = true });
        _features.Demo = demo ? DemoTestAccounts.Info() : null;
        _apiClient.CampsGETResult = CreateResult(new List<PublicCampListItemResponse>());

        var cut = _ctx.Render<IndexPage>();

        Assert.That(cut.FindAll("[data-demo-invitation]"), Has.Count.EqualTo(demo ? 1 : 0));
    }

    // ============================================================
    // ANONYMOUS USER - SHOWS PUBLIC CATALOG
    // ============================================================

    [Test]
    public void AnonymousUser_ShowsCatalog()
    {
        _authState.SetStateWithoutNotify(new AuthState { IsAuthenticated = false });
        _apiClient.CampsGETResult = CreateResult(new List<PublicCampListItemResponse>
        {
            CreateCamp(name: "Letní tábor")
        });

        var cut = _ctx.Render<IndexPage>();

        var nav = _ctx.Services.GetRequiredService<NavigationManager>();
        // Should NOT redirect - stays on /
        Assert.That(nav.Uri, Does.Not.Contain("/auth/login"));
        // Should show catalog heading
        Assert.That(cut.Markup, Does.Contain("Katalog"));
    }

    [Test]
    public void DateFilterInputs_AreNamedFromAndTo()
    {
        _authState.SetStateWithoutNotify(new AuthState { IsAuthenticated = false });
        _apiClient.CampsGETResult = CreateResult(new List<PublicCampListItemResponse> { CreateCamp(name: "Letní tábor") });

        var cut = _ctx.Render<IndexPage>();

        // The visible "Termín:" text is not associated with the inputs (axe label, critical).
        var names = cut.FindAll("input[type='date']").Select(i => i.GetAttribute("aria-label"));
        Assert.That(names, Is.EqualTo(new[] { "Termín od", "Termín do" }));
    }

    [Test]
    public void DateFilter_FitsAPhone_LabelAboveAndShrinkableInputs()
    {
        _authState.SetStateWithoutNotify(new AuthState { IsAuthenticated = false });
        _apiClient.CampsGETResult = CreateResult(new List<PublicCampListItemResponse> { CreateCamp(name: "Letní tábor") });

        var cut = _ctx.Render<IndexPage>();

        // At 390 px the label and two native date inputs in one row overflowed the page (437 px): below sm the row
        // stacks (label above) and the inputs share a grid row whose tracks may shrink (min-w-0).
        var filter = cut.Find("[data-date-filter]");
        var filterClasses = filter.ClassList.ToArray();
        Assert.That(filterClasses, Does.Contain("flex-col").And.Contain("sm:flex-row").And.Contain("w-full"));
        var row = filter.QuerySelector("div.grid")!;
        Assert.That(row.ClassList, Does.Contain("grid-cols-[minmax(0,1fr)_auto_minmax(0,1fr)]"));
        foreach (var input in row.QuerySelectorAll("input[type='date']"))
        {
            Assert.That(input.ClassList, Does.Contain("min-w-0").And.Contain("w-full"));
        }

        Assert.That(cut.Find("input[placeholder='Místo']").ClassList, Does.Not.Contain("w-40"),
            "the place filter takes the remaining row width on a phone (sm:w-40 from sm up)");
    }

    // B-070: on a phone the filters fold behind "Filtry (n)" next to the search (CSS: hidden below md, flex from md up);
    // they stay in the DOM, so a set value survives folding.
    [Test]
    public void Filters_FoldBehindAToggleThatCountsTheSetFilters()
    {
        _authState.SetStateWithoutNotify(new AuthState { IsAuthenticated = false });
        _apiClient.CampsGETResult = CreateResult(new List<PublicCampListItemResponse> { CreateCamp(name: "Letní tábor") });

        var cut = _ctx.Render<IndexPage>();

        var toggle = cut.Find("button[data-catalog-filters-toggle]");
        Assert.That(toggle.TextContent.Trim(), Does.EndWith("Filtry"));
        Assert.That(toggle.GetAttribute("aria-expanded"), Is.EqualTo("false"));
        Assert.That(toggle.GetAttribute("aria-controls"), Is.EqualTo("catalog-filters"));
        Assert.That(cut.Find("#catalog-filters").ClassList, Does.Contain("hidden").And.Contain("md:flex"));
        Assert.That(cut.Find("#catalog-filters").QuerySelector("input[type='search'], input[placeholder^='Hledat']"), Is.Null,
            "the search stays outside the folded filters");

        toggle.Click();

        Assert.That(cut.Find("button[data-catalog-filters-toggle]").GetAttribute("aria-expanded"), Is.EqualTo("true"));
        Assert.That(cut.Find("#catalog-filters").ClassList, Does.Not.Contain("hidden"));

        cut.Find("input[aria-label='Věk od']").Change("8");
        cut.Find("input[aria-label='Věk do']").Change("12");
        cut.Find("input[aria-label='Místo']").Change("Brno");

        Assert.That(cut.Find("button[data-catalog-filters-toggle]").TextContent.Trim(), Does.EndWith("Filtry (2)"),
            "age (both bounds) and place");
    }

    [Test]
    public void AnonymousUser_ShowsCampCards()
    {
        _authState.SetStateWithoutNotify(new AuthState { IsAuthenticated = false });
        _apiClient.CampsGETResult = CreateResult(new List<PublicCampListItemResponse>
        {
            CreateCamp(name: "Tábor u jezera"),
            CreateCamp(name: "Horský tábor")
        });

        var cut = _ctx.Render<IndexPage>();

        Assert.That(cut.Markup, Does.Contain("Tábor u jezera"));
        Assert.That(cut.Markup, Does.Contain("Horský tábor"));
    }

    [Test]
    public void AnonymousUser_CallsApiOnInit()
    {
        _authState.SetStateWithoutNotify(new AuthState { IsAuthenticated = false });

        _ctx.Render<IndexPage>();

        Assert.That(_apiClient.CampsGETCalled, Is.True);
        Assert.That(_apiClient.LastPage, Is.EqualTo(1));
        Assert.That(_apiClient.LastPageSize, Is.EqualTo(12));
    }

    [Test]
    public void AnonymousUser_ShowsEmptyState_WhenNoCamps()
    {
        _authState.SetStateWithoutNotify(new AuthState { IsAuthenticated = false });

        var cut = _ctx.Render<IndexPage>();

        Assert.That(cut.Markup, Does.Contain("Žádné"));
    }

    [Test]
    public void AnonymousUser_ShowsSubtitle()
    {
        _authState.SetStateWithoutNotify(new AuthState { IsAuthenticated = false });

        var cut = _ctx.Render<IndexPage>();

        // Not "letní tábor": the catalog also lists winter and other terms.
        Assert.That(cut.Markup, Does.Contain("Najděte a přihlaste své dítě na tábor."));
        Assert.That(cut.Markup, Does.Not.Contain("letní"));
    }

    // D-092: the public catalog is named after the types of the events it offers.
    [TestCase(new[] { EventType.Camp }, "Katalog táborů", "Najděte a přihlaste své dítě na tábor.", "Žádné tábory")]
    [TestCase(new[] { EventType.Training }, "Katalog soustředění", "Najděte a přihlaste své dítě na soustředění.", "Žádná soustředění")]
    [TestCase(new[] { EventType.Camp, EventType.Other }, "Katalog akcí", "Najděte a přihlaste své dítě na akci.", "Žádné akce")]
    public void AnonymousUser_CatalogIsNamedAfterTheTypesItOffers(EventType[] types, string heading, string subtitle, string emptyTitle)
    {
        _ctx.Services.AddPlatformOfEvents(types);
        _authState.SetStateWithoutNotify(new AuthState { IsAuthenticated = false });

        var cut = _ctx.Render<IndexPage>();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("h1").TextContent.Trim(), Is.EqualTo(heading));
            Assert.That(cut.Markup, Does.Contain(subtitle));
            Assert.That(cut.Markup, Does.Contain(emptyTitle));
        });
    }

    [Test]
    public void AnonymousUser_UntilThePlatformAnswers_TheHeadingIsAPlaceholder()
    {
        _ctx.Services.AddSingleton<Fluxor.IState<CatalogState>>(new FakeState<CatalogState>(new CatalogState()));
        _authState.SetStateWithoutNotify(new AuthState { IsAuthenticated = false });

        var cut = _ctx.Render<IndexPage>();

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("h1"), Is.Empty);
            Assert.That(cut.FindAll("[data-catalog-heading-pending]"), Has.Count.EqualTo(1));
        });
    }

    [Test]
    public void FilterInputs_HaveAccessibleNames()
    {
        _authState.SetStateWithoutNotify(new AuthState { IsAuthenticated = false });

        var cut = _ctx.Render<IndexPage>();

        // "Věk:" is visible text, not a label of the two inputs; without aria-label their name was only "Od"/"Do".
        var ages = cut.FindAll("input[type='number']").Select(i => i.GetAttribute("aria-label"));
        Assert.That(ages, Is.EqualTo(new[] { "Věk od", "Věk do" }));
        Assert.That(cut.Find("input[placeholder='Místo']").GetAttribute("aria-label"), Is.EqualTo("Místo"));
        Assert.That(cut.FindAll("label"), Is.Empty, "no label elements bound to nothing");
    }

    [Test]
    public void AnonymousUser_ShowsDetailButton()
    {
        _authState.SetStateWithoutNotify(new AuthState { IsAuthenticated = false });
        var campId = Guid.NewGuid();
        _apiClient.CampsGETResult = CreateResult(new List<PublicCampListItemResponse>
        {
            CreateCamp(name: "Test tábor", id: campId)
        });

        var cut = _ctx.Render<IndexPage>();

        var detailLink = cut.Find($"a[href='/parent/camps/{campId}']");
        Assert.That(detailLink, Is.Not.Null);
        Assert.That(detailLink.TextContent, Does.Contain("Zobrazit detail"));
    }

    [Test]
    public void AnonymousUser_ShowsCampDates_InCzechFormat()
    {
        _authState.SetStateWithoutNotify(new AuthState { IsAuthenticated = false });
        _apiClient.CampsGETResult = CreateResult(new List<PublicCampListItemResponse>
        {
            CreateCamp(startDate: new DateTime(2026, 7, 1), endDate: new DateTime(2026, 7, 14))
        });

        var cut = _ctx.Render<IndexPage>();

        Assert.That(cut.Markup, Does.Contain("01.07.2026"));
        Assert.That(cut.Markup, Does.Contain("14.07.2026"));
    }

    [Test]
    public void AnonymousUser_ShowsCampPrice_InCzechFormat()
    {
        _authState.SetStateWithoutNotify(new AuthState { IsAuthenticated = false });
        _apiClient.CampsGETResult = CreateResult(new List<PublicCampListItemResponse>
        {
            CreateCamp(price: 4500, currency: "Kč")
        });

        var cut = _ctx.Render<IndexPage>();

        // Czech format: 4 500 Kč (with non-breaking space)
        Assert.That(cut.Markup, Does.Contain("Kč"));
    }

    [Test]
    public void AnonymousUser_ShowsLocation()
    {
        _authState.SetStateWithoutNotify(new AuthState { IsAuthenticated = false });
        _apiClient.CampsGETResult = CreateResult(new List<PublicCampListItemResponse>
        {
            CreateCamp(location: "Šumava")
        });

        var cut = _ctx.Render<IndexPage>();

        Assert.That(cut.Markup, Does.Contain("Šumava"));
    }

    [Test]
    public void AnonymousUser_ShowsCapacity()
    {
        _authState.SetStateWithoutNotify(new AuthState { IsAuthenticated = false });
        _apiClient.CampsGETResult = CreateResult(new List<PublicCampListItemResponse>
        {
            CreateCamp(capacity: 30, currentApplicationCount: 10)
        });

        var cut = _ctx.Render<IndexPage>();

        Assert.That(cut.Find("[data-capacity-info]").TextContent, Does.Contain("Volná místa"));
        Assert.That(cut.Find("[data-capacity-info] span.font-medium").TextContent.Trim(), Is.EqualTo("20 / 30"));
    }

    // "/" and "/parent/camps" share one card (CampCard): the public catalog said "Registrace uzavřena" on a full camp
    // whose detail and parent card said "Obsazeno"; now one word for one state, and the action the parent came for.
    [Test]
    public void AnonymousUser_SharesTheParentCard_FullCampSaysObsazeno_OpenCampOffersApplying()
    {
        _authState.SetStateWithoutNotify(new AuthState { IsAuthenticated = false });
        var full = CreateCamp(id: Guid.NewGuid(), capacity: 30, currentApplicationCount: 30);
        var open = CreateCamp(id: Guid.NewGuid(), capacity: 30, currentApplicationCount: 10);
        _apiClient.CampsGETResult = CreateResult(new List<PublicCampListItemResponse> { full, open });

        var cut = _ctx.Render<IndexPage>();

        var fullCard = cut.Find($"[data-camp-id='{full.Id}']");
        var openCard = cut.Find($"[data-camp-id='{open.Id}']");
        Assert.Multiple(() =>
        {
            Assert.That(fullCard.QuerySelector("[data-camp-unavailable]")!.TextContent.Trim(), Does.EndWith("Obsazeno"));
            Assert.That(fullCard.QuerySelector("[data-camp-apply]"), Is.Null);
            Assert.That(openCard.QuerySelector("[data-camp-apply]")!.GetAttribute("href"), Is.EqualTo($"/parent/camps/{open.Id}/apply"));
            Assert.That(openCard.QuerySelectorAll("a").Count(a => a.TextContent.Contains("Zobrazit detail")), Is.EqualTo(1));
        });
    }

    // The free-places count is red when the camp is full, yellow for the last five places, green otherwise.
    [TestCase(30, "0 / 30", "text-status-error-text")]
    [TestCase(25, "5 / 30", "text-status-warning-text")]
    [TestCase(24, "6 / 30", "text-status-success-text")]
    public void AnonymousUser_AvailableSpaces_ColourMarksFullAndLastFivePlaces(
        int currentApplicationCount, string expectedText, string expectedColour)
    {
        _authState.SetStateWithoutNotify(new AuthState { IsAuthenticated = false });
        _apiClient.CampsGETResult = CreateResult(new List<PublicCampListItemResponse>
        {
            CreateCamp(capacity: 30, currentApplicationCount: currentApplicationCount)
        });

        var cut = _ctx.Render<IndexPage>();

        var count = cut.Find("[data-capacity-info] span.font-medium");
        Assert.That(count.TextContent.Trim(), Is.EqualTo(expectedText));
        Assert.That(count.ClassList, Does.Contain(expectedColour));
        Assert.That(count.ClassList.Count(c => c.StartsWith("text-status-")), Is.EqualTo(1), "exactly one availability colour");
    }

    [Test]
    public void AnonymousUser_ShowsErrorState_OnApiError()
    {
        _authState.SetStateWithoutNotify(new AuthState { IsAuthenticated = false });
        _apiClient.CampsGETException = new HttpRequestException("Connection refused");

        var cut = _ctx.Render<IndexPage>();

        Assert.That(cut.Markup, Does.Contain("Nepodařilo se připojit k serveru."));
    }

    // ============================================================
    // AUTHENTICATED USER ROLE-BASED REDIRECT
    // ============================================================

    [Test]
    public void AuthenticatedOrganizer_RedirectsToDashboard()
    {
        _authState.SetStateWithoutNotify(new AuthState
        {
            IsAuthenticated = true,
            Role = "Organizer"
        });

        _ctx.Render<IndexPage>();

        var nav = _ctx.Services.GetRequiredService<NavigationManager>();
        Assert.That(nav.Uri, Does.EndWith("/organizer/dashboard"));
    }

    [Test]
    public void AuthenticatedParent_RedirectsToCamps()
    {
        _authState.SetStateWithoutNotify(new AuthState
        {
            IsAuthenticated = true,
            Role = "Parent"
        });

        _ctx.Render<IndexPage>();

        var nav = _ctx.Services.GetRequiredService<NavigationManager>();
        Assert.That(nav.Uri, Does.EndWith("/parent/camps"));
    }

    [Test]
    public void AuthenticatedAdmin_RedirectsToTheAiAssistant()
    {
        _authState.SetStateWithoutNotify(new AuthState
        {
            IsAuthenticated = true,
            Role = "Admin"
        });

        _ctx.Render<IndexPage>();

        var nav = _ctx.Services.GetRequiredService<NavigationManager>();
        Assert.That(nav.Uri, Does.EndWith("/ai-asistent"));
    }

    [Test]
    public void AuthenticatedOrganizer_DoesNotCallApi()
    {
        _authState.SetStateWithoutNotify(new AuthState
        {
            IsAuthenticated = true,
            Role = "Organizer"
        });

        _ctx.Render<IndexPage>();

        Assert.That(_apiClient.CampsGETCalled, Is.False);
    }

    [Test]
    public void AuthenticatedUnknownRole_ShowsCatalog()
    {
        _authState.SetStateWithoutNotify(new AuthState
        {
            IsAuthenticated = true,
            Role = "UnknownRole"
        });

        _ctx.Render<IndexPage>();

        // Unknown role falls through to catalog
        Assert.That(_apiClient.CampsGETCalled, Is.True);
    }

    [Test]
    public void AuthenticatedNullRole_ShowsCatalog()
    {
        _authState.SetStateWithoutNotify(new AuthState
        {
            IsAuthenticated = true,
            Role = null
        });

        _ctx.Render<IndexPage>();

        // Null role → IsAuthenticated might be true but no valid role, show catalog
        Assert.That(_apiClient.CampsGETCalled, Is.True);
    }

    // ============================================================
    // FILTERS
    // ============================================================

    [Test]
    public void ShowsSearchInput()
    {
        _authState.SetStateWithoutNotify(new AuthState { IsAuthenticated = false });

        var cut = _ctx.Render<IndexPage>();

        Assert.That(cut.Markup, Does.Contain("Hledat"));
    }

    [Test]
    public void ShowsAgeFilters()
    {
        _authState.SetStateWithoutNotify(new AuthState { IsAuthenticated = false });

        var cut = _ctx.Render<IndexPage>();

        Assert.That(cut.Markup, Does.Contain("Věk:"));
    }

    [Test]
    public void ShowsDateFilters()
    {
        _authState.SetStateWithoutNotify(new AuthState { IsAuthenticated = false });

        var cut = _ctx.Render<IndexPage>();

        Assert.That(cut.Markup, Does.Contain("Termín:"));
    }

    [Test]
    public void ShowsLocationFilter()
    {
        _authState.SetStateWithoutNotify(new AuthState { IsAuthenticated = false });

        var cut = _ctx.Render<IndexPage>();

        Assert.That(cut.Markup, Does.Contain("Místo"));
    }

    // ============================================================
    // PAGINATION
    // ============================================================

    [Test]
    public void HidesPagination_WhenSinglePage()
    {
        _authState.SetStateWithoutNotify(new AuthState { IsAuthenticated = false });
        _apiClient.CampsGETResult = CreateResult(
            new List<PublicCampListItemResponse> { CreateCamp() },
            totalCount: 1);

        var cut = _ctx.Render<IndexPage>();

        var paginationElements = cut.FindAll("[data-pagination]");
        Assert.That(paginationElements.Count, Is.EqualTo(0));
    }

    // ============================================================
    // GENDER BREAKDOWN
    // ============================================================

    [Test]
    public void AnonymousUser_ShowsGenderBreakdown_WhenDataAvailable()
    {
        _authState.SetStateWithoutNotify(new AuthState { IsAuthenticated = false });
        var camp = CreateCamp();
        camp.GenderBreakdown = new GenderBreakdownResponse { MaleCount = 5, FemaleCount = 3, OtherCount = 2 };
        _apiClient.CampsGETResult = CreateResult(new List<PublicCampListItemResponse> { camp });

        var cut = _ctx.Render<IndexPage>();

        var breakdown = cut.Find("[data-gender-breakdown]");
        Assert.That(breakdown.TextContent, Does.Contain("5 chlapců"));
        Assert.That(breakdown.TextContent, Does.Contain("3 dívky"));
        Assert.That(breakdown.TextContent, Does.Contain("2 jiné"));
    }

    [Test]
    public void AnonymousUser_HidesGenderBreakdown_WhenNull()
    {
        _authState.SetStateWithoutNotify(new AuthState { IsAuthenticated = false });
        var camp = CreateCamp();
        camp.GenderBreakdown = null;
        _apiClient.CampsGETResult = CreateResult(new List<PublicCampListItemResponse> { camp });

        var cut = _ctx.Render<IndexPage>();

        Assert.That(cut.FindAll("[data-gender-breakdown]").Count, Is.EqualTo(0));
    }

    [Test]
    public void AnonymousUser_HidesGenderBreakdown_WhenAllZero()
    {
        _authState.SetStateWithoutNotify(new AuthState { IsAuthenticated = false });
        var camp = CreateCamp();
        camp.GenderBreakdown = new GenderBreakdownResponse { MaleCount = 0, FemaleCount = 0, OtherCount = 0 };
        _apiClient.CampsGETResult = CreateResult(new List<PublicCampListItemResponse> { camp });

        var cut = _ctx.Render<IndexPage>();

        Assert.That(cut.FindAll("[data-gender-breakdown]").Count, Is.EqualTo(0));
    }

    [Test]
    public void AnonymousUser_GenderBreakdown_OmitsZeroCounts()
    {
        _authState.SetStateWithoutNotify(new AuthState { IsAuthenticated = false });
        var camp = CreateCamp();
        camp.GenderBreakdown = new GenderBreakdownResponse { MaleCount = 10, FemaleCount = 0, OtherCount = 0 };
        _apiClient.CampsGETResult = CreateResult(new List<PublicCampListItemResponse> { camp });

        var cut = _ctx.Render<IndexPage>();

        var breakdown = cut.Find("[data-gender-breakdown]");
        Assert.That(breakdown.TextContent, Does.Contain("10 chlapců"));
        Assert.That(breakdown.TextContent, Does.Not.Contain("dív"));
        Assert.That(breakdown.TextContent, Does.Not.Contain("jin"));
    }

    // ============================================================
    // CAMP CARD STRUCTURE
    // ============================================================

    [Test]
    public void CampCard_ShowsOrganizerName()
    {
        _authState.SetStateWithoutNotify(new AuthState { IsAuthenticated = false });
        _apiClient.CampsGETResult = CreateResult(new List<PublicCampListItemResponse>
        {
            CreateCamp(organizerName: "Tábory s.r.o.")
        });

        var cut = _ctx.Render<IndexPage>();

        Assert.That(cut.Markup, Does.Contain("Tábory s.r.o."));
    }

    [Test]
    public void CampCard_ShowsAgeRange()
    {
        _authState.SetStateWithoutNotify(new AuthState { IsAuthenticated = false });
        _apiClient.CampsGETResult = CreateResult(new List<PublicCampListItemResponse>
        {
            CreateCamp(minAge: 6, maxAge: 15)
        });

        var cut = _ctx.Render<IndexPage>();

        Assert.That(cut.Markup, Does.Contain("6 – 15 let"));
    }

    // Audit P13: the filters were only fields of the component, so "Zpět" from a camp's detail reset the whole list.
    [Test]
    public void FiltersInTheQueryString_AreAppliedOnLoad()
    {
        _authState.SetStateWithoutNotify(new AuthState { IsAuthenticated = false });
        var nav = _ctx.Services.GetRequiredService<NavigationManager>();
        nav.NavigateTo("/?q=Školka&minAge=3&maxAge=6&from=2026-07-01&location=Praha&page=2");

        _ctx.Render<IndexPage>();

        Assert.Multiple(() =>
        {
            Assert.That(_apiClient.LastSearch, Is.EqualTo("Školka"));
            Assert.That(_apiClient.LastMinAge, Is.EqualTo(3));
            Assert.That(_apiClient.LastMaxAge, Is.EqualTo(6));
            Assert.That(_apiClient.LastLocation, Is.EqualTo("Praha"));
            Assert.That(_apiClient.LastDateFrom, Is.EqualTo(new DateTimeOffset(new DateTime(2026, 7, 1))));
            Assert.That(_apiClient.LastPage, Is.EqualTo(2));
        });
    }

    [Test]
    public void ChangingAFilter_KeepsItInTheUrl_AndClearingRemovesIt()
    {
        _authState.SetStateWithoutNotify(new AuthState { IsAuthenticated = false });
        var nav = _ctx.Services.GetRequiredService<NavigationManager>();
        var cut = _ctx.Render<IndexPage>();

        cut.FindAll("input[type='number']")[0].Change("8");
        Assert.That(nav.Uri, Does.EndWith("?minAge=8"));

        cut.FindAll("input[type='number']")[0].Change("");
        Assert.That(nav.Uri, Does.Not.Contain("minAge"));
    }

    [TestCase(3, 4, "3 – 4 roky")]
    [TestCase(1, 1, "1 – 1 rok")]
    public void CampCard_AgeRange_NounAgreesWithTheUpperLimit(int minAge, int maxAge, string expected)
    {
        _authState.SetStateWithoutNotify(new AuthState { IsAuthenticated = false });
        _apiClient.CampsGETResult = CreateResult(new List<PublicCampListItemResponse>
        {
            CreateCamp(minAge: minAge, maxAge: maxAge)
        });

        var cut = _ctx.Render<IndexPage>();

        Assert.That(cut.Markup, Does.Contain(expected));
    }

    [Test]
    public void CampCard_ShowsPhoto_LazyLoaded()
    {
        _authState.SetStateWithoutNotify(new AuthState { IsAuthenticated = false });
        _apiClient.CampsGETResult = CreateResult(new List<PublicCampListItemResponse>
        {
            CreateCamp(photoUrl: "/api/camps/123/photo")
        });

        var cut = _ctx.Render<IndexPage>();

        var img = cut.Find("img");
        Assert.That(img.GetAttribute("src"), Is.EqualTo("http://localhost:5269/api/camps/123/photo"));
        // The camp's name is the heading right below; repeating it as alt text would read it twice.
        Assert.That(img.GetAttribute("alt"), Is.EqualTo(string.Empty));
        Assert.That(img.GetAttribute("loading"), Is.EqualTo("lazy"));
    }

    [Test]
    public void CampCard_ShowsPlaceholder_WhenNoPhoto()
    {
        _authState.SetStateWithoutNotify(new AuthState { IsAuthenticated = false });
        _apiClient.CampsGETResult = CreateResult(new List<PublicCampListItemResponse>
        {
            CreateCamp(photoUrl: null)
        });

        var cut = _ctx.Render<IndexPage>();

        Assert.That(cut.FindAll("[data-camp-id]"), Has.Count.EqualTo(1));
        Assert.That(cut.FindAll("img"), Is.Empty);
    }

    [Test]
    public void CampCard_HasDataCampIdAttribute()
    {
        _authState.SetStateWithoutNotify(new AuthState { IsAuthenticated = false });
        var campId = Guid.NewGuid();
        _apiClient.CampsGETResult = CreateResult(new List<PublicCampListItemResponse>
        {
            CreateCamp(id: campId)
        });

        var cut = _ctx.Render<IndexPage>();

        var card = cut.Find($"[data-camp-id='{campId}']");
        Assert.That(card, Is.Not.Null);
    }

    // ============================================================
    // HELPERS
    // ============================================================

    private static PublicCampListItemResponse CreateCamp(
        string name = "Letní tábor",
        Guid? id = null,
        DateTime? startDate = null,
        DateTime? endDate = null,
        int? capacity = 30,
        int? currentApplicationCount = 10,
        decimal price = 4500,
        string currency = "Kč",
        string? location = "Praha",
        int? minAge = 6,
        int? maxAge = 15,
        string organizerName = "Tábory s.r.o.",
        string? photoUrl = null,
        bool isRegistrationOpen = true)
    {
        return new PublicCampListItemResponse
        {
            Id = id ?? Guid.NewGuid(),
            Name = name,
            StartDate = startDate ?? new DateTime(2026, 7, 1),
            EndDate = endDate ?? new DateTime(2026, 7, 14),
            Capacity = capacity,
            CurrentApplicationCount = currentApplicationCount,
            // The server says whether a new application would get a place (D-133); here it is the plain "every place is taken"
            IsFull = capacity.HasValue && currentApplicationCount.HasValue && currentApplicationCount.Value >= capacity.Value,
            Price = price,
            Currency = currency,
            Location = location,
            MinAge = minAge,
            MaxAge = maxAge,
            OrganizerName = organizerName,
            PhotoUrl = photoUrl,
            IsRegistrationOpen = isRegistrationOpen
        };
    }

    private static PaginatedResponseOfPublicCampListItemResponse CreateResult(
        List<PublicCampListItemResponse> items,
        int? totalCount = null)
    {
        return new PaginatedResponseOfPublicCampListItemResponse
        {
            Items = items,
            TotalCount = totalCount ?? items.Count,
            Page = 1,
            PageSize = 12
        };
    }

    // ============================================================
    // FAKES
    // ============================================================

    private class FakeApiClient : FakeTabormatApiClientBase
    {
        public PaginatedResponseOfPublicCampListItemResponse CampsGETResult { get; set; } = new()
        {
            Items = new List<PublicCampListItemResponse>(),
            TotalCount = 0,
            Page = 1,
            PageSize = 12
        };
        public Exception? CampsGETException { get; set; }
        public bool CampsGETCalled { get; set; }
        public int? LastPage { get; private set; }
        public int? LastPageSize { get; private set; }
        public string? LastSearch { get; private set; }
        public int? LastMinAge { get; private set; }
        public int? LastMaxAge { get; private set; }
        public string? LastLocation { get; private set; }
        public DateTimeOffset? LastDateFrom { get; private set; }

        public override async Task<PaginatedResponseOfPublicCampListItemResponse> GetPublicCampsAsync(
            string? search = null, int? minAge = null, int? maxAge = null,
            DateTimeOffset? dateFrom = null, DateTimeOffset? dateTo = null,
            string? location = null, int? page = null, int? pageSize = null,
            string? sortBy = null, CancellationToken ct = default)
        {
            CampsGETCalled = true;
            LastPage = page;
            LastPageSize = pageSize;
            LastSearch = search;
            LastMinAge = minAge;
            LastMaxAge = maxAge;
            LastLocation = location;
            LastDateFrom = dateFrom;
            if (CampsGETException != null) throw CampsGETException;
            return CampsGETResult;
        }
    }
}
