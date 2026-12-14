using Bunit;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Pages.Organizer;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Store.Auth;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;
using Fluxor;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Tabormat.Frontend.Tests.TestDoubles;

namespace Tabormat.Frontend.Tests.Pages.Organizer;

[TestFixture]
public class DashboardTests
{
    private BunitContext _ctx = null!;
    private FakeApiClient _apiClient = null!;
    private FakeNotificationService _notificationService = null!;
    private FakeState<AuthState> _authState = null!;
    private static readonly Guid TestOrganizerId = Guid.NewGuid();

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _apiClient = new FakeApiClient();
        _notificationService = new FakeNotificationService();

        _ctx.Services.AddSingleton<ITabormatApiClient>(_apiClient);
        _ctx.Services.AddSingleton<INotificationService>(_notificationService);
        _ctx.Services.AddSingleton<IApiErrorHandler>(new ApiErrorHandler(_notificationService));
        // The banner of a new version (UpdateBanner) remembers a closed version in the browser.
        _ctx.Services.AddSingleton<IBrowserStorage>(new FakeBrowserStorage());

        _authState = new FakeState<AuthState>(new());
        _authState.SetState(new AuthState { OrganizerId = TestOrganizerId, EventTypes = [EventType.Camp] });
        _ctx.Services.AddSingleton<IState<AuthState>>(_authState);
    }

    [TearDown]
    public void TearDown()
    {
        _ctx.Dispose();
    }

    private IRenderedComponent<Dashboard> Render()
    {
        return _ctx.Render<Dashboard>();
    }

    // ============================================================
    // RENDERING & STRUCTURE
    // ============================================================

    // The banner of a new version stands under the banner of the own SMTP server, inside the page.
    [Test]
    public void ANewerVersion_IsAnnouncedOnTheOverview()
    {
        _apiClient.UpdateStatus = new(true, "1.2.0", "1.3.0", true, DateTime.UtcNow, null, HostingTarget.Docker, false);

        var cut = Render();

        Assert.That(cut.WaitForElement("[data-update-banner-text]").TextContent, Is.EqualTo("Je k dispozici nová verze Tabormatu 1.3.0 (máte 1.2.0)."));
    }

    [Test]
    public void WithoutANewerVersion_TheOverviewHasNoBanner()
    {
        var cut = Render();

        cut.WaitForElement("h1");
        Assert.That(cut.FindAll("[data-update-banner]"), Is.Empty);
    }

    [Test]
    public void RendersPageHeading()
    {
        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("Přehled"));
    }

    [Test]
    public void RendersWelcomeText()
    {
        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("Vítejte zpět"));
    }

    [Test]
    public void RendersThreeStatCards()
    {
        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("Nové přihlášky"));
        Assert.That(cut.Markup, Does.Contain("Dokumenty ke kontrole"));
        Assert.That(cut.Markup, Does.Contain("Neuhrazené faktury"));
    }

    // B-032: each tile opens the list of what it counts across all camps; "Nové přihlášky" counts the New ones only, so
    // its link carries the New filter (the list's default would add those waiting for the parent).
    [TestCase("applications", "/organizer/applications?status=New", "Nové přihlášky")]
    [TestCase("documents", "/organizer/documents", "Dokumenty ke kontrole")]
    [TestCase("invoices", "/organizer/invoices", "Neuhrazené faktury")]
    public void StatCards_LinkToTheirLists(string list, string href, string title)
    {
        var cut = Render();

        var link = cut.Find($"a[data-dashboard-link='{list}']");
        Assert.That(link.GetAttribute("href"), Is.EqualTo(href));
        Assert.That(link.QuerySelector("[data-stat-title]")!.TextContent, Is.EqualTo(title));
    }

    // D-128: the tile "Volné místo" appears only while a place is free and somebody waits for it.
    [Test]
    public void WaitlistTile_IsHiddenWhenNobodyWaitsForAFreePlace()
    {
        _apiClient.DashboardResult = new DashboardResponse { WaitlistedWithFreePlace = 0 };

        var cut = Render();

        Assert.That(cut.FindAll("a[data-dashboard-link='waitlist']"), Is.Empty);
    }

    [Test]
    public void WaitlistTile_OneEvent_OpensItsNahradniciTab()
    {
        var campId = Guid.NewGuid();
        _apiClient.DashboardResult = new DashboardResponse { WaitlistedWithFreePlace = 4, CampsWithFreePlaceForWaitlist = 1, WaitlistCampId = campId };

        var cut = Render();

        var link = cut.Find("a[data-dashboard-link='waitlist']");
        Assert.That(link.GetAttribute("href"), Is.EqualTo($"/organizer/camps/{campId}?tab=waitlist"));
        Assert.That(link.QuerySelector("[data-stat-title]")!.TextContent, Is.EqualTo("Volné místo"));
        Assert.That(link.QuerySelector("[data-stat-value]")!.TextContent, Is.EqualTo("4"));
        Assert.That(link.QuerySelector("[data-stat-badge]")!.TextContent, Is.EqualTo("náhradníci čekají"));
        // The name of the link is its visible text: an aria-label in another word order does not contain what is shown (WCAG 2.5.3, axe label-content-name-mismatch)
        Assert.That(link.HasAttribute("aria-label"), Is.False);
    }

    [Test]
    public void WaitlistTile_MoreEvents_OpensTheListOfEvents()
    {
        _apiClient.DashboardResult = new DashboardResponse { WaitlistedWithFreePlace = 1, CampsWithFreePlaceForWaitlist = 2, WaitlistCampId = Guid.NewGuid() };

        var cut = Render();

        var link = cut.Find("a[data-dashboard-link='waitlist']");
        Assert.That(link.GetAttribute("href"), Is.EqualTo("/organizer/camps"));
        Assert.That(link.QuerySelector("[data-stat-badge]")!.TextContent, Is.EqualTo("náhradník čeká"));
        Assert.That(link.HasAttribute("aria-label"), Is.False);
    }

    [Test]
    public void RendersStatCardValues()
    {
        _apiClient.DashboardResult = new DashboardResponse
        {
            PendingApplications = 12,
            PendingDocuments = 8,
            UnpaidInvoices = 5
        };

        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("12"));
        Assert.That(cut.Markup, Does.Contain("8"));
        Assert.That(cut.Markup, Does.Contain("5"));
    }

    [Test]
    public void RendersActiveCampsSection()
    {
        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("Aktivní tábory"));
        Assert.That(cut.Markup, Does.Contain("Správa registrací a kapacity"));
    }

    [Test]
    public void DoesNotRenderActivitySection()
    {
        var cut = Render();

        Assert.That(cut.Markup, Does.Not.Contain("Nedávná aktivita"));
        Assert.That(cut.Markup, Does.Not.Contain("Zatím žádná aktivita"));
    }

    [Test]
    public void RendersCreateCampButton()
    {
        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("Vytvořit tábor"));
    }

    [Test]
    public void CreateCampButton_HasCorrectHref()
    {
        var cut = Render();

        var link = cut.FindAll("a").FirstOrDefault(a => a.TextContent.Contains("Vytvořit tábor"));
        Assert.That(link, Is.Not.Null);
        Assert.That(link!.GetAttribute("href"), Does.Contain("/organizer/camps/create"));
    }

    // ============================================================
    // API CALLS
    // ============================================================

    [Test]
    public void CallsDashboardApi_OnLoad()
    {
        Render();

        Assert.That(_apiClient.LastDashboardOrganizerId, Is.EqualTo(TestOrganizerId));
    }

    [Test]
    public void CallsCampsApi_OnLoad()
    {
        Render();

        Assert.That(_apiClient.LastCampsOrganizerId, Is.EqualTo(TestOrganizerId));
    }

    [Test]
    public void CallsCampsApi_WithPageSize5()
    {
        Render();

        Assert.That(_apiClient.LastCampsPageSize, Is.EqualTo(5));
    }

    // ============================================================
    // CAMPS TABLE
    // ============================================================

    [Test]
    public void RendersCampNames()
    {
        _apiClient.CampsResult = CreateCampsResponse(
            CreateCamp("Letní věda 2024"),
            CreateCamp("Survival kemp")
        );

        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("Letní věda 2024"));
        Assert.That(cut.Markup, Does.Contain("Survival kemp"));
    }

    [Test]
    public void RendersCampDates()
    {
        _apiClient.CampsResult = CreateCampsResponse(
            CreateCamp("Test", startDate: new DateTime(2024, 7, 12), endDate: new DateTime(2024, 7, 25))
        );

        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("12.07.2024"));
        Assert.That(cut.Markup, Does.Contain("25.07.2024"));
    }

    [Test]
    public void RendersCampPrice()
    {
        var camp = CreateCamp("Test");
        camp.Price = 4500;
        _apiClient.CampsResult = CreateCampsResponse(camp);

        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("Kč"));
    }

    // B-146: the term of a camp is „od – do“, a one-day event (D-051) shows its day once.
    [Test]
    public void RendersTheTerm_OneDayEventWithOneDate()
    {
        _apiClient.CampsResult = CreateCampsResponse(
            CreateCamp("Tábor", startDate: new DateTime(2027, 7, 1), endDate: new DateTime(2027, 7, 14)),
            CreateCamp("Výlet", startDate: new DateTime(2027, 1, 14), endDate: new DateTime(2027, 1, 14)));

        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("01.07.2027 – 14.07.2027"));
        Assert.That(cut.Markup, Does.Contain("14.01.2027"));
        Assert.That(cut.Markup, Does.Not.Contain("14.01.2027 –"));
    }

    // Regression: the "Akce" (⋮) button had no handler, clicking it did nothing.
    [TestCase("detail", "")]
    [TestCase("edit", "/edit")]
    [TestCase("participants", "?tab=participants")]
    public void CampActionsMenu_NavigatesToTheChosenPage(string action, string suffix)
    {
        var campId = Guid.NewGuid();
        _apiClient.CampsResult = CreateCampsResponse(CreateCamp("Letní věda", id: campId));
        var cut = Render();

        var trigger = cut.Find($"[data-camp-actions='{campId}'] button[aria-haspopup='menu']");
        Assert.That(trigger.GetAttribute("aria-label"), Is.EqualTo("Akce – Letní věda"));
        trigger.Click();
        var items = cut.FindAll("[role=menuitem]").Select(i => i.TextContent.Trim()).ToList();
        Assert.That(items, Is.EqualTo(new[] { "visibilityDetail", "editUpravit", "groupÚčastníci" }));
        cut.Find($"[data-camp-action='{action}']").Click();

        var nav = _ctx.Services.GetRequiredService<NavigationManager>();
        Assert.That(nav.Uri, Does.EndWith($"/organizer/camps/{campId}{suffix}"));
    }

    // The tiles were not links while the lists did not exist (26eee76); since B-032 all three are, so they still behave the same.
    [Test]
    public void StatCards_AreAllLinks_SoAllThreeBehaveTheSame()
    {
        var cut = Render();

        Assert.That(cut.FindAll("a[data-dashboard-link] [data-stat-title]").Select(t => t.TextContent),
            Is.EqualTo(new[] { "Nové přihlášky", "Dokumenty ke kontrole", "Neuhrazené faktury" }));
    }

    // D-144: the tile of the requests to correct a sent application is shown only while one waits, and opens the list across all events.
    [Test]
    public void TheChangeRequestTile_CountsTheWaitingRequests_AndOpensTheirList()
    {
        _apiClient.DashboardResult = new DashboardResponse { PendingChangeRequests = 4 };

        var cut = Render();

        var link = cut.WaitForElement("a[data-dashboard-link='change-requests']");
        Assert.Multiple(() =>
        {
            Assert.That(link.GetAttribute("href"), Is.EqualTo("/organizer/change-requests"));
            Assert.That(link.QuerySelector("[data-stat-title]")!.TextContent, Is.EqualTo("Žádosti o opravu"));
            Assert.That(link.QuerySelector("[data-stat-value]")!.TextContent.Trim(), Is.EqualTo("4"));
        });
    }

    [Test]
    public void TheChangeRequestTile_IsNotShown_WhenNoRequestWaits()
    {
        _apiClient.DashboardResult = new DashboardResponse { PendingChangeRequests = 0 };

        var cut = Render();

        cut.WaitForAssertion(() => Assert.That(cut.FindAll("a[data-dashboard-link]"), Has.Count.EqualTo(3)));
        Assert.That(cut.FindAll("a[data-dashboard-link='change-requests']"), Is.Empty);
    }

    // D-124: the fourth tile counts what is not ready at the events of the next days and opens the readiness of the event that starts first; it is shown only when there is something to do.
    [Test]
    public void TheReadinessTile_CountsTheApplicationsNotReady_AndOpensTheTabOfTheEventThatStartsFirst()
    {
        var campId = Guid.NewGuid();
        _apiClient.SoonResult = new ReadinessSoonResponse { EventCount = 2, NotReadyApplications = 7, Days = 14, FirstCampId = campId };

        var cut = Render();

        var link = cut.WaitForElement("a[data-dashboard-link='readiness']");
        Assert.Multiple(() =>
        {
            Assert.That(link.GetAttribute("href"), Is.EqualTo($"/organizer/camps/{campId}?tab=readiness"));
            Assert.That(link.QuerySelector("[data-stat-title]")!.TextContent, Is.EqualTo("Akce do 14 dnů: nepřipraveno"));
            Assert.That(link.QuerySelector("[data-stat-value]")!.TextContent.Trim(), Is.EqualTo("7"));
            Assert.That(_apiClient.LastSoonOrganizerId, Is.EqualTo(TestOrganizerId));
        });
    }

    // UX review W3/W7: five tiles in a grid of four left the fifth alone on a second row, five in a row cut their titles; five go as three and two, six as two rows of three.
    [TestCase(false, false, false, 3, "md:grid-cols-3")]
    [TestCase(true, false, false, 4, "xl:grid-cols-4")]
    [TestCase(false, false, true, 4, "xl:grid-cols-4")]
    [TestCase(true, true, false, 5, "xl:grid-cols-6")]
    [TestCase(false, true, true, 5, "xl:grid-cols-6")]
    [TestCase(true, true, true, 6, "xl:grid-cols-6")]
    public void TheTiles_FillTheirRowsOfAWideScreen(bool waitlist, bool readiness, bool changeRequests, int tiles, string columns)
    {
        _apiClient.DashboardResult = new DashboardResponse
        {
            WaitlistedWithFreePlace = waitlist ? 2 : 0,
            CampsWithFreePlaceForWaitlist = waitlist ? 1 : 0,
            WaitlistCampId = waitlist ? Guid.NewGuid() : null,
            PendingChangeRequests = changeRequests ? 3 : 0,
        };
        _apiClient.SoonResult = readiness
            ? new ReadinessSoonResponse { EventCount = 1, NotReadyApplications = 3, Days = 14, FirstCampId = Guid.NewGuid() }
            : new ReadinessSoonResponse { EventCount = 0, NotReadyApplications = 0, Days = 14, FirstCampId = null };

        var cut = Render();

        cut.WaitForAssertion(() => Assert.That(cut.FindAll("a[data-dashboard-link]"), Has.Count.EqualTo(tiles)));
        var grid = cut.Find("[data-dashboard-tiles]");
        Assert.Multiple(() =>
        {
            Assert.That(grid.GetAttribute("data-dashboard-tiles"), Is.EqualTo(tiles.ToString(System.Globalization.CultureInfo.InvariantCulture)));
            Assert.That(grid.ClassList, Does.Contain(columns));
            var spans = cut.FindAll("a[data-dashboard-link]").Select(a => a.ClassList.FirstOrDefault(c => c.StartsWith("xl:col-span-", StringComparison.Ordinal)));
            Assert.That(spans, Is.EqualTo(tiles switch
            {
                5 => new[] { "xl:col-span-2", "xl:col-span-2", "xl:col-span-2", "xl:col-span-3", "xl:col-span-3" },
                6 => Enumerable.Repeat<string?>("xl:col-span-2", 6),
                _ => Enumerable.Repeat<string?>(null, tiles),
            }));
        });
    }

    [Test]
    public void TheReadinessTile_IsNotShown_WhenEverythingIsReady()
    {
        _apiClient.SoonResult = new ReadinessSoonResponse { EventCount = 0, NotReadyApplications = 0, Days = 14, FirstCampId = null };

        var cut = Render();

        cut.WaitForAssertion(() => Assert.That(cut.FindAll("a[data-dashboard-link]"), Has.Count.EqualTo(3)));
        Assert.That(cut.FindAll("a[data-dashboard-link='readiness']"), Is.Empty);
    }

    // The tile is a hint like the banner of the own SMTP server: a failed read leaves the dashboard as it was.
    [Test]
    public void TheReadinessTile_ThatCannotBeRead_LeavesTheOverviewAsItWas()
    {
        _apiClient.SoonException = new HttpRequestException("offline");

        var cut = Render();

        cut.WaitForAssertion(() => Assert.That(cut.FindAll("a[data-dashboard-link]"), Has.Count.EqualTo(3)));
        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("a[data-dashboard-link='readiness']"), Is.Empty);
            Assert.That(cut.FindAll("[data-error-state]"), Is.Empty);
        });
    }

    [Test]
    public void NoCamps_OnlyTheEmptyStateOffersCreatingACamp()
    {
        _apiClient.CampsResult = CreateCampsResponse();
        var cut = Render();

        Assert.That(cut.FindAll("[data-header-create-camp]"), Is.Empty);
        Assert.That(cut.FindAll("a").Count(a => a.GetAttribute("href") == "/organizer/camps/create"), Is.EqualTo(1));
    }

    [Test]
    public void WithCamps_HeaderOffersCreatingACamp()
    {
        _apiClient.CampsResult = CreateCampsResponse(CreateCamp("Test"));
        var cut = Render();

        Assert.That(cut.FindAll("[data-header-create-camp]"), Has.Count.EqualTo(1));
    }

    [Test]
    public void RegistrationToggle_Has44pxHitArea()
    {
        _apiClient.CampsResult = CreateCampsResponse(CreateCamp("Test"));
        var cut = Render();

        var toggle = cut.Find("[data-registration-toggle]");
        Assert.That(toggle.ClassList, Does.Contain("h-11"));
        Assert.That(toggle.ClassList, Does.Contain("min-w-11"));
    }

    [Test]
    // The instance is the organizer's own: the welcome names no product (phase 6, the words of the box).
    public void WelcomeText_NamesNoProduct()
    {
        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("Vítejte zpět</p>").And.Not.Contain("Vítejte zpět v"));
    }

    // D-092: the dashboard names the organizer's events after the types of his events (camps only → "tábor", one other
    // type → its name, a mix or an unknown context → "akce"), with the words in the right gender.
    [TestCase(new[] { EventType.Camp }, "Aktivní tábory", "Název tábora", "Zobrazit všechny tábory", "Vytvořit tábor")]
    [TestCase(new[] { EventType.Training }, "Aktivní soustředění", "Název soustředění", "Zobrazit všechna soustředění", "Vytvořit soustředění")]
    [TestCase(new[] { EventType.Camp, EventType.Other }, "Aktivní akce", "Název akce", "Zobrazit všechny akce", "Vytvořit akci")]
    public void NamesTheEventsAfterTheTypesOfTheOrganizersEvents(
        EventType[] types, string section, string tableHeader, string viewAll, string create)
    {
        _authState.SetState(new AuthState { OrganizerId = TestOrganizerId, EventTypes = types });
        _apiClient.CampsResult = CreateCampsResponse(CreateCamp("Test"));

        var cut = Render();

        var headers = cut.FindAll("th").Select(h => h.TextContent.Trim()).ToList();
        var texts = cut.FindAll("a").Select(a => a.TextContent.Trim()).ToList();
        Assert.Multiple(() =>
        {
            Assert.That(cut.Markup, Does.Contain(section));
            Assert.That(headers, Does.Contain(tableHeader));
            Assert.That(texts.Any(t => t.StartsWith(viewAll)), Is.True, viewAll);
            Assert.That(texts.Any(t => t.Contains(create)), Is.True, create);
        });
    }

    [TestCase(new[] { EventType.Training }, "Zatím nemáte žádná soustředění", "Vytvořte své první soustředění a začněte přijímat přihlášky.")]
    [TestCase(new[] { EventType.Camp, EventType.Training }, "Zatím nemáte žádné akce", "Vytvořte svou první akci a začněte přijímat přihlášky.")]
    public void EmptyState_NamesTheEventsAfterTheTypesOfTheOrganizersEvents(EventType[] types, string title, string description)
    {
        _authState.SetState(new AuthState { OrganizerId = TestOrganizerId, EventTypes = types });
        _apiClient.CampsResult = CreateCampsResponse();

        var cut = Render();

        Assert.That(cut.Markup, Does.Contain(title));
        Assert.That(cut.Markup, Does.Contain(description));
    }

    // Nothing known about the events (an older server sends no types) is "akce", never "tábory".
    [Test]
    public void WithoutTheTypes_NamesTheEventsAkce()
    {
        _authState.SetState(new AuthState { OrganizerId = TestOrganizerId, EventTypes = null });
        _apiClient.CampsResult = CreateCampsResponse();

        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("Zatím nemáte žádné akce"));
        Assert.That(cut.Markup, Does.Not.Contain("tábor"));
    }

    [Test]
    public void RendersTableHeaders()
    {
        _apiClient.CampsResult = CreateCampsResponse(CreateCamp("Test"));

        var cut = Render();

        var headers = cut.FindAll("th");
        var headerTexts = headers.Select(h => h.TextContent.Trim()).ToList();

        Assert.That(headerTexts, Does.Contain("Název tábora"));
        Assert.That(headerTexts, Does.Contain("Kapacita"));
        Assert.That(headerTexts, Does.Contain("Registrace"));
        Assert.That(headerTexts, Does.Contain("Akce"));
    }

    [Test]
    public void RendersProgressBar_ForCapacity()
    {
        var camp = CreateCamp("Test");
        camp.Capacity = 50;
        _apiClient.CampsResult = CreateCampsResponse(camp);

        var cut = Render();

        // ProgressBar shows "Value / Max" label
        Assert.That(cut.Markup, Does.Contain("0 / 50"));
    }

    [Test]
    public void RendersRegistrationToggle()
    {
        var camp = CreateCamp("Test");
        camp.IsRegistrationOpen = true;
        _apiClient.CampsResult = CreateCampsResponse(camp);

        var cut = Render();

        var toggles = cut.FindAll("button[aria-label='Vypnout registrace']");
        Assert.That(toggles.Count, Is.GreaterThan(0));
    }

    [Test]
    public void RendersToggle_Off_WhenRegistrationClosed()
    {
        var camp = CreateCamp("Test");
        camp.IsRegistrationOpen = false;
        _apiClient.CampsResult = CreateCampsResponse(camp);

        var cut = Render();

        var toggles = cut.FindAll("button[aria-label='Zapnout registrace']");
        Assert.That(toggles.Count, Is.GreaterThan(0));
    }

    [Test]
    public void RendersViewAllCampsLink()
    {
        _apiClient.CampsResult = CreateCampsResponse(CreateCamp("Test"));

        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("Zobrazit všechny tábory"));
    }

    [Test]
    public void ViewAllCampsLink_HasCorrectHref()
    {
        _apiClient.CampsResult = CreateCampsResponse(CreateCamp("Test"));

        var cut = Render();

        var link = cut.FindAll("a").FirstOrDefault(a => a.TextContent.Contains("Zobrazit všechny tábory"));
        Assert.That(link, Is.Not.Null);
        Assert.That(link!.GetAttribute("href"), Does.Contain("/organizer/camps"));
    }

    // ============================================================
    // TOGGLE REGISTRATION
    // ============================================================

    [Test]
    public void ToggleRegistration_CallsApi()
    {
        var campId = Guid.NewGuid();
        var camp = CreateCamp("Test", id: campId);
        camp.IsRegistrationOpen = true;
        _apiClient.CampsResult = CreateCampsResponse(camp);
        _apiClient.ToggleRegistrationResult = new ToggleRegistrationResponse
        {
            CampId = campId,
            IsRegistrationOpen = false
        };

        var cut = Render();
        var toggle = cut.Find("button[aria-label='Vypnout registrace']");
        toggle.Click();

        Assert.That(_apiClient.LastToggleCampId, Is.EqualTo(campId));
    }

    [Test]
    public void ToggleRegistration_SendsOppositeValue()
    {
        var camp = CreateCamp("Test");
        camp.IsRegistrationOpen = true;
        _apiClient.CampsResult = CreateCampsResponse(camp);
        _apiClient.ToggleRegistrationResult = new ToggleRegistrationResponse
        {
            CampId = camp.Id,
            IsRegistrationOpen = false
        };

        var cut = Render();
        var toggle = cut.Find("button[aria-label='Vypnout registrace']");
        toggle.Click();

        Assert.That(_apiClient.LastToggleRequest!.IsOpen, Is.False);
    }

    [Test]
    public void ToggleRegistration_ShowsSuccessToast_WhenTurnedOff()
    {
        var camp = CreateCamp("Test");
        camp.IsRegistrationOpen = true;
        _apiClient.CampsResult = CreateCampsResponse(camp);
        _apiClient.ToggleRegistrationResult = new ToggleRegistrationResponse
        {
            CampId = camp.Id,
            IsRegistrationOpen = false
        };

        var cut = Render();
        var toggle = cut.Find("button[aria-label='Vypnout registrace']");
        toggle.Click();

        Assert.That(_notificationService.LastSuccessMessage, Is.EqualTo("Registrace vypnuta"));
    }

    [Test]
    public void ToggleRegistration_ShowsSuccessToast_WhenTurnedOn()
    {
        var camp = CreateCamp("Test");
        camp.IsRegistrationOpen = false;
        _apiClient.CampsResult = CreateCampsResponse(camp);
        _apiClient.ToggleRegistrationResult = new ToggleRegistrationResponse
        {
            CampId = camp.Id,
            IsRegistrationOpen = true
        };

        var cut = Render();
        var toggle = cut.Find("button[aria-label='Zapnout registrace']");
        toggle.Click();

        Assert.That(_notificationService.LastSuccessMessage, Is.EqualTo("Registrace zapnuta"));
    }

    [Test]
    public void ToggleRegistration_ShowsErrorToast_OnFailure()
    {
        var camp = CreateCamp("Test");
        camp.IsRegistrationOpen = true;
        _apiClient.CampsResult = CreateCampsResponse(camp);
        _apiClient.ToggleRegistrationException = new InvalidOperationException("fail");

        var cut = Render();
        var toggle = cut.Find("button[aria-label='Vypnout registrace']");
        toggle.Click();

        Assert.That(_notificationService.LastErrorMessage, Is.EqualTo("Nastala neočekávaná chyba. Zkuste to prosím znovu."));
    }

    [Test]
    public void ToggleRegistration_ShowsConnectionError_OnHttpRequestException()
    {
        var camp = CreateCamp("Test");
        camp.IsRegistrationOpen = true;
        _apiClient.CampsResult = CreateCampsResponse(camp);
        _apiClient.ToggleRegistrationException = new HttpRequestException("Connection refused");

        var cut = Render();
        var toggle = cut.Find("button[aria-label='Vypnout registrace']");
        toggle.Click();

        Assert.That(_notificationService.LastErrorMessage, Is.EqualTo("Nepodařilo se připojit k serveru."));
    }

    [Test]
    public void ToggleRegistration_ShowsApiErrorMessage_OnApiException()
    {
        var camp = CreateCamp("Test");
        camp.IsRegistrationOpen = false;
        _apiClient.CampsResult = CreateCampsResponse(camp);
        _apiClient.ToggleRegistrationException = new ApiException<ProblemDetails>(
            "Bad Request", 400,
            string.Empty,
            new Dictionary<string, IEnumerable<string>>(),
            new ProblemDetails { Status = 400, Detail = "Přihlašování nelze otevřít bez úhrady poplatku za ročník." },
            null!);

        var cut = Render();
        var toggle = cut.Find("button[aria-label='Zapnout registrace']");
        toggle.Click();

        Assert.That(_notificationService.LastErrorMessage,
            Is.EqualTo("Přihlašování nelze otevřít bez úhrady poplatku za ročník."));
    }

    // ============================================================
    // EMPTY STATE
    // ============================================================

    [Test]
    public void ShowsEmptyState_WhenNoCamps()
    {
        _apiClient.CampsResult = new PaginatedResponseOfCampListItemResponse
        {
            Items = new List<CampListItemResponse>(),
            TotalCount = 0,
            Page = 1,
            PageSize = 5
        };

        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("Zatím nemáte žádné tábory"));
        Assert.That(cut.Markup, Does.Contain("Vytvořte svůj první tábor a začněte přijímat přihlášky."));
    }

    [Test]
    public void EmptyState_ShowsCreateCampAction()
    {
        _apiClient.CampsResult = new PaginatedResponseOfCampListItemResponse
        {
            Items = new List<CampListItemResponse>(),
            TotalCount = 0,
            Page = 1,
            PageSize = 5
        };

        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("Vytvořit tábor"));
        Assert.That(cut.Markup, Does.Contain("/organizer/camps/create"));
    }

    [Test]
    public void DoesNotShowViewAllLink_WhenNoCamps()
    {
        _apiClient.CampsResult = new PaginatedResponseOfCampListItemResponse
        {
            Items = new List<CampListItemResponse>(),
            TotalCount = 0,
            Page = 1,
            PageSize = 5
        };

        var cut = Render();

        Assert.That(cut.Markup, Does.Not.Contain("Zobrazit všechny tábory"));
    }

    // ============================================================
    // LOADING STATE
    // ============================================================

    [Test]
    public void ShowsLoadingSkeletons_WhenLoading()
    {
        _apiClient.DashboardGate = new TaskCompletionSource();

        var cut = Render();

        Assert.That(cut.FindAll("[role='status'][aria-label='Načítání']"), Is.Not.Empty);
    }

    [Test]
    public void DoesNotShowStatCards_WhenLoading()
    {
        _apiClient.DashboardGate = new TaskCompletionSource();

        var cut = Render();

        Assert.That(cut.FindComponents<Tabormat.Frontend.Components.Data.StatCard>(), Is.Empty);
    }

    // ============================================================
    // ERROR HANDLING
    // ============================================================

    private static IEnumerable<TestCaseData> LoadErrors()
    {
        yield return new TestCaseData(
                new ApiException("Server Error", 500, "", new Dictionary<string, IEnumerable<string>>(), null!),
                "Nepodařilo se načíst data dashboardu.")
            .SetArgDisplayNames("ApiException without body");
        yield return new TestCaseData(
                new ApiException<ProblemDetails>("Not Found", 404, "", new Dictionary<string, IEnumerable<string>>(),
                    new ProblemDetails { Detail = "Pořadatel nenalezen." }, null!),
                "Pořadatel nenalezen.")
            .SetArgDisplayNames("ProblemDetails detail");
        yield return new TestCaseData(new HttpRequestException("Connection refused"), "Nepodařilo se připojit k serveru.")
            .SetArgDisplayNames("network error");
        yield return new TestCaseData(new InvalidOperationException("Unknown"), "Nastala neočekávaná chyba. Zkuste to prosím znovu.")
            .SetArgDisplayNames("unexpected exception");
    }

    // Any load failure shows its reason in an alert instead of the content.
    [TestCaseSource(nameof(LoadErrors))]
    public void LoadFailure_ShowsTheReasonInAnAlertInsteadOfTheContent(Exception error, string expectedMessage)
    {
        _apiClient.DashboardException = error;

        var cut = Render();

        Assert.That(cut.Find("[role='alert']").TextContent, Does.Contain(expectedMessage));
        Assert.That(cut.FindComponents<Tabormat.Frontend.Components.Data.StatCard>(), Is.Empty);
    }

    // ============================================================
    // ROW CLICK NAVIGATION
    // ============================================================

    [Test]
    public void ClickingCampRow_NavigatesToCampDetail()
    {
        var campId = Guid.NewGuid();
        var camp = CreateCamp("Test", id: campId);
        _apiClient.CampsResult = CreateCampsResponse(camp);

        var cut = Render();
        var nav = _ctx.Services.GetRequiredService<NavigationManager>();

        var row = cut.Find("tbody tr");
        row.Click();

        Assert.That(nav.Uri, Does.Contain($"/organizer/camps/{campId}"));
    }

    // Regression: the row was clickable only with the mouse (tr @onclick, no link): the detail was unreachable
    // from the keyboard. The primary cell is a link; the row click remains.
    [Test]
    public void CampRow_PrimaryCell_IsALinkToTheDetail()
    {
        var campId = Guid.NewGuid();
        _apiClient.CampsResult = CreateCampsResponse(CreateCamp("Test", id: campId));

        var cut = Render();

        var link = cut.Find("tbody tr a[data-row-link]");
        Assert.That(link.GetAttribute("href"), Is.EqualTo($"/organizer/camps/{campId}"));
        Assert.That(link.TextContent.Trim(), Is.EqualTo("Test"));
    }

    // ============================================================
    // DEFERRED AUTH STATE (TASK-003 FIX)
    // ============================================================

    [Test]
    public void DoesNotCallApi_WhenOrganizerIdIsNull()
    {
        var authState = new FakeState<AuthState>(new());
        authState.SetState(new AuthState { OrganizerId = null });
        _ctx.Services.AddSingleton<IState<AuthState>>(authState);

        Render();

        Assert.That(_apiClient.LastDashboardOrganizerId, Is.Null);
    }

    [Test]
    public void DoesNotCallApi_WhenOrganizerIdIsEmpty()
    {
        var authState = new FakeState<AuthState>(new());
        authState.SetState(new AuthState { OrganizerId = Guid.Empty });
        _ctx.Services.AddSingleton<IState<AuthState>>(authState);

        Render();

        Assert.That(_apiClient.LastDashboardOrganizerId, Is.Null);
    }

    [Test]
    public void LoadsData_WhenOrganizerIdBecomesAvailableViaStateChanged()
    {
        var authState = new FakeState<AuthState>(new());
        authState.SetState(new AuthState { OrganizerId = null });
        _ctx.Services.AddSingleton<IState<AuthState>>(authState);

        var cut = Render();

        // Initially no API call
        Assert.That(_apiClient.LastDashboardOrganizerId, Is.Null);

        // Simulate auth state becoming available (e.g., after login)
        authState.SetState(new AuthState { OrganizerId = TestOrganizerId });
        cut.WaitForState(() => cut.Markup.Contains("Nové přihlášky"), TimeSpan.FromSeconds(5));

        Assert.That(_apiClient.LastDashboardOrganizerId, Is.EqualTo(TestOrganizerId));
    }

    // ============================================================
    // PENDING APPLICATION COUNT
    // ============================================================

    [Test]
    public void CampWithPendingApplications_ShowsBadge()
    {
        var camp = CreateCamp("Camp with pending");
        camp.PendingApplicationCount = 3;
        _apiClient.CampsResult = CreateCampsResponse(camp);

        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("3 nové"));
    }

    [Test]
    public void CampWithOnePendingApplication_ShowsSingularBadge()
    {
        var camp = CreateCamp("Camp with one pending");
        camp.PendingApplicationCount = 1;
        _apiClient.CampsResult = CreateCampsResponse(camp);

        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("1 nová"));
        Assert.That(cut.Markup, Does.Not.Contain("1 nových"));
    }

    [Test]
    public void CampWithZeroPendingApplications_DoesNotShowBadge()
    {
        var camp = CreateCamp("Camp no pending");
        camp.PendingApplicationCount = 0;
        _apiClient.CampsResult = CreateCampsResponse(camp);

        var cut = Render();

        Assert.That(cut.Markup, Does.Not.Contain("nových"));
    }

    // ============================================================
    // GENDER BREAKDOWN
    // ============================================================

    [Test]
    public void GenderBreakdown_ShowsSegmentedBar_WhenDataAvailable()
    {
        var camp = CreateCamp("Test");
        camp.CurrentApplicationCount = 10;
        camp.GenderBreakdown = new GenderBreakdownResponse { MaleCount = 5, FemaleCount = 3, OtherCount = 2 };
        _apiClient.CampsResult = CreateCampsResponse(camp);

        var cut = Render();

        var segmented = cut.FindAll("[data-segmented='true']");
        Assert.That(segmented.Count, Is.GreaterThan(0));
    }

    [Test]
    public void GenderBreakdown_ShowsTextBreakdown()
    {
        var camp = CreateCamp("Test");
        camp.CurrentApplicationCount = 8;
        camp.GenderBreakdown = new GenderBreakdownResponse { MaleCount = 5, FemaleCount = 3, OtherCount = 0 };
        _apiClient.CampsResult = CreateCampsResponse(camp);

        var cut = Render();

        var genderText = cut.Find("[data-gender-breakdown]");
        Assert.That(genderText.TextContent, Does.Contain("5 chlapců"));
        Assert.That(genderText.TextContent, Does.Contain("3 dívky"));
    }

    [Test]
    public void GenderBreakdown_HidesText_WhenNoBreakdown()
    {
        var camp = CreateCamp("Test");
        camp.GenderBreakdown = null;
        _apiClient.CampsResult = CreateCampsResponse(camp);

        var cut = Render();

        Assert.Throws<Bunit.ElementNotFoundException>(() => cut.Find("[data-gender-breakdown]"));
    }

    [Test]
    public void GenderBreakdown_ShowsAllThreeGenders()
    {
        var camp = CreateCamp("Test");
        camp.CurrentApplicationCount = 10;
        camp.GenderBreakdown = new GenderBreakdownResponse { MaleCount = 4, FemaleCount = 3, OtherCount = 3 };
        _apiClient.CampsResult = CreateCampsResponse(camp);

        var cut = Render();

        var genderText = cut.Find("[data-gender-breakdown]");
        Assert.That(genderText.TextContent, Does.Contain("4 chlapci"));
        Assert.That(genderText.TextContent, Does.Contain("3 dívky"));
        Assert.That(genderText.TextContent, Does.Contain("3 jiné"));
    }

    // ============================================================
    // HELPERS
    // ============================================================

    private static CampListItemResponse CreateCamp(
        string name = "Test tábor",
        Guid? id = null,
        DateTime? startDate = null,
        DateTime? endDate = null)
    {
        return new CampListItemResponse
        {
            Id = id ?? Guid.NewGuid(),
            Name = name,
            StartDate = startDate ?? new DateTime(2024, 7, 1),
            EndDate = endDate ?? new DateTime(2024, 7, 14),
            Capacity = 30,
            IsRegistrationOpen = true,
            Price = 4500,
            Currency = "CZK",
            Location = "Praha"
        };
    }

    private static PaginatedResponseOfCampListItemResponse CreateCampsResponse(
        params CampListItemResponse[] camps)
    {
        return new PaginatedResponseOfCampListItemResponse
        {
            Items = camps.ToList(),
            TotalCount = camps.Length,
            Page = 1,
            PageSize = 5
        };
    }

    // ============================================================
    // FAKES
    // ============================================================

    private class FakeApiClient : FakeTabormatApiClientBase
    {
        /// <summary>The state of the update the banner reads: by default no newer version.</summary>
        public UpdateStatusResponse UpdateStatus { get; set; } = new(true, "1.2.0", "1.2.0", false, null, null, HostingTarget.Docker, false);

        public override Task<UpdateStatusResponse> GetUpdateStatusAsync(CancellationToken cancellationToken = default) => Task.FromResult(UpdateStatus);

        public DashboardResponse DashboardResult { get; set; } = new()
        {
            TotalCamps = 3,
            ActiveCamps = 2,
            TotalApplications = 15,
            PendingApplications = 5,
            PendingDocuments = 3,
            UnpaidInvoices = 2
        };
        public Exception? DashboardException { get; set; }
        /// <summary>When set, the call completes only together with this task (the page keeps loading).</summary>
        public TaskCompletionSource? DashboardGate { get; set; }
        public Guid? LastDashboardOrganizerId { get; private set; }

        public PaginatedResponseOfCampListItemResponse CampsResult { get; set; } = new()
        {
            Items = new List<CampListItemResponse>(),
            TotalCount = 0,
            Page = 1,
            PageSize = 5
        };
        public Exception? CampsException { get; set; }
        public Guid? LastCampsOrganizerId { get; private set; }
        public int? LastCampsPageSize { get; private set; }

        /// <summary>The mail settings the banner about the own SMTP server reads (D-097); by default there is no own server, so the instance sends.</summary>
        public MailSettingsResponse MailSettingsResult { get; set; } = new() { OwnSmtpAvailable = true };
        public Exception? MailSettingsException { get; set; }
        public Guid? LastMailSettingsOrganizerId { get; private set; }

        public override Task<MailSettingsResponse> GetOrganizerMailSettingsAsync(Guid organizerId, CancellationToken ct = default)
        {
            LastMailSettingsOrganizerId = organizerId;
            if (MailSettingsException != null) throw MailSettingsException;
            return Task.FromResult(MailSettingsResult);
        }

        /// <summary>What the tile of the readiness of the events of the next days reads (D-124); by default there is nothing left to do and the tile is not shown.</summary>
        public ReadinessSoonResponse SoonResult { get; set; } = new() { EventCount = 0, NotReadyApplications = 0, Days = 14 };
        public Exception? SoonException { get; set; }
        public Guid? LastSoonOrganizerId { get; private set; }

        public override Task<ReadinessSoonResponse> GetReadinessSoonAsync(Guid organizerId, CancellationToken ct = default)
        {
            LastSoonOrganizerId = organizerId;
            if (SoonException != null) throw SoonException;
            return Task.FromResult(SoonResult);
        }

        public ToggleRegistrationResponse? ToggleRegistrationResult { get; set; }
        public Exception? ToggleRegistrationException { get; set; }
        public Guid? LastToggleCampId { get; private set; }
        public ToggleRegistrationRequest? LastToggleRequest { get; private set; }

        public override async Task<DashboardResponse> GetOrganizerDashboardAsync(Guid organizerId, CancellationToken ct = default)
        {
            LastDashboardOrganizerId = organizerId;
            if (DashboardGate != null) await DashboardGate.Task.WaitAsync(ct);
            if (DashboardException != null) throw DashboardException;
            return DashboardResult;
        }

        public override Task<PaginatedResponseOfCampListItemResponse> GetOrganizerCampsAsync(Guid organizerId, int? page = null, int? pageSize = null, string? sortBy = null, CancellationToken ct = default)
        {
            LastCampsOrganizerId = organizerId;
            LastCampsPageSize = pageSize;
            if (CampsException != null) throw CampsException;
            return Task.FromResult(CampsResult);
        }

        /// <summary>The server's readiness the checklist reads (B-095); by default nothing is met.</summary>
        public RegistrationReadinessResponse ReadinessResult { get; set; } = Readiness(policy: false);
        public Exception? ReadinessException { get; set; }
        public int ReadinessCalls { get; private set; }
        /// <summary>The camp whose readiness was asked for; null = the readiness of a camp not created yet.</summary>
        public Guid? LastReadinessCampId { get; private set; }
        public Guid? LastNewCampReadinessOrganizerId { get; private set; }

        public override Task<RegistrationReadinessResponse> GetRegistrationReadinessAsync(Guid campId, CancellationToken ct = default)
        {
            ReadinessCalls++;
            LastReadinessCampId = campId;
            if (ReadinessException != null) throw ReadinessException;
            return Task.FromResult(ReadinessResult);
        }

        public override Task<RegistrationReadinessResponse> GetNewCampRegistrationReadinessAsync(Guid organizerId, CancellationToken ct = default)
        {
            ReadinessCalls++;
            LastNewCampReadinessOrganizerId = organizerId;
            if (ReadinessException != null) throw ReadinessException;
            return Task.FromResult(ReadinessResult);
        }

        public override Task<ToggleRegistrationResponse> ToggleRegistrationAsync(Guid campId, ToggleRegistrationRequest body, CancellationToken ct = default)
        {
            LastToggleCampId = campId;
            LastToggleRequest = body;
            if (ToggleRegistrationException != null) throw ToggleRegistrationException;
            return Task.FromResult(ToggleRegistrationResult ?? new ToggleRegistrationResponse { CampId = campId, IsRegistrationOpen = body.IsOpen });
        }
    }

    // ============================================================
    // SETUP CHECKLIST ("Začínáme") – UX review 2026-11
    // ============================================================

    private void NoRegistrationOpenYet(int totalCamps = 0)
    {
        _apiClient.DashboardResult = new DashboardResponse { TotalCamps = totalCamps, ActiveCamps = 0 };
    }

    private static RegistrationReadinessResponse Readiness(bool policy, bool? consentTexts = null) => new()
    {
        CanOpen = policy && (consentTexts ?? policy),
        Conditions =
        [
            new() { Condition = RegistrationCondition.PrivacyPolicy, IsMet = policy, Message = policy ? "Zásady ochrany osobních údajů jsou vyplněné." : "Vyplňte zásady ochrany osobních údajů, které rodiče odsouhlasí v přihlášce." },
            new() { Condition = RegistrationCondition.ConsentTexts, IsMet = consentTexts ?? policy, Message = "Vyplňte texty souhlasů." },
        ],
    };

    private static List<(string Key, bool Done)> Steps(IRenderedComponent<Dashboard> cut) =>
        cut.FindAll("[data-setup-step]").Select(li => (li.GetAttribute("data-setup-step")!, li.GetAttribute("data-done") == "true")).ToList();

    [Test]
    public void SetupChecklist_NewOrganizer_ListsTheStepsBeforeTheFirstApplication()
    {
        NoRegistrationOpenYet();
        _apiClient.CampsResult = CreateCampsResponse();

        var cut = Render();

        cut.WaitForAssertion(() => Assert.That(Steps(cut), Is.EqualTo(new[]
        {
            ("camp", false), ("privacy", false), ("consents", false), ("registration", false)
        })));
        Assert.That(cut.Find("[data-setup-progress]").TextContent, Is.EqualTo("0 ze 4 hotovo"));
        Assert.That(cut.Find("[data-setup-checklist]").TextContent, Does.Contain("4 kroky k první přihlášce od rodičů."));
        // There is no processing agreement and no subscription to arrange: the instance is the organizer's own.
        Assert.That(cut.FindAll("[data-setup-step='dpa'], [data-setup-step='subscription']"), Is.Empty);
        // Without a camp, the readiness of a camp not created yet (B-095).
        Assert.That(_apiClient.LastNewCampReadinessOrganizerId, Is.EqualTo(TestOrganizerId));
        Assert.That(_apiClient.LastReadinessCampId, Is.Null);
        // The checklist comes first: it is what a new organizer needs.
        Assert.That(cut.Find("h1").ParentElement!.NextElementSibling!.HasAttribute("data-setup-checklist"), Is.True);
    }

    [Test]
    public void SetupChecklist_DoneStepsAreTicked_TheNextOneIsThePrimaryAction()
    {
        NoRegistrationOpenYet(totalCamps: 1);
        var bobri = CreateCamp("Bobři");
        _apiClient.CampsResult = CreateCampsResponse(bobri);
        _apiClient.ReadinessResult = Readiness(policy: true);

        var cut = Render();

        cut.WaitForAssertion(() => Assert.That(Steps(cut), Is.EqualTo(new[]
        {
            ("camp", true), ("privacy", true), ("consents", true), ("registration", false)
        })));
        // With a camp, the readiness of the camp the last step opens (B-095); the server says what is missing.
        Assert.That(_apiClient.LastReadinessCampId, Is.EqualTo(bobri.Id));
        Assert.That(cut.Find("[data-setup-progress]").TextContent, Is.EqualTo("3 ze 4 hotovo"));
        var registration = cut.Find("[data-setup-step='registration'] a");
        Assert.That(registration.ClassList, Does.Contain("bg-primary"), "the next step is the one primary action");
        Assert.That(registration.GetAttribute("href"), Does.StartWith("/organizer/camps/"));
        Assert.That(cut.FindAll("[data-setup-step='camp'] a"), Is.Empty, "a done step has no action");
    }

    [Test]
    public void SetupChecklist_RegistrationOpenSomewhere_IsNotShownNorLoaded()
    {
        // The default dashboard has two camps with open registration.
        var cut = Render();

        cut.WaitForAssertion(() => Assert.That(cut.Markup, Does.Contain("Aktivní")));
        Assert.That(cut.FindAll("[data-setup-checklist]"), Is.Empty);
        Assert.That(_apiClient.ReadinessCalls, Is.Zero);
    }

    // Between seasons every registration may be closed; an organizer who has had applications is no newcomer.
    [Test]
    public void SetupChecklist_OrganizerWithApplications_AllRegistrationsClosed_IsNotShownNorLoaded()
    {
        _apiClient.DashboardResult = new DashboardResponse { TotalCamps = 3, ActiveCamps = 0, TotalApplications = 40 };

        var cut = Render();

        cut.WaitForAssertion(() => Assert.That(cut.Markup, Does.Contain("Nové přihlášky")));
        Assert.That(cut.FindAll("[data-setup-checklist]"), Is.Empty);
        Assert.That(_apiClient.ReadinessCalls, Is.Zero);
    }

    [Test]
    public void SetupChecklist_ChecksFail_DashboardStillWorks()
    {
        NoRegistrationOpenYet();
        _apiClient.ReadinessException = new HttpRequestException("down");

        var cut = Render();

        cut.WaitForAssertion(() => Assert.That(cut.Markup, Does.Contain("Nové přihlášky")));
        Assert.That(cut.FindAll("[data-setup-checklist]"), Is.Empty);
        Assert.That(cut.FindAll("[data-error-state]"), Is.Empty);
    }

    // B-095: the conditions are the server's: the step says what to do, and it is the first open one, so it is the primary action.
    [Test]
    public void SetupChecklist_PolicyMissing_SaysWhatToDo()
    {
        NoRegistrationOpenYet(totalCamps: 1);
        _apiClient.CampsResult = CreateCampsResponse(CreateCamp("Bobři"));
        _apiClient.ReadinessResult = Readiness(policy: false);

        var cut = Render();

        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[data-setup-step='privacy']"), Has.Count.EqualTo(1)));
        var privacy = cut.Find("[data-setup-step='privacy']");
        Assert.Multiple(() =>
        {
            Assert.That(privacy.GetAttribute("data-done"), Is.EqualTo("false"));
            Assert.That(privacy.QuerySelector("a")!.GetAttribute("href"), Is.EqualTo("/organizer/privacy-policy"));
            Assert.That(privacy.QuerySelector("a")!.ClassList, Does.Contain("bg-primary"), "the first open step is the primary action");
            Assert.That(privacy.TextContent, Does.Contain("žádné výchozí znění nedodává"), "no template to adjust");
        });
    }

    // The consent texts are a step of their own, linking to their card.
    [Test]
    public void SetupChecklist_ConsentTextsMissing_LinksToTheirCard()
    {
        NoRegistrationOpenYet(totalCamps: 1);
        _apiClient.CampsResult = CreateCampsResponse(CreateCamp("Bobři"));
        _apiClient.ReadinessResult = Readiness(policy: true, consentTexts: false);

        var cut = Render();

        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[data-setup-step='consents']"), Has.Count.EqualTo(1)));
        var consents = cut.Find("[data-setup-step='consents']");
        Assert.Multiple(() =>
        {
            Assert.That(consents.GetAttribute("data-done"), Is.EqualTo("false"));
            Assert.That(consents.QuerySelector("a")!.GetAttribute("href"), Is.EqualTo("/organizer/privacy-policy#consent-texts"));
            Assert.That(consents.QuerySelector("a")!.ClassList, Does.Contain("bg-primary"), "the first open step is the primary action");
        });
    }

    [Test]
    public void SetupChecklist_WithoutCamps_IsTheOnlyPlaceToCreateOne()
    {
        NoRegistrationOpenYet();
        _apiClient.CampsResult = CreateCampsResponse();

        var cut = Render();

        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[data-setup-checklist]"), Has.Count.EqualTo(1)));
        var creates = cut.FindAll("a").Where(a => a.GetAttribute("href") == "/organizer/camps/create").ToList();
        Assert.That(creates, Has.Count.EqualTo(1));
        Assert.That(creates[0].Closest("[data-setup-checklist]"), Is.Not.Null);
    }

    [Test]
    public void SetupChecklist_DisappearsOnceRegistrationIsOpened()
    {
        NoRegistrationOpenYet(totalCamps: 1);
        var camp = CreateCamp("Bobři");
        camp.IsRegistrationOpen = false;
        _apiClient.CampsResult = CreateCampsResponse(camp);

        var cut = Render();
        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[data-setup-checklist]"), Has.Count.EqualTo(1)));

        cut.Find("[data-registration-toggle]").Click();

        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[data-setup-checklist]"), Is.Empty));
    }

    [Test]
    public void PageHeading_MatchesTheOtherPages()
    {
        var cut = Render();

        Assert.That(cut.Find("h1").ClassList, Does.Contain("font-black").And.Contain("text-3xl"));
    }

    // ============================================================
    // OWN SMTP BANNER (D-097)
    // ============================================================

    private static MailSettingsResponse OwnSmtp(DateTime? verifiedAt, DateTime? failureAt = null, string? category = null) => new()
    {
        OwnSmtpAvailable = true,
        Host = "smtp.orlici.example",
        VerifiedAt = verifiedAt,
        LastFailureAt = failureAt,
        LastFailureCategory = category
    };

    [Test]
    public void OwnSmtpBanner_IsNotShown_WithoutAnOwnServerAndForAVerifiedOneWithoutFailure()
    {
        var cut = Render();
        cut.WaitForAssertion(() => Assert.That(_apiClient.LastMailSettingsOrganizerId, Is.EqualTo(TestOrganizerId)));
        Assert.That(cut.FindAll("[data-own-smtp-banner]"), Is.Empty, "no own server, the instance sends");

        _apiClient.MailSettingsResult = OwnSmtp(verifiedAt: DateTime.UtcNow);
        cut = Render();

        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[data-dashboard-link]"), Is.Not.Empty));
        Assert.That(cut.FindAll("[data-own-smtp-banner]"), Is.Empty, "a verified server without a failure says nothing");
    }

    [Test]
    public void OwnSmtpBanner_SaysThatAnUntestedServerIsNotUsed_AndLinksToTheSettings()
    {
        _apiClient.MailSettingsResult = OwnSmtp(verifiedAt: null);

        var cut = Render();

        var banner = cut.WaitForElement("[data-own-smtp-banner]");
        Assert.Multiple(() =>
        {
            Assert.That(banner.GetAttribute("data-own-smtp-banner"), Is.EqualTo("unverified"));
            Assert.That(banner.TextContent, Does.Contain("zatím není ověřený").And.Contain("server se nepoužívá"));
            Assert.That(banner.QuerySelector("a[data-own-smtp-banner-link]")!.GetAttribute("href"), Is.EqualTo("/organizer/mail-settings"));
        });
    }

    [Test]
    public void MailNotSetUpBanner_SaysTheEmailsWait_CountsThem_AndLinksToTheMailSettings()
    {
        _apiClient.MailSettingsResult = new MailSettingsResponse
        {
            OwnSmtpAvailable = true, MailNotConfigured = true, WaitingEmailCount = 2
        };

        var cut = Render();

        var banner = cut.WaitForElement("[data-own-smtp-banner]");
        Assert.Multiple(() =>
        {
            Assert.That(banner.GetAttribute("data-own-smtp-banner"), Is.EqualTo("notConfigured"));
            Assert.That(banner.QuerySelector("h2")!.TextContent, Is.EqualTo("Pošta není nastavená"));
            Assert.That(banner.TextContent, Does.Contain("Teď čeká 2 e-maily."));
            Assert.That(banner.QuerySelector("a[data-own-smtp-banner-link]")!.GetAttribute("href"), Is.EqualTo("/organizer/mail-settings"));
        });
    }

    [Test]
    public void OwnSmtpBanner_ExplainsTheLastFailureInCzech_FromTheCategoryOnly()
    {
        _apiClient.MailSettingsResult = OwnSmtp(verifiedAt: DateTime.UtcNow.AddDays(-1), failureAt: DateTime.UtcNow, category: "AuthenticationFailed");

        var cut = Render();

        var banner = cut.WaitForElement("[data-own-smtp-banner]");
        Assert.Multiple(() =>
        {
            Assert.That(banner.GetAttribute("data-own-smtp-banner"), Is.EqualTo("failure"));
            Assert.That(banner.TextContent, Does.Contain("Server odmítl přihlášení").And.Contain("Zkontrolujte uživatelské jméno a heslo"));
            Assert.That(banner.GetAttribute("role"), Is.Null, "a standing note of the page, not an event");
        });
    }

    [Test]
    public void OwnSmtpBanner_UnknownCategory_GetsTheGeneralText()
    {
        _apiClient.MailSettingsResult = OwnSmtp(verifiedAt: DateTime.UtcNow.AddDays(-1), failureAt: DateTime.UtcNow, category: "SomethingNewer");

        var cut = Render();

        Assert.That(cut.WaitForElement("[data-own-smtp-banner]").TextContent, Does.Contain("Odeslání přes váš server se nepovedlo"));
    }

    // The banner is a hint: the settings that cannot be loaded (a 403, a network error) must not take the overview down.
    [Test]
    public void OwnSmtpBanner_SettingsThatFailToLoad_LeaveTheOverviewAsItWas()
    {
        _apiClient.MailSettingsException = new HttpRequestException("offline");

        var cut = Render();

        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[data-dashboard-link]"), Has.Count.EqualTo(3)));
        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-own-smtp-banner]"), Is.Empty);
            Assert.That(cut.FindAll("[data-error-state]"), Is.Empty);
        });
    }

    // The admin who opens this page is sent to the administration by AdminReadOnlyGuard in AppShell (D-068):
    // AppShellTests.Admin_OnAnOrganizerProfilePage_GetsNoPage_AndIsSentToTheAdminOverview.
}
