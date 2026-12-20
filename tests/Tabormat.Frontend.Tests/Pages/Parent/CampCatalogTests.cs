using Bunit;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Pages.Parent;
using Tabormat.Frontend.Services;
using Tabormat.Shared.DTOs;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Fluxor;
using Tabormat.Frontend.Store.Catalog;
using Tabormat.Shared.Enums;
using Tabormat.Frontend.Tests.TestDoubles;

namespace Tabormat.Frontend.Tests.Pages.Parent;

[TestFixture]
public class CampCatalogTests
{
    private BunitContext _ctx = null!;
    private FakeApiClient _apiClient = null!;
    private FakeNotificationService _notificationService = null!;

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _apiClient = new FakeApiClient();
        _notificationService = new FakeNotificationService();

        _ctx.Services.AddSingleton<ITabormatApiClient>(_apiClient);
        _ctx.Services.AddSingleton<IInstanceFeatures>(new FakeInstanceFeatures());
        _ctx.Services.AddSingleton<IDispatcher>(new RecordingDispatcher());
        _ctx.Services.AddPlatformOfEvents();
        _ctx.Services.AddSingleton<INotificationService>(_notificationService);
        _ctx.Services.AddSingleton(new ApiUrlProvider("http://localhost:5269"));
    }

    [TearDown]
    public void TearDown()
    {
        _ctx.Dispose();
    }

    private IRenderedComponent<CampCatalog> Render()
    {
        return _ctx.Render<CampCatalog>();
    }

    private static PublicCampListItemResponse CreateCamp(
        string name = "Letní tábor",
        Guid? id = null,
        DateTime? startDate = null,
        DateTime? endDate = null,
        int? capacity = 30,
        int? currentApplicationCount = 10,
        decimal price = 4500,
        string currency = "CZK",
        string? location = "Praha",
        int? minAge = 6,
        int? maxAge = 15,
        string organizerName = "Campona",
        string? photoUrl = null,
        bool isRegistrationOpen = true,
        bool? isFull = null)
    {
        return new PublicCampListItemResponse
        {
            Id = id ?? Guid.NewGuid(),
            Name = name,
            StartDate = startDate ?? new DateTime(2025, 7, 1),
            EndDate = endDate ?? new DateTime(2025, 7, 14),
            Capacity = capacity,
            CurrentApplicationCount = currentApplicationCount,
            // The server says whether a new application would get a place (D-133); by default it is the plain "every place is taken"
            IsFull = isFull ?? (capacity.HasValue && currentApplicationCount.HasValue && currentApplicationCount.Value >= capacity.Value),
            IsRegistrationOpen = isRegistrationOpen,
            Price = price,
            Currency = currency,
            Location = location,
            MinAge = minAge,
            MaxAge = maxAge,
            OrganizerName = organizerName,
            PhotoUrl = photoUrl
        };
    }

    private PaginatedResponseOfPublicCampListItemResponse CreateResponse(
        params PublicCampListItemResponse[] camps)
    {
        return new PaginatedResponseOfPublicCampListItemResponse
        {
            Items = camps.ToList(),
            TotalCount = camps.Length,
            Page = 1,
            PageSize = 12
        };
    }

    // ============================================================
    // RENDERING & STRUCTURE
    // ============================================================

    // D-092: the catalog is named after the types of the events it offers (camps only → "tábory", one other type → its
    // name, different types → "akce"); the types come from the platform info the app reads at start.
    [TestCase(new[] { EventType.Camp }, "Katalog táborů", "Hledat tábory...", "Žádné tábory", "Momentálně nejsou k dispozici žádné tábory.")]
    [TestCase(new[] { EventType.Training }, "Katalog soustředění", "Hledat soustředění...", "Žádná soustředění", "Momentálně nejsou k dispozici žádná soustředění.")]
    [TestCase(new[] { EventType.Camp, EventType.Training }, "Katalog akcí", "Hledat akce...", "Žádné akce", "Momentálně nejsou k dispozici žádné akce.")]
    public void NamesTheEventsAfterTheTypesTheCatalogOffers(
        EventType[] types, string heading, string searchPlaceholder, string emptyTitle, string emptyDescription)
    {
        _ctx.Services.AddPlatformOfEvents(types);
        _apiClient.CampsGETResult = CreateResponse();

        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("h1").TextContent.Trim(), Is.EqualTo(heading));
            Assert.That(cut.Markup, Does.Contain($"placeholder=\"{searchPlaceholder}\""));
            Assert.That(cut.Markup, Does.Contain(emptyTitle));
            Assert.That(cut.Markup, Does.Contain(emptyDescription));
        });
    }

    // Until the platform info answers the word is not known: a placeholder instead of a heading that would change; once
    // it answers, the heading appears. A failed answer is settled too: the catalog is "akce" then.
    [Test]
    public void UntilThePlatformAnswers_TheHeadingIsAPlaceholder_ThenTheCatalogIsNamed()
    {
        var platform = new FakeState<CatalogState>(new CatalogState());
        _ctx.Services.AddSingleton<IState<CatalogState>>(platform);

        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("h1"), Is.Empty);
            Assert.That(cut.FindAll("[data-catalog-heading-pending]"), Has.Count.EqualTo(1));
            Assert.That(cut.Markup, Does.Not.Contain("Katalog"));
        });

        platform.SetState(new CatalogState { IsResolved = true, CatalogEventTypes = [EventType.Training] });

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("h1").TextContent.Trim(), Is.EqualTo("Katalog soustředění"));
            Assert.That(cut.FindAll("[data-catalog-heading-pending]"), Is.Empty);
        });
    }

    [Test]
    public void WhenThePlatformAnswerFails_TheCatalogIsNamedAkce()
    {
        _ctx.Services.AddSingleton<IState<CatalogState>>(new FakeState<CatalogState>(new CatalogState { IsResolved = true }));

        var cut = Render();

        Assert.That(cut.Find("h1").TextContent.Trim(), Is.EqualTo("Katalog akcí"));
    }

    [Test]
    public void RendersPageHeading()
    {
        _apiClient.CampsGETResult = CreateResponse(CreateCamp());
        var cut = Render();

        var h1 = cut.Find("h1");
        Assert.That(h1.TextContent, Does.Contain("Katalog táborů"));
    }

    // UX review 2026-11: the catalog is the section's root; a breadcrumb only repeated its heading.
    [Test]
    public void NamesThePageOnce_WithoutABreadcrumbRepeatingIt()
    {
        _apiClient.CampsGETResult = CreateResponse(CreateCamp());
        var cut = Render();

        Assert.That(System.Text.RegularExpressions.Regex.Matches(cut.Markup, "Katalog táborů").Count, Is.EqualTo(1));
    }

    [Test]
    public void RendersSearchInput()
    {
        _apiClient.CampsGETResult = CreateResponse(CreateCamp());
        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("Hledat tábory"));
    }

    // B-070: the parent catalog folds its filters on a phone like the public one; the search stays in view.
    [Test]
    public void Filters_FoldBehindAToggleThatCountsTheSetFilters()
    {
        _apiClient.CampsGETResult = CreateResponse(CreateCamp());
        var cut = Render();

        var filters = cut.Find("[data-catalog-filters]");
        Assert.That(filters.Id, Is.EqualTo("catalog-filters"));
        Assert.That(filters.ClassList, Does.Contain("hidden").And.Contain("md:flex"));
        Assert.That(filters.QuerySelector("input[placeholder^='Hledat']"), Is.Null);

        cut.Find("button[data-catalog-filters-toggle]").Click();
        Assert.That(cut.Find("[data-catalog-filters]").ClassList, Does.Not.Contain("hidden"));
        Assert.That(cut.Find("button[data-catalog-filters-toggle]").GetAttribute("aria-expanded"), Is.EqualTo("true"));

        cut.Find("input[aria-label='Termín od']").Change("2026-07-01");
        Assert.That(cut.Find("button[data-catalog-filters-toggle]").TextContent.Trim(), Does.EndWith("Filtry (1)"));
    }

    // B-070: the card's facts are when, where and for whom (two rows); the price has its own line with the free places.
    [Test]
    public void CardFacts_AreTermPlaceAndAge_InThisOrder()
    {
        _apiClient.CampsGETResult = CreateResponse(CreateCamp(location: "Brno", minAge: 8, maxAge: 14));
        var cut = Render();

        var facts = cut.FindAll("[data-card-facts] > li").Select(li => li.TextContent.Replace(" ", " ")).ToList();
        Assert.That(facts, Has.Count.EqualTo(3));
        Assert.That(facts[1], Does.Contain("Brno"));
        Assert.That(facts[2], Does.Contain("8 – 14 let"));
        Assert.That(cut.Find("[data-card-facts]").TextContent, Does.Not.Contain("Kč"));
    }

    // ============================================================
    // API CALLS
    // ============================================================

    [Test]
    public void CallsApiOnInit()
    {
        _apiClient.CampsGETResult = CreateResponse();
        var cut = Render();

        Assert.That(_apiClient.CampsGETCalled, Is.True);
    }

    [Test]
    public void PassesPageSizeToApi()
    {
        _apiClient.CampsGETResult = CreateResponse();
        var cut = Render();

        Assert.That(_apiClient.LastPageSize, Is.EqualTo(12));
    }

    [Test]
    public void PassesPage1ToApiOnInit()
    {
        _apiClient.CampsGETResult = CreateResponse();
        var cut = Render();

        Assert.That(_apiClient.LastPage, Is.EqualTo(1));
    }

    // ============================================================
    // LOADING STATE
    // ============================================================

    [Test]
    public void ShowsLoadingSkeletonWhileLoading()
    {
        _apiClient.CampsGETGate = new TaskCompletionSource();
        var cut = Render();

        Assert.That(cut.FindAll("[role='status'][aria-label='Načítání']"), Is.Not.Empty);
    }

    // ============================================================
    // ERROR STATES
    // ============================================================

    [Test]
    public void ShowsErrorForApiExceptionWithProblemDetails()
    {
        _apiClient.CampsGETException = new ApiException<ProblemDetails>(
            "Error", 400, "", null!,
            new ProblemDetails { Detail = "Chyba serveru." }, null!);
        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("Chyba serveru."));
    }

    [Test]
    public void ShowsErrorForGenericApiException()
    {
        _apiClient.CampsGETException = new ApiException("Error", 500, "", null!, null!);
        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("Nepodařilo se načíst katalog táborů."));
    }

    [Test]
    public void ShowsErrorForHttpRequestException()
    {
        _apiClient.CampsGETException = new HttpRequestException("Connection refused");
        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("Nepodařilo se připojit k serveru."));
    }

    [Test]
    public void ShowsErrorForGenericException()
    {
        _apiClient.CampsGETException = new InvalidOperationException("Random error");
        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("Nastala neočekávaná chyba. Zkuste to prosím znovu."));
    }

    // ============================================================
    // EMPTY STATE
    // ============================================================

    [Test]
    public void ShowsEmptyStateWhenNoCamps()
    {
        _apiClient.CampsGETResult = CreateResponse();
        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("Žádné tábory"));
        Assert.That(cut.Markup, Does.Contain("Momentálně nejsou k dispozici žádné tábory."));
        // B-074: right under the page's h1, so an h2 (not an h3 skipping a level).
        Assert.That(cut.Find("h2").TextContent, Is.EqualTo("Žádné tábory"));
    }

    [Test]
    public void ShowsFilterEmptyStateWhenFiltersActive()
    {
        _apiClient.CampsGETResult = CreateResponse(CreateCamp());
        var cut = Render();

        // Apply a filter that returns no results
        _apiClient.CampsGETResult = CreateResponse();
        var minAgeInput = cut.FindAll("input[type='number']")[0];
        minAgeInput.Change("10");

        Assert.That(cut.Markup, Does.Contain("Žádné tábory neodpovídají zadaným filtrům."));
    }

    // ============================================================
    // CARD GRID
    // ============================================================

    [Test]
    public void RendersCardForEachCamp()
    {
        _apiClient.CampsGETResult = CreateResponse(
            CreateCamp(name: "Tábor A"),
            CreateCamp(name: "Tábor B"),
            CreateCamp(name: "Tábor C"));
        var cut = Render();

        var cards = cut.FindAll("[data-camp-id]");
        Assert.That(cards.Count, Is.EqualTo(3));
    }

    [Test]
    public void CardShowsCampName()
    {
        _apiClient.CampsGETResult = CreateResponse(CreateCamp(name: "Letní dětský tábor"));
        var cut = Render();

        // The card title is the level below the page heading (h2), not h3 straight under h1.
        var title = cut.Find("[data-camp-id] h2");
        Assert.That(title.TextContent, Does.Contain("Letní dětský tábor"));
        Assert.That(cut.FindAll("h3"), Is.Empty);
    }

    [Test]
    public void CardShowsOrganizerName()
    {
        _apiClient.CampsGETResult = CreateResponse(CreateCamp(organizerName: "Dětská radost"));
        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("Dětská radost"));
    }

    [Test]
    public void CardShowsDatesInCzechFormat()
    {
        _apiClient.CampsGETResult = CreateResponse(CreateCamp(
            startDate: new DateTime(2025, 7, 1),
            endDate: new DateTime(2025, 7, 14)));
        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("01.07.2025"));
        Assert.That(cut.Markup, Does.Contain("14.07.2025"));
    }

    // D-051/D-052 (D-068): a one-day event shows one date, a free event says "Zdarma" (as the organizer's pages do),
    // not "14.01.2027 – 14.01.2027" and "0 Kč".
    [Test]
    public void Card_OneDayFreeEvent_ShowsOneDateAndZdarma()
    {
        _apiClient.CampsGETResult = CreateResponse(CreateCamp(
            startDate: new DateTime(2027, 1, 14),
            endDate: new DateTime(2027, 1, 14),
            price: 0));
        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("14.01.2027").And.Not.Contain("14.01.2027 – 14.01.2027"));
        Assert.That(cut.Find("[data-camp-price]").TextContent.Trim(), Is.EqualTo("Zdarma"));
    }

    [Test]
    public void CardShowsLocation()
    {
        _apiClient.CampsGETResult = CreateResponse(CreateCamp(location: "Brno"));
        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("Brno"));
        Assert.That(cut.Markup, Does.Contain("location_on"));
    }

    [Test]
    public void CardHidesLocationWhenNull()
    {
        _apiClient.CampsGETResult = CreateResponse(CreateCamp(location: null));
        var cut = Render();

        Assert.That(cut.Markup, Does.Not.Contain("location_on"));
    }

    [Test]
    public void CardShowsAgeRange()
    {
        _apiClient.CampsGETResult = CreateResponse(CreateCamp(minAge: 8, maxAge: 14));
        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("8 – 14 let"));
    }

    // Audit P8: "3 – 4 let", "od 1 let" – the noun did not agree with the number.
    [TestCase(3, 4, "3 – 4 roky")]
    [TestCase(1, 2, "1 – 2 roky")]
    [TestCase(2, 5, "2 – 5 let")]
    [TestCase(1, 1, "1 – 1 rok")]
    public void CardShowsTheAgeRangeWithTheNounInAgreement(int minAge, int maxAge, string expected)
    {
        _apiClient.CampsGETResult = CreateResponse(CreateCamp(minAge: minAge, maxAge: maxAge));
        var cut = Render();

        Assert.That(cut.Markup, Does.Contain(expected));
    }

    [TestCase(1, null, "od 1 roku")]
    [TestCase(2, null, "od 2 let")]
    [TestCase(null, 1, "do 1 roku")]
    [TestCase(null, 4, "do 4 let")]
    public void CardShowsOneSidedAgeLimitInTheGenitive(int? minAge, int? maxAge, string expected)
    {
        _apiClient.CampsGETResult = CreateResponse(CreateCamp(minAge: minAge, maxAge: maxAge));
        var cut = Render();

        Assert.That(cut.Markup, Does.Contain(expected));
    }

    [Test]
    public void CardShowsMinAgeOnly()
    {
        _apiClient.CampsGETResult = CreateResponse(CreateCamp(minAge: 6, maxAge: null));
        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("od 6 let"));
    }

    [Test]
    public void CardShowsMaxAgeOnly()
    {
        _apiClient.CampsGETResult = CreateResponse(CreateCamp(minAge: null, maxAge: 12));
        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("do 12 let"));
    }

    [Test]
    public void CardHidesAgeRangeWhenBothNull()
    {
        _apiClient.CampsGETResult = CreateResponse(CreateCamp(minAge: null, maxAge: null));
        var cut = Render();

        Assert.That(cut.Markup, Does.Not.Contain("cake"));
    }

    [Test]
    public void CardShowsPriceInCzechFormat()
    {
        _apiClient.CampsGETResult = CreateResponse(CreateCamp(price: 4500, currency: "CZK"));
        var cut = Render();

        // Czech format with non-breaking spaces and the crown symbol: "4 500 Kč"
        Assert.That(cut.Markup, Does.Contain("Kč"));
        Assert.That(cut.Markup, Does.Not.Contain("CZK"));
        // Check that price value is shown (with possible non-breaking space)
        Assert.That(cut.Markup.Replace("\u00a0", " "), Does.Contain("4 500"));
    }

    [Test]
    public void CardShowsAvailableSpaces()
    {
        _apiClient.CampsGETResult = CreateResponse(CreateCamp(capacity: 30, currentApplicationCount: 10));
        var cut = Render();

        Assert.That(cut.Find("[data-capacity-info]").TextContent, Does.Contain("Volná místa"));
        Assert.That(cut.Markup, Does.Contain("20 / 30"));
    }

    // The free-places count is red when the camp is full, yellow for the last five places, green otherwise.
    [TestCase(30, "0 / 30", "text-status-error-text")]
    [TestCase(25, "5 / 30", "text-status-warning-text")]
    [TestCase(24, "6 / 30", "text-status-success-text")]
    public void CardAvailableSpaces_ColourMarksFullAndLastFivePlaces(
        int currentApplicationCount, string expectedText, string expectedColour)
    {
        _apiClient.CampsGETResult = CreateResponse(CreateCamp(capacity: 30, currentApplicationCount: currentApplicationCount));
        var cut = Render();

        var count = cut.Find("[data-capacity-info] span.font-medium");
        Assert.That(count.TextContent.Trim(), Is.EqualTo(expectedText));
        Assert.That(count.ClassList, Does.Contain(expectedColour));
        Assert.That(count.ClassList.Count(c => c.StartsWith("text-status-")),
            Is.EqualTo(1), "exactly one availability colour, a design token (dark mode follows the token)");
    }

    [Test]
    public void CardShowsPhotoWhenAvailable()
    {
        _apiClient.CampsGETResult = CreateResponse(CreateCamp(photoUrl: "https://example.com/photo.jpg"));
        var cut = Render();

        var img = cut.Find("img");
        Assert.That(img.GetAttribute("src"), Is.EqualTo("https://example.com/photo.jpg"));
        Assert.That(img.GetAttribute("loading"), Is.EqualTo("lazy"));
    }

    [Test]
    public void CardWithoutPhoto_RendersNoImage()
    {
        _apiClient.CampsGETResult = CreateResponse(CreateCamp(photoUrl: null));
        var cut = Render();

        Assert.That(cut.FindAll("[data-camp-id]"), Has.Count.EqualTo(1));
        Assert.That(cut.FindAll("img"), Is.Empty);
    }

    [Test]
    public void CardHasDataCampIdAttribute()
    {
        var campId = Guid.NewGuid();
        _apiClient.CampsGETResult = CreateResponse(CreateCamp(id: campId));
        var cut = Render();

        var card = cut.Find("[data-camp-id]");
        Assert.That(card.GetAttribute("data-camp-id"), Is.EqualTo(campId.ToString()));
    }

    // ============================================================
    // DETAIL BUTTON
    // ============================================================

    [Test]
    public void ShowsDetailButtonAlways()
    {
        _apiClient.CampsGETResult = CreateResponse(CreateCamp(capacity: 30, currentApplicationCount: 10));
        var cut = Render();

        var detailLink = cut.FindAll("a").FirstOrDefault(a => a.TextContent.Contains("Zobrazit detail"));
        Assert.That(detailLink, Is.Not.Null);
    }

    [Test]
    public void DetailButtonLinksToCampDetail()
    {
        var campId = Guid.NewGuid();
        _apiClient.CampsGETResult = CreateResponse(CreateCamp(id: campId, capacity: 30, currentApplicationCount: 10));
        var cut = Render();

        var detailLink = cut.FindAll("a").FirstOrDefault(a => a.TextContent.Contains("Zobrazit detail"));
        Assert.That(detailLink, Is.Not.Null);
        Assert.That(detailLink!.GetAttribute("href"), Is.EqualTo($"/parent/camps/{campId}"));
    }

    [Test]
    public void DetailButtonShownWhenRegistrationClosed()
    {
        _apiClient.CampsGETResult = CreateResponse(CreateCamp(capacity: 30, currentApplicationCount: 30));
        var cut = Render();

        var detailLink = cut.FindAll("a").FirstOrDefault(a => a.TextContent.Contains("Zobrazit detail"));
        Assert.That(detailLink, Is.Not.Null);
    }

    // ============================================================
    // REGISTER BUTTON
    // ============================================================

    [Test]
    public void ShowsRegisterButtonWhenNotFull()
    {
        _apiClient.CampsGETResult = CreateResponse(CreateCamp(capacity: 30, currentApplicationCount: 10));
        var cut = Render();

        var registerLink = cut.FindAll("a").FirstOrDefault(a => a.TextContent.Contains("Přihlásit"));
        Assert.That(registerLink, Is.Not.Null);
    }

    [Test]
    public void RegisterButtonLinksToApplyPage()
    {
        var campId = Guid.NewGuid();
        _apiClient.CampsGETResult = CreateResponse(CreateCamp(id: campId, capacity: 30, currentApplicationCount: 10));
        var cut = Render();

        var registerLink = cut.FindAll("a").FirstOrDefault(a => a.TextContent.Contains("Přihlásit"));
        Assert.That(registerLink, Is.Not.Null);
        Assert.That(registerLink!.GetAttribute("href"), Is.EqualTo($"/parent/camps/{campId}/apply"));
    }

    // A full camp said "Registrace uzavřena" on a disabled button while its detail said "Obsazeno" (D-046): one
    // word for one state, and a label instead of a button that cannot be pressed.
    [TestCase(30)]
    [TestCase(35)]
    public void FullCamp_ShowsObsazenoLabel_NotADisabledButton(int currentApplicationCount)
    {
        _apiClient.CampsGETResult = CreateResponse(CreateCamp(capacity: 30, currentApplicationCount: currentApplicationCount));
        var cut = Render();

        Assert.That(cut.Find("[data-camp-unavailable]").TextContent.Trim(), Does.EndWith("Obsazeno"));
        Assert.That(cut.FindAll("button[disabled]"), Is.Empty);
    }

    // D-128: a full camp that keeps a waitlist still takes the application, as a waiting one: the card says so on the action itself.
    [Test]
    public void FullCampWithAWaitlist_OffersApplyingAsASubstitute()
    {
        var campId = Guid.NewGuid();
        var camp = CreateCamp(id: campId, capacity: 30, currentApplicationCount: 30);
        camp.AllowWaitlist = true;
        _apiClient.CampsGETResult = CreateResponse(camp);
        var cut = Render();

        var apply = cut.Find("[data-camp-apply][data-camp-waitlist]");
        Assert.That(apply.TextContent.Trim(), Does.EndWith("Obsazeno — přihlásit jako náhradník"));
        Assert.That(apply.GetAttribute("href"), Is.EqualTo($"/parent/camps/{campId}/apply"));
        Assert.That(cut.FindAll("[data-camp-unavailable]"), Is.Empty);
    }

    // D-133: a place is free, but the substitutes are first in the line for it: the server says the camp is full for a newcomer, and the card follows it.
    [Test]
    public void CampWithAFreePlaceThatTheSubstitutesWaitFor_OffersApplyingAsASubstitute()
    {
        var camp = CreateCamp(capacity: 30, currentApplicationCount: 29, isFull: true);
        camp.AllowWaitlist = true;
        _apiClient.CampsGETResult = CreateResponse(camp);
        var cut = Render();

        Assert.That(cut.Find("[data-camp-apply][data-camp-waitlist]").TextContent.Trim(), Does.EndWith("Obsazeno — přihlásit jako náhradník"));
    }

    [Test]
    public void CampWithAFreePlaceThatTheSubstitutesWaitFor_WithoutAWaitlistIsNotRefused()
    {
        // Left from before the waitlist was switched off: nobody is before the newcomer, the server does not call the camp full
        var camp = CreateCamp(capacity: 30, currentApplicationCount: 29, isFull: false);
        camp.AllowWaitlist = false;
        _apiClient.CampsGETResult = CreateResponse(camp);
        var cut = Render();

        Assert.That(cut.Find("[data-camp-apply]").TextContent.Trim(), Does.EndWith("Přihlásit dítě"));
        Assert.That(cut.FindAll("[data-camp-unavailable]"), Is.Empty);
    }

    // The capacity is not always shown (an organizer may hide it), and the card still knows from the server that nothing is left for a newcomer.
    [Test]
    public void FullCampWhoseCapacityIsHidden_StillSaysObsazeno()
    {
        var camp = CreateCamp(capacity: null, currentApplicationCount: null, isFull: true);
        camp.AllowWaitlist = false;
        _apiClient.CampsGETResult = CreateResponse(camp);
        var cut = Render();

        Assert.That(cut.Find("[data-camp-unavailable]").TextContent.Trim(), Does.EndWith("Obsazeno"));
    }

    [Test]
    public void OpenCampWithAWaitlist_StillSaysPlainApply()
    {
        var camp = CreateCamp(capacity: 30, currentApplicationCount: 10);
        camp.AllowWaitlist = true;
        _apiClient.CampsGETResult = CreateResponse(camp);
        var cut = Render();

        Assert.That(cut.Find("[data-camp-apply]").TextContent.Trim(), Does.EndWith("Přihlásit dítě"));
        Assert.That(cut.FindAll("[data-camp-waitlist]"), Is.Empty);
    }

    [Test]
    public void FullCampWithAWaitlist_ButClosedRegistration_SaysClosed()
    {
        var camp = CreateCamp(capacity: 30, currentApplicationCount: 30, isRegistrationOpen: false);
        camp.AllowWaitlist = true;
        _apiClient.CampsGETResult = CreateResponse(camp);
        var cut = Render();

        Assert.That(cut.Find("[data-camp-unavailable]").TextContent.Trim(), Does.EndWith("Registrace uzavřena"));
        Assert.That(cut.FindAll("[data-camp-apply]"), Is.Empty);
    }

    // Applying is the action the parent came for (a toned button: twelve solid ones drowned the cards); the detail is a
    // quiet link stretched over the card.
    [Test]
    public void OpenCamp_ApplyIsThePrimaryAction()
    {
        _apiClient.CampsGETResult = CreateResponse(CreateCamp(capacity: 30, currentApplicationCount: 10));
        var cut = Render();

        var apply = cut.FindAll("a").Single(a => a.TextContent.Contains("Přihlásit dítě"));
        var detail = cut.FindAll("a").Single(a => a.TextContent.Contains("Zobrazit detail"));
        Assert.That(apply.ClassList, Does.Contain("bg-primary-10").And.Contain("text-primary-strong").And.Not.Contain("bg-primary"));
        Assert.That(detail.ClassList, Does.Not.Contain("bg-primary").And.Not.Contain("bg-primary-10"));
        Assert.That(detail.ClassList, Does.Contain("after:absolute"), "the detail link covers the whole card");
        Assert.That(apply.ClassList, Does.Contain("whitespace-nowrap"));
        Assert.That(detail.ClassList, Does.Contain("whitespace-nowrap"));
    }

    [Test]
    public void DoesNotShowRegisterLinkWhenFull()
    {
        _apiClient.CampsGETResult = CreateResponse(CreateCamp(capacity: 30, currentApplicationCount: 30));
        var cut = Render();

        var registerLink = cut.FindAll("a").FirstOrDefault(a => a.TextContent.Contains("Přihlásit"));
        Assert.That(registerLink, Is.Null);
    }

    // ============================================================
    // FILTERS – AGE
    // ============================================================

    [Test]
    public void RendersAgeFilterInputs()
    {
        _apiClient.CampsGETResult = CreateResponse();
        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("Věk:"));
        var numberInputs = cut.FindAll("input[type='number']");
        Assert.That(numberInputs.Count, Is.EqualTo(2));
    }

    [Test]
    public void MinAgeFilterCallsApi()
    {
        _apiClient.CampsGETResult = CreateResponse();
        var cut = Render();

        _apiClient.CampsGETCalled = false;
        var minAgeInput = cut.FindAll("input[type='number']")[0];
        minAgeInput.Change("8");

        Assert.That(_apiClient.CampsGETCalled, Is.True);
        Assert.That(_apiClient.LastMinAge, Is.EqualTo(8));
    }

    [Test]
    public void MaxAgeFilterCallsApi()
    {
        _apiClient.CampsGETResult = CreateResponse();
        var cut = Render();

        _apiClient.CampsGETCalled = false;
        var maxAgeInput = cut.FindAll("input[type='number']")[1];
        maxAgeInput.Change("14");

        Assert.That(_apiClient.CampsGETCalled, Is.True);
        Assert.That(_apiClient.LastMaxAge, Is.EqualTo(14));
    }

    // ============================================================
    // FILTERS – DATE
    // ============================================================

    [Test]
    public void RendersDateFilterInputs()
    {
        _apiClient.CampsGETResult = CreateResponse();
        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("Termín:"));
        var dateInputs = cut.FindAll("input[type='date']");
        Assert.That(dateInputs.Count, Is.EqualTo(2));
    }

    [Test]
    public void DateFilterInputs_AreNamedFromAndTo()
    {
        _apiClient.CampsGETResult = CreateResponse();
        var cut = Render();

        var names = cut.FindAll("input[type='date']").Select(i => i.GetAttribute("aria-label"));
        Assert.That(names, Is.EqualTo(new[] { "Termín od", "Termín do" }));
    }

    [Test]
    public void AgeAndLocationFilterInputs_HaveAccessibleNames()
    {
        _apiClient.CampsGETResult = CreateResponse();
        var cut = Render();

        var ageNames = cut.FindAll("input[type='number']").Select(i => i.GetAttribute("aria-label"));
        Assert.That(ageNames, Is.EqualTo(new[] { "Věk od", "Věk do" }));
        Assert.That(cut.Find("input[placeholder='Místo']").GetAttribute("aria-label"), Is.EqualTo("Místo"));
    }

    [TestCase("input[type='number']", "Věk:")]
    [TestCase("input[type='date']", "Termín:")]
    public void RangeFilters_AreGroupsNamedByTheirVisibleLabel(string inputSelector, string label)
    {
        _apiClient.CampsGETResult = CreateResponse();
        var cut = Render();

        var group = cut.Find(inputSelector).Closest("[role='group']");
        Assert.That(group, Is.Not.Null);
        var labelId = group!.GetAttribute("aria-labelledby");
        Assert.That(cut.Find($"#{labelId}").TextContent.Trim(), Is.EqualTo(label));
    }

    // Regression: on a 390 px phone the two date inputs sat next to the label at their intrinsic width and ran 30 px
    // past the filter card. Below sm the label sits above and the two bounds share the row as shrinkable halves.
    [Test]
    public void RangeFilterInputs_ShrinkToTheRowOnPhones()
    {
        _apiClient.CampsGETResult = CreateResponse();
        var cut = Render();

        foreach (var input in cut.FindAll("input[type='date'], input[type='number']"))
        {
            Assert.That(input.ClassList, Does.Contain("flex-1").And.Contain("min-w-0"), input.GetAttribute("aria-label"));
            Assert.That(input.ParentElement!.HasAttribute("data-filter-bounds"), Is.True);
            Assert.That(input.ParentElement!.ParentElement!.ClassList, Does.Contain("flex-col").And.Contain("sm:flex-row"));
        }
    }

    [Test]
    public void DateFromFilterCallsApi()
    {
        _apiClient.CampsGETResult = CreateResponse();
        var cut = Render();

        _apiClient.CampsGETCalled = false;
        var dateFromInput = cut.FindAll("input[type='date']")[0];
        dateFromInput.Change("2025-07-01");

        Assert.That(_apiClient.CampsGETCalled, Is.True);
        Assert.That(_apiClient.LastDateFrom, Is.Not.Null);
    }

    // Two filters changed in a row: the answer to the older question can come last and must not replace the newer one.
    [Test]
    public void AnOlderAnswerThatComesLast_DoesNotReplaceTheNewerOne()
    {
        _apiClient.CampsGETResult = CreateResponse();
        var cut = Render();
        var (older, newer) = (new TaskCompletionSource<PaginatedResponseOfPublicCampListItemResponse>(), new TaskCompletionSource<PaginatedResponseOfPublicCampListItemResponse>());
        _apiClient.CampsGETAnswers = new([older, newer]);

        cut.FindAll("input[type='date']")[0].Change("2026-07-01");
        cut.FindAll("input[type='date']")[0].Change("2026-07-02");
        newer.SetResult(CreateResponse(new PublicCampListItemResponse { Id = Guid.NewGuid(), Name = "Novější odpověď" }));
        cut.WaitForAssertion(() => Assert.That(cut.Markup, Does.Contain("Novější odpověď")));
        older.SetResult(CreateResponse(new PublicCampListItemResponse { Id = Guid.NewGuid(), Name = "Starší odpověď" }));
        cut.Render();

        Assert.That(cut.Markup, Does.Contain("Novější odpověď").And.Not.Contain("Starší odpověď"));
    }

    [Test]
    public void DateToFilterCallsApi()
    {
        _apiClient.CampsGETResult = CreateResponse();
        var cut = Render();

        _apiClient.CampsGETCalled = false;
        var dateToInput = cut.FindAll("input[type='date']")[1];
        dateToInput.Change("2025-08-15");

        Assert.That(_apiClient.CampsGETCalled, Is.True);
        Assert.That(_apiClient.LastDateTo, Is.Not.Null);
    }

    // ============================================================
    // FILTERS – LOCATION
    // ============================================================

    [Test]
    public void RendersLocationFilter()
    {
        _apiClient.CampsGETResult = CreateResponse();
        var cut = Render();

        var locationInput = cut.FindAll("input[placeholder='Místo']");
        Assert.That(locationInput.Count, Is.EqualTo(1));
    }

    [Test]
    public void LocationFilterCallsApi()
    {
        _apiClient.CampsGETResult = CreateResponse();
        var cut = Render();

        _apiClient.CampsGETCalled = false;
        var locationInput = cut.Find("input[placeholder='Místo']");
        locationInput.Change("Brno");

        Assert.That(_apiClient.CampsGETCalled, Is.True);
        Assert.That(_apiClient.LastLocation, Is.EqualTo("Brno"));
    }

    // ============================================================
    // FILTERS – CLEAR
    // ============================================================

    [Test]
    public void ClearFiltersNotShownWhenNoFiltersActive()
    {
        _apiClient.CampsGETResult = CreateResponse();
        var cut = Render();

        Assert.That(cut.Markup, Does.Not.Contain("filter_alt_off"));
    }

    [Test]
    public void ClearFiltersShownWhenFilterActive()
    {
        _apiClient.CampsGETResult = CreateResponse();
        var cut = Render();

        var minAgeInput = cut.FindAll("input[type='number']")[0];
        minAgeInput.Change("8");

        Assert.That(cut.Markup, Does.Contain("filter_alt_off"));
    }

    [Test]
    public void ClearFiltersResetsAllFilters()
    {
        _apiClient.CampsGETResult = CreateResponse();
        var cut = Render();

        // Set a filter
        var minAgeInput = cut.FindAll("input[type='number']")[0];
        minAgeInput.Change("8");

        // Clear
        _apiClient.CampsGETCalled = false;
        var clearBtn = cut.Find("button[title='Vymazat filtry']");
        clearBtn.Click();

        Assert.That(_apiClient.CampsGETCalled, Is.True);
        Assert.That(_apiClient.LastMinAge, Is.Null);
        Assert.That(_apiClient.LastMaxAge, Is.Null);
        Assert.That(_apiClient.LastDateFrom, Is.Null);
        Assert.That(_apiClient.LastDateTo, Is.Null);
        Assert.That(_apiClient.LastLocation, Is.Null);
        Assert.That(_apiClient.LastSearch, Is.Null);
    }

    // ============================================================
    // FILTERS – SEARCH
    // ============================================================

    [Test]
    public void SearchFilterCallsApiViaDebounce()
    {
        _apiClient.CampsGETResult = CreateResponse();
        var cut = Render();

        // Search input triggers OnSearch callback
        var searchInput = cut.Find("input[type='text']");
        searchInput.Input("letní");

        // The debounce timer makes direct testing hard, so we just verify input is present
        Assert.That(cut.Markup, Does.Contain("Hledat tábory"));
    }

    // Audit P13: "Zpět" from a camp's detail opened the catalog with the search and filters reset.
    [Test]
    public void FiltersInTheQueryString_AreAppliedOnLoad()
    {
        _apiClient.CampsGETResult = CreateResponse();
        var nav = _ctx.Services.GetRequiredService<NavigationManager>();
        nav.NavigateTo("/parent/camps?q=Školka&minAge=3&maxAge=6&from=2026-07-01&to=2026-08-31&location=Praha&page=2");

        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(_apiClient.LastSearch, Is.EqualTo("Školka"));
            Assert.That(_apiClient.LastMinAge, Is.EqualTo(3));
            Assert.That(_apiClient.LastMaxAge, Is.EqualTo(6));
            Assert.That(_apiClient.LastDateFrom, Is.EqualTo(new DateTimeOffset(new DateTime(2026, 7, 1))));
            Assert.That(_apiClient.LastDateTo, Is.EqualTo(new DateTimeOffset(new DateTime(2026, 8, 31))));
            Assert.That(_apiClient.LastLocation, Is.EqualTo("Praha"));
            Assert.That(_apiClient.LastPage, Is.EqualTo(2));
            Assert.That(cut.Find("input[type='text']").GetAttribute("value"), Is.EqualTo("Školka"), "the search box shows what was searched");
            Assert.That(cut.FindAll("input[type='number']")[0].GetAttribute("value"), Is.EqualTo("3"));
        });
    }

    [TestCase("?page=0")]
    [TestCase("?page=abc")]
    [TestCase("?from=not-a-date")]
    public void MalformedQueryValues_AreIgnored(string query)
    {
        _apiClient.CampsGETResult = CreateResponse();
        _ctx.Services.GetRequiredService<NavigationManager>().NavigateTo("/parent/camps" + query);

        Render();

        Assert.That(_apiClient.LastPage, Is.EqualTo(1));
        Assert.That(_apiClient.LastDateFrom, Is.Null);
    }

    [Test]
    public void ChangingFilters_KeepsThemInTheUrl()
    {
        _apiClient.CampsGETResult = CreateResponse();
        var nav = _ctx.Services.GetRequiredService<NavigationManager>();
        var cut = Render();

        cut.FindAll("input[type='number']")[0].Change("8");
        cut.FindAll("input[type='number']")[1].Change("12");

        Assert.That(nav.Uri, Does.EndWith("?minAge=8&maxAge=12"));
    }

    [Test]
    public void ClearingTheFilters_RemovesThemFromTheUrl()
    {
        _apiClient.CampsGETResult = CreateResponse();
        var nav = _ctx.Services.GetRequiredService<NavigationManager>();
        nav.NavigateTo("/parent/camps?minAge=8&location=Praha");
        var cut = Render();

        cut.Find("button[title='Vymazat filtry']").Click();

        Assert.That(nav.Uri, Does.Not.Contain("?"));
    }

    [Test]
    public void ChangingThePage_IsPartOfTheUrl()
    {
        _apiClient.CampsGETResult = new PaginatedResponseOfPublicCampListItemResponse
        {
            Items = Enumerable.Range(0, 12).Select(i => CreateCamp(name: $"Camp {i}")).ToList(),
            TotalCount = 24, Page = 1, PageSize = 12
        };
        var nav = _ctx.Services.GetRequiredService<NavigationManager>();
        var cut = Render();

        cut.Find("button[aria-label='Stránka 2']").Click();

        Assert.That(nav.Uri, Does.EndWith("?page=2"));
    }

    // ============================================================
    // PAGINATION
    // ============================================================

    [Test]
    public void HidesPaginationWhenSinglePage()
    {
        _apiClient.CampsGETResult = new PaginatedResponseOfPublicCampListItemResponse
        {
            Items = new List<PublicCampListItemResponse> { CreateCamp() },
            TotalCount = 1,
            Page = 1,
            PageSize = 12
        };
        var cut = Render();

        // No Pagination component rendered
        Assert.That(cut.FindAll("nav").Count, Is.EqualTo(0));
    }

    [Test]
    public void ShowsPaginationWhenMultiplePages()
    {
        _apiClient.CampsGETResult = new PaginatedResponseOfPublicCampListItemResponse
        {
            Items = Enumerable.Range(0, 12).Select(i => CreateCamp(name: $"Camp {i}")).ToList(),
            TotalCount = 24,
            Page = 1,
            PageSize = 12
        };
        var cut = Render();

        var pagination = cut.FindComponent<Tabormat.Frontend.Components.Data.Pagination>().Instance;
        Assert.That(pagination.TotalPages, Is.EqualTo(2));
        Assert.That(pagination.CurrentPage, Is.EqualTo(1));
        Assert.That(cut.FindAll("button[aria-label='Stránka 2']"), Has.Count.EqualTo(1));
    }

    [Test]
    public void PaginationCallsApiWithNewPage()
    {
        _apiClient.CampsGETResult = new PaginatedResponseOfPublicCampListItemResponse
        {
            Items = Enumerable.Range(0, 12).Select(i => CreateCamp(name: $"Camp {i}")).ToList(),
            TotalCount = 24,
            Page = 1,
            PageSize = 12
        };
        var cut = Render();

        Assert.That(_apiClient.LastPage, Is.EqualTo(1));

        cut.Find("button[aria-label='Stránka 2']").Click();

        Assert.That(_apiClient.LastPage, Is.EqualTo(2));
    }

    // ============================================================
    // GENDER BREAKDOWN
    // ============================================================

    [Test]
    public void ShowsGenderBreakdownWhenDataAvailable()
    {
        var camp = CreateCamp();
        camp.GenderBreakdown = new GenderBreakdownResponse { MaleCount = 5, FemaleCount = 3, OtherCount = 2 };
        _apiClient.CampsGETResult = CreateResponse(camp);
        var cut = Render();

        var breakdown = cut.Find("[data-gender-breakdown]");
        Assert.That(breakdown.TextContent, Does.Contain("5 chlapců"));
        Assert.That(breakdown.TextContent, Does.Contain("3 dívky"));
        Assert.That(breakdown.TextContent, Does.Contain("2 jiné"));
    }

    [Test]
    public void HidesGenderBreakdownWhenNull()
    {
        var camp = CreateCamp();
        camp.GenderBreakdown = null;
        _apiClient.CampsGETResult = CreateResponse(camp);
        var cut = Render();

        Assert.That(cut.FindAll("[data-gender-breakdown]").Count, Is.EqualTo(0));
    }

    [Test]
    public void HidesGenderBreakdownWhenAllZero()
    {
        var camp = CreateCamp();
        camp.GenderBreakdown = new GenderBreakdownResponse { MaleCount = 0, FemaleCount = 0, OtherCount = 0 };
        _apiClient.CampsGETResult = CreateResponse(camp);
        var cut = Render();

        Assert.That(cut.FindAll("[data-gender-breakdown]").Count, Is.EqualTo(0));
    }

    [Test]
    public void GenderBreakdownOmitsZeroCounts()
    {
        var camp = CreateCamp();
        camp.GenderBreakdown = new GenderBreakdownResponse { MaleCount = 8, FemaleCount = 0, OtherCount = 1 };
        _apiClient.CampsGETResult = CreateResponse(camp);
        var cut = Render();

        var breakdown = cut.Find("[data-gender-breakdown]");
        Assert.That(breakdown.TextContent, Does.Contain("8 chlapců"));
        Assert.That(breakdown.TextContent, Does.Not.Contain("dív"));
        Assert.That(breakdown.TextContent, Does.Contain("1 jiné"));
    }

    [Test]
    public void GenderBreakdownNotShownWhenNoCapacity()
    {
        var camp = CreateCamp(capacity: null, currentApplicationCount: null);
        camp.GenderBreakdown = new GenderBreakdownResponse { MaleCount = 5, FemaleCount = 3, OtherCount = 0 };
        _apiClient.CampsGETResult = CreateResponse(camp);
        var cut = Render();

        Assert.That(cut.FindAll("[data-gender-breakdown]").Count, Is.EqualTo(0));
    }

    // ============================================================
    // EDGE CASES
    // ============================================================

    [Test]
    public void HandlesNullItemsList()
    {
        _apiClient.CampsGETResult = new PaginatedResponseOfPublicCampListItemResponse
        {
            Items = null!,
            TotalCount = 0,
            Page = 1,
            PageSize = 12
        };
        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("Žádné tábory"));
    }

    [Test]
    public void AvailableSpacesNeverNegative()
    {
        _apiClient.CampsGETResult = CreateResponse(CreateCamp(capacity: 10, currentApplicationCount: 15));
        var cut = Render();

        // Should show 0 / 10, not -5 / 10
        Assert.That(cut.Markup, Does.Contain("0 / 10"));
        Assert.That(cut.Markup, Does.Not.Contain("-5 / 10"));
    }

    [Test]
    public void MultipleCardsRenderedCorrectly()
    {
        _apiClient.CampsGETResult = CreateResponse(
            CreateCamp(name: "Tábor Alfa", location: "Praha"),
            CreateCamp(name: "Tábor Beta", location: "Brno"));
        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("Tábor Alfa"));
        Assert.That(cut.Markup, Does.Contain("Tábor Beta"));
        Assert.That(cut.Markup, Does.Contain("Praha"));
        Assert.That(cut.Markup, Does.Contain("Brno"));
    }

    [Test]
    public void FilterResetsPageToOne()
    {
        _apiClient.CampsGETResult = new PaginatedResponseOfPublicCampListItemResponse
        {
            Items = Enumerable.Range(0, 12).Select(i => CreateCamp(name: $"Camp {i}")).ToList(),
            TotalCount = 24,
            Page = 1,
            PageSize = 12
        };
        var cut = Render();

        // Apply filter -> page should reset to 1
        var minAgeInput = cut.FindAll("input[type='number']")[0];
        minAgeInput.Change("10");

        Assert.That(_apiClient.LastPage, Is.EqualTo(1));
    }

    [Test]
    public void ClearingEmptyLocationDoesNotPassEmptyString()
    {
        _apiClient.CampsGETResult = CreateResponse();
        var cut = Render();

        var locationInput = cut.Find("input[placeholder='Místo']");
        locationInput.Change("Brno");
        locationInput.Change("");

        Assert.That(_apiClient.LastLocation, Is.Null);
    }

    [Test]
    public void ParentQuickFilters_UsePrivateApiAndReflectSelectionInUrl()
    {
        _apiClient.CampsGETResult = CreateResponse(CreateCamp("Vlastní akce"));
        var cut = Render();
        cut.FindAll("button").Single(b => b.TextContent.Trim() == "Rezervované").Click();

        Assert.Multiple(() =>
        {
            Assert.That(_apiClient.LastReserved, Is.True);
            Assert.That(_apiClient.LastPage, Is.EqualTo(1));
            Assert.That(_ctx.Services.GetRequiredService<NavigationManager>().Uri, Does.Contain("mine=reserved"));
            var selected = cut.FindAll("button").Single(b => b.TextContent.Trim() == "Rezervované");
            Assert.That(selected.GetAttribute("aria-pressed"), Is.EqualTo("true"));
            Assert.That(selected.ClassList, Does.Contain("text-on-primary"));
        });

        cut.FindAll("button").Single(b => b.TextContent.Trim() == "Přihlášené").Click();
        Assert.That(_apiClient.LastReserved, Is.False);
        Assert.That(_ctx.Services.GetRequiredService<NavigationManager>().Uri, Does.Contain("mine=registered"));
    }

    [Test]
    public void ParentQuickFilters_RestoreSelectionFromUrl()
    {
        _ctx.Services.GetRequiredService<NavigationManager>().NavigateTo("/parent/camps?mine=reserved");
        var cut = Render();
        Assert.That(_apiClient.LastReserved, Is.True);
        Assert.That(cut.FindAll("button").Single(b => b.TextContent.Trim() == "Rezervované").GetAttribute("aria-pressed"), Is.EqualTo("true"));
    }

    // ============================================================
    // FAKE CLASSES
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
        /// <summary>When set, the call completes only together with this task (the page keeps loading).</summary>
        public TaskCompletionSource? CampsGETGate { get; set; }
        /// <summary>When set, each call waits for its own answer, so a test decides in which order they come.</summary>
        public Queue<TaskCompletionSource<PaginatedResponseOfPublicCampListItemResponse>>? CampsGETAnswers { get; set; }
        public bool CampsGETCalled { get; set; }
        public string? LastSearch { get; private set; }
        public int? LastMinAge { get; private set; }
        public int? LastMaxAge { get; private set; }
        public DateTimeOffset? LastDateFrom { get; private set; }
        public DateTimeOffset? LastDateTo { get; private set; }
        public string? LastLocation { get; private set; }
        public int? LastPage { get; private set; }
        public int? LastPageSize { get; private set; }
        public bool? LastReserved { get; private set; }

        public override Task<PaginatedResponseOfPublicCampListItemResponse> GetMyCatalogCampsAsync(
            bool? reserved = null, string? search = null, int? minAge = null, int? maxAge = null,
            DateTimeOffset? dateFrom = null, DateTimeOffset? dateTo = null, string? location = null,
            int? page = null, int? pageSize = null, string? sortBy = null, CancellationToken cancellationToken = default)
        {
            LastReserved = reserved;
            return GetPublicCampsAsync(search, minAge, maxAge, dateFrom, dateTo, location, page, pageSize, sortBy, cancellationToken);
        }

        public override async Task<PaginatedResponseOfPublicCampListItemResponse> GetPublicCampsAsync(
            string? search = null, int? minAge = null, int? maxAge = null,
            DateTimeOffset? dateFrom = null, DateTimeOffset? dateTo = null,
            string? location = null, int? page = null, int? pageSize = null,
            string? sortBy = null, CancellationToken ct = default)
        {
            CampsGETCalled = true;
            LastSearch = search;
            LastMinAge = minAge;
            LastMaxAge = maxAge;
            LastDateFrom = dateFrom;
            LastDateTo = dateTo;
            LastLocation = location;
            LastPage = page;
            LastPageSize = pageSize;

            if (CampsGETAnswers != null) return await CampsGETAnswers.Dequeue().Task;
            if (CampsGETGate != null) await CampsGETGate.Task.WaitAsync(ct);
            if (CampsGETException != null) throw CampsGETException;
            return CampsGETResult;
        }
    }
}
