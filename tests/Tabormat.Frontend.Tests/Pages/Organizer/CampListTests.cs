using Bunit;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Components.Ai;
using Tabormat.Frontend.Pages.Organizer;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Store.Auth;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;
using Fluxor;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web.Virtualization;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Tabormat.Frontend.Tests.TestDoubles;

namespace Tabormat.Frontend.Tests.Pages.Organizer;

[TestFixture]
public class CampListTests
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

        _authState = new FakeState<AuthState>(new());
        _authState.SetState(new AuthState { OrganizerId = TestOrganizerId, EventTypes = [EventType.Camp] });
        _ctx.Services.AddSingleton<IState<AuthState>>(_authState);
    }

    [TearDown]
    public void TearDown()
    {
        _ctx.Dispose();
    }

    private IRenderedComponent<CampList> Render()
    {
        return _ctx.Render<CampList>();
    }

    // ============================================================
    // RENDERING & STRUCTURE
    // ============================================================

    [Test]
    public void RendersPageHeading()
    {
        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("Tábory"));
    }

    [Test]
    public void RendersBreadcrumb()
    {
        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("Přehled"));
        var dashLink = cut.FindAll("a").FirstOrDefault(a => a.TextContent.Trim() == "Přehled");
        Assert.That(dashLink, Is.Not.Null);
        Assert.That(dashLink!.GetAttribute("href"), Does.Contain("/organizer/dashboard"));
    }

    [Test]
    public void RendersCreateCampButton()
    {
        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("Vytvořit nový tábor"));
    }

    [Test]
    public void CreateCampButton_LinksToCampCreate()
    {
        var cut = Render();

        var link = cut.FindAll("a").FirstOrDefault(a => a.TextContent.Contains("Vytvořit nový tábor"));
        Assert.That(link, Is.Not.Null);
        Assert.That(link!.GetAttribute("href"), Is.EqualTo("/organizer/camps/create"));
    }

    [Test]
    public void RendersSearchInput()
    {
        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("Hledat tábory podle názvu"));
    }

    [Test]
    public void RendersYearFilter()
    {
        _apiClient.CampsResult = CreateCampsResponse(
            CreateCamp("Camp 2024", startDate: new DateTime(2024, 7, 1), endDate: new DateTime(2024, 7, 14)),
            CreateCamp("Camp 2023", startDate: new DateTime(2023, 7, 1), endDate: new DateTime(2023, 7, 14))
        );

        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("Rok: Vše"));
        Assert.That(cut.Markup, Does.Contain("Rok: 2024"));
        Assert.That(cut.Markup, Does.Contain("Rok: 2023"));
    }

    [Test]
    public void RendersStatusFilter()
    {
        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("Stav: Vše"));
        Assert.That(cut.Markup, Does.Contain("Otevřená registrace"));
        Assert.That(cut.Markup, Does.Contain("Uzavřená registrace"));
    }

    [Test]
    public void RendersTableHeaders()
    {
        _apiClient.CampsResult = CreateCampsResponse(CreateCamp());

        var cut = Render();

        // No "Poplatek" column: the legacy per-camp service fee is no longer created, the column always showed "–".
        Assert.That(cut.FindAll("thead th").Select(th => th.TextContent.Trim()), Is.EqualTo(new[] { "Název", "Termín", "Kapacita", "Registrace", "Cena" }));
    }

    // ============================================================
    // API CALLS
    // ============================================================

    [Test]
    public void CallsCampsApi_WithOrganizerId()
    {
        Render();

        Assert.That(_apiClient.LastCampsOrganizerId, Is.EqualTo(TestOrganizerId));
    }

    [Test]
    public void CallsCampsApi_WithLargePageSize()
    {
        Render();

        Assert.That(_apiClient.LastCampsPageSize, Is.EqualTo(100));
    }

    // ============================================================
    // CAMP TABLE DATA
    // ============================================================

    [Test]
    public void DisplaysCampNames()
    {
        _apiClient.CampsResult = CreateCampsResponse(
            CreateCamp("Letní tábor"),
            CreateCamp("Zimní tábor")
        );

        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("Letní tábor"));
        Assert.That(cut.Markup, Does.Contain("Zimní tábor"));
    }

    // The camp table renders the current page through Virtualize.
    [Test]
    public void CampTable_RendersRowsThroughVirtualize()
    {
        _apiClient.CampsResult = CreateCampsResponse(
            CreateCamp("Letní tábor"),
            CreateCamp("Zimní tábor")
        );

        var cut = Render();

        var virtualize = cut.FindComponent<Virtualize<CampListItemResponse>>();
        Assert.That(virtualize.Instance.OverscanCount, Is.EqualTo(5));
        Assert.That(virtualize.Instance.Items!.Select(c => c.Name), Is.EqualTo(new[] { "Letní tábor", "Zimní tábor" }));
    }

    [Test]
    public void DisplaysCampLocation()
    {
        var camp = CreateCamp("Test");
        camp.Location = "Brno";
        _apiClient.CampsResult = CreateCampsResponse(camp);

        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("Brno"));
    }

    [Test]
    public void DisplaysCampDates_InCzechFormat()
    {
        var camp = CreateCamp("Test",
            startDate: new DateTime(2024, 7, 1),
            endDate: new DateTime(2024, 7, 14));
        _apiClient.CampsResult = CreateCampsResponse(camp);

        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("01.07.2024"));
        Assert.That(cut.Markup, Does.Contain("14.07.2024"));
    }

    [Test]
    public void DisplaysCampPrice_InCzechFormat()
    {
        var camp = CreateCamp("Test");
        camp.Price = 4500;
        camp.Currency = "CZK";
        _apiClient.CampsResult = CreateCampsResponse(camp);

        var cut = Render();

        // Czech format: 4 500 Kč (non-breaking space as the group separator), never the ISO code
        Assert.That(cut.Markup, Does.Contain("4\u00A0500\u00A0Kč"));
        Assert.That(cut.Markup, Does.Not.Contain("CZK"));
    }

    [Test]
    public void DisplaysCapacityInfo()
    {
        var camp = CreateCamp("Test");
        camp.Capacity = 50;
        camp.CurrentApplicationCount = 15;
        _apiClient.CampsResult = CreateCampsResponse(camp);

        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("15 přihlášek"));
        Assert.That(cut.Markup, Does.Contain("50 míst"));
        Assert.That(cut.Markup, Does.Not.Contain("kap."));
    }

    // Regression: „1 přihlášených“ – the count did not agree with its noun.
    [TestCase(1, "1 přihláška")]
    [TestCase(3, "3 přihlášky")]
    [TestCase(5, "5 přihlášek")]
    public void CapacityInfo_ApplicationCount_UsesTheCzechPluralForm(int count, string expected)
    {
        var camp = CreateCamp("Test");
        camp.Capacity = 50;
        camp.CurrentApplicationCount = count;
        _apiClient.CampsResult = CreateCampsResponse(camp);

        var cut = Render();

        Assert.That(cut.Markup, Does.Contain(expected));
        Assert.That(cut.Markup, Does.Not.Contain("přihlášených"));
    }

    // The legacy per-camp service fee is gone from the API (A9) and the list has no fee cell.
    [Test]
    public void LegacyServiceFeeOfTheCamp_IsNotShown()
    {
        var camp = CreateCamp("Test");
        _apiClient.CampsResult = CreateCampsResponse(camp);

        var cut = Render();

        Assert.That(cut.FindAll("[data-service-fee]"), Is.Empty);
        // Název, Termín, Kapacita, Registrace, Cena – no fee cell.
        Assert.That(cut.FindAll("tbody tr td"), Has.Count.EqualTo(5));
    }

    // ============================================================
    // SEARCH FILTER
    // ============================================================

    [Test]
    public void Search_FiltersCampsByName()
    {
        _apiClient.CampsResult = CreateCampsResponse(
            CreateCamp("Letní tábor"),
            CreateCamp("Zimní výlet")
        );

        var cut = Render();
        var input = cut.Find("input[type='text']");
        input.Input("Letní");

        Assert.That(cut.Markup, Does.Contain("Letní tábor"));
        Assert.That(cut.Markup, Does.Not.Contain("Zimní výlet"));
    }

    [Test]
    public void Search_CaseInsensitive()
    {
        _apiClient.CampsResult = CreateCampsResponse(
            CreateCamp("Letní tábor")
        );

        var cut = Render();
        var input = cut.Find("input[type='text']");
        input.Input("letní");

        Assert.That(cut.Markup, Does.Contain("Letní tábor"));
    }

    [Test]
    public void Search_ShowsFilteredEmptyState_WhenNoMatch()
    {
        _apiClient.CampsResult = CreateCampsResponse(CreateCamp("Letní tábor"));

        var cut = Render();
        var input = cut.Find("input[type='text']");
        input.Input("xyz");

        Assert.That(cut.Markup, Does.Contain("Žádné tábory neodpovídají zadaným filtrům."));
    }

    // ============================================================
    // YEAR FILTER
    // ============================================================

    [Test]
    public void YearFilter_FiltersCampsByYear()
    {
        _apiClient.CampsResult = CreateCampsResponse(
            CreateCamp("Camp 2024", startDate: new DateTime(2024, 7, 1), endDate: new DateTime(2024, 7, 14)),
            CreateCamp("Camp 2023", startDate: new DateTime(2023, 7, 1), endDate: new DateTime(2023, 7, 14))
        );

        var cut = Render();

        // Select year 2024
        var yearSelect = cut.FindAll("select").First(s => s.InnerHtml.Contains("Rok:"));
        yearSelect.Change("2024");

        Assert.That(cut.Markup, Does.Contain("Camp 2024"));
        Assert.That(cut.Markup, Does.Not.Contain("Camp 2023"));
    }

    [Test]
    public void YearFilter_ShowsAllWhenEmpty()
    {
        _apiClient.CampsResult = CreateCampsResponse(
            CreateCamp("Camp 2024", startDate: new DateTime(2024, 7, 1), endDate: new DateTime(2024, 7, 14)),
            CreateCamp("Camp 2023", startDate: new DateTime(2023, 7, 1), endDate: new DateTime(2023, 7, 14))
        );

        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("Camp 2024"));
        Assert.That(cut.Markup, Does.Contain("Camp 2023"));
    }

    [Test]
    public void YearFilter_YearsOrderedDescending()
    {
        _apiClient.CampsResult = CreateCampsResponse(
            CreateCamp("A", startDate: new DateTime(2022, 7, 1), endDate: new DateTime(2022, 7, 14)),
            CreateCamp("B", startDate: new DateTime(2024, 7, 1), endDate: new DateTime(2024, 7, 14)),
            CreateCamp("C", startDate: new DateTime(2023, 7, 1), endDate: new DateTime(2023, 7, 14))
        );

        var cut = Render();

        var yearSelect = cut.FindAll("select").First(s => s.InnerHtml.Contains("Rok:"));
        var options = yearSelect.QuerySelectorAll("option");

        // First option is "Rok: Vše", then 2024, 2023, 2022 (descending)
        Assert.That(options[1].TextContent, Does.Contain("2024"));
        Assert.That(options[2].TextContent, Does.Contain("2023"));
        Assert.That(options[3].TextContent, Does.Contain("2022"));
    }

    // ============================================================
    // STATUS FILTER
    // ============================================================

    [Test]
    public void StatusFilter_ShowsOpenOnly()
    {
        var openCamp = CreateCamp("Otevřený");
        openCamp.IsRegistrationOpen = true;
        var closedCamp = CreateCamp("Uzavřený");
        closedCamp.IsRegistrationOpen = false;
        _apiClient.CampsResult = CreateCampsResponse(openCamp, closedCamp);

        var cut = Render();

        var statusSelect = cut.FindAll("select").First(s => s.InnerHtml.Contains("Stav:"));
        statusSelect.Change("open");

        Assert.That(cut.Markup, Does.Contain("Otevřený"));
        Assert.That(cut.Markup, Does.Not.Contain("Uzavřený"));
    }

    [Test]
    public void StatusFilter_ShowsClosedOnly()
    {
        var openCamp = CreateCamp("Otevřený");
        openCamp.IsRegistrationOpen = true;
        var closedCamp = CreateCamp("Uzavřený");
        closedCamp.IsRegistrationOpen = false;
        _apiClient.CampsResult = CreateCampsResponse(openCamp, closedCamp);

        var cut = Render();

        var statusSelect = cut.FindAll("select").First(s => s.InnerHtml.Contains("Stav:"));
        statusSelect.Change("closed");

        Assert.That(cut.Markup, Does.Not.Contain("Otevřený"));
        Assert.That(cut.Markup, Does.Contain("Uzavřený"));
    }

    // ============================================================
    // CLEAR FILTERS
    // ============================================================

    [Test]
    public void ClearFilters_NotVisibleByDefault()
    {
        _apiClient.CampsResult = CreateCampsResponse(CreateCamp());

        var cut = Render();

        Assert.That(cut.Markup, Does.Not.Contain("filter_alt_off"));
    }

    [Test]
    public void ClearFilters_VisibleWhenFilterActive()
    {
        _apiClient.CampsResult = CreateCampsResponse(CreateCamp());

        var cut = Render();

        var statusSelect = cut.FindAll("select").First(s => s.InnerHtml.Contains("Stav:"));
        statusSelect.Change("open");

        Assert.That(cut.Markup, Does.Contain("filter_alt_off"));
    }

    [Test]
    public void ClearFilters_IconButtonHasAccessibleName()
    {
        _apiClient.CampsResult = CreateCampsResponse(CreateCamp());
        var cut = Render();

        cut.FindAll("select").First(s => s.InnerHtml.Contains("Stav:")).Change("open");

        var button = cut.FindAll("button").Single(b => b.InnerHtml.Contains("filter_alt_off"));
        Assert.That(button.GetAttribute("aria-label"), Is.EqualTo("Vymazat filtry"));
    }

    // Regression: a long name with whitespace-nowrap pushed Cena and Poplatek out of the card.
    [Test]
    public void NameCell_TakesTheRemainingWidthAndTruncates()
    {
        var camp = CreateCamp("Velmi dlouhý název letního tábora, který by jinak roztáhl celou tabulku");
        _apiClient.CampsResult = CreateCampsResponse(camp);
        var cut = Render();

        var cell = cut.Find("[data-camp-name-cell]");
        Assert.That(cell.ClassList, Does.Contain("max-w-0"));
        Assert.That(cell.ClassList, Does.Contain("w-full"));
        Assert.That(cell.QuerySelector("[data-row-link]")!.GetAttribute("title"), Is.EqualTo(camp.Name));
    }

    // Regression: on a phone only the name column was visible, without dates, occupancy or registration state.
    [Test]
    public void SmallScreens_ShowDatesOccupancyAndRegistrationUnderTheName()
    {
        var camp = CreateCamp("Bobři", startDate: new DateTime(2026, 7, 1), endDate: new DateTime(2026, 7, 14));
        camp.Capacity = 24;
        camp.CurrentApplicationCount = 3;
        camp.IsRegistrationOpen = false;
        _apiClient.CampsResult = CreateCampsResponse(camp);
        var cut = Render();

        var meta = cut.Find("[data-camp-mobile-meta]");
        Assert.That(meta.ClassList, Does.Contain("md:hidden"));
        Assert.That(meta.ClassList, Does.Contain("whitespace-normal"), "the row wraps instead of cutting off the registration state");
        var text = System.Text.RegularExpressions.Regex.Replace(meta.TextContent, @"\s+", " ").Trim();
        Assert.That(text, Is.EqualTo("01.07.2026 – 14.07.2026 · 3 / 24 míst · registrace uzavřena"));
    }

    // B-146: a one-day event (D-051) shows its day once in the term column and in the phone line, not „D – D“.
    [Test]
    public void OneDayEvent_ShowsItsDayOnce()
    {
        var camp = CreateCamp("Výlet", startDate: new DateTime(2027, 1, 14), endDate: new DateTime(2027, 1, 14));
        camp.Capacity = 24;
        camp.CurrentApplicationCount = 3;
        camp.IsRegistrationOpen = false;
        _apiClient.CampsResult = CreateCampsResponse(camp);

        var cut = Render();

        var meta = System.Text.RegularExpressions.Regex.Replace(cut.Find("[data-camp-mobile-meta]").TextContent, @"\s+", " ").Trim();
        Assert.That(meta, Is.EqualTo("14.01.2027 · 3 / 24 míst · registrace uzavřena"));
        var row = cut.Find("[data-camp-mobile-meta]").Closest("tr")!;
        Assert.That(row.TextContent, Does.Contain("14.01.2027"));
        Assert.That(row.TextContent, Does.Not.Contain("14.01.2027 –"));
    }

    // The status filter offered open / closed, but no row said which it was (only the phone line did).
    [Test]
    public void RegistrationColumn_ShowsTheStateOfEachCamp()
    {
        var open = CreateCamp("Otevřený");
        open.IsRegistrationOpen = true;
        var closed = CreateCamp("Zavřený");
        closed.IsRegistrationOpen = false;
        _apiClient.CampsResult = CreateCampsResponse(open, closed);

        var cut = Render();

        var cells = cut.FindAll("[data-camp-registration]");
        Assert.That(cells.Select(c => c.TextContent.Trim()), Is.EqualTo(new[] { "Otevřená", "Uzavřená" }));
        Assert.That(cells[0].ClassList, Does.Contain("md:table-cell"));
    }

    [Test]
    public void FreeEvent_PriceSaysZdarma()
    {
        var camp = CreateCamp("Den otevřených dveří");
        camp.Price = 0;
        _apiClient.CampsResult = CreateCampsResponse(camp);

        var cut = Render();

        Assert.That(cut.FindAll("tbody td").Last().TextContent.Trim(), Is.EqualTo("Zdarma"));
    }

    [Test]
    public void ClearFilters_ResetsAllFilters()
    {
        var camp2024 = CreateCamp("Camp 2024", startDate: new DateTime(2024, 7, 1), endDate: new DateTime(2024, 7, 14));
        camp2024.IsRegistrationOpen = true;
        var camp2023 = CreateCamp("Camp 2023", startDate: new DateTime(2023, 7, 1), endDate: new DateTime(2023, 7, 14));
        camp2023.IsRegistrationOpen = false;
        _apiClient.CampsResult = CreateCampsResponse(camp2024, camp2023);

        var cut = Render();

        // Apply year filter
        var yearSelect = cut.FindAll("select").First(s => s.InnerHtml.Contains("Rok:"));
        yearSelect.Change("2024");

        Assert.That(cut.Markup, Does.Not.Contain("Camp 2023"));

        // Clear
        var clearBtn = cut.Find("button[title='Vymazat filtry']");
        clearBtn.Click();

        Assert.That(cut.Markup, Does.Contain("Camp 2024"));
        Assert.That(cut.Markup, Does.Contain("Camp 2023"));
    }

    // ============================================================
    // PAGINATION
    // ============================================================

    [Test]
    public void ShowsPagination_WhenMoreThanOnePage()
    {
        var camps = Enumerable.Range(1, 105).Select(i => CreateCamp($"Camp {i}")).ToArray();
        _apiClient.CampsResult = CreateCampsResponse(camps);

        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("Zobrazeno"));
    }

    [Test]
    public void HidesPagination_WhenSinglePage()
    {
        _apiClient.CampsResult = CreateCampsResponse(CreateCamp("Solo"));

        var cut = Render();

        Assert.That(cut.Markup, Does.Not.Contain("Zobrazeno"));
    }

    [Test]
    public void Pagination_ShowsFirst100Camps()
    {
        var camps = Enumerable.Range(1, 105).Select(i => CreateCamp($"Tábor{i:D3}")).ToArray();
        _apiClient.CampsResult = CreateCampsResponse(camps);

        var cut = Render();

        // First 100 should be visible
        Assert.That(cut.Markup, Does.Contain("Tábor001"));
        Assert.That(cut.Markup, Does.Contain("Tábor100"));
        // 101st should not be
        Assert.That(cut.Markup, Does.Not.Contain("Tábor101"));
    }

    [Test]
    public void Pagination_NavigatesToNextPage()
    {
        var camps = Enumerable.Range(1, 105).Select(i => CreateCamp($"Tábor{i:D3}")).ToArray();
        _apiClient.CampsResult = CreateCampsResponse(camps);

        var cut = Render();

        // Click page 2
        var page2Btn = cut.FindAll("button[aria-label='Stránka 2']");
        Assert.That(page2Btn.Count, Is.GreaterThan(0));
        page2Btn[0].Click();

        Assert.That(cut.Markup, Does.Contain("Tábor101"));
        Assert.That(cut.Markup, Does.Not.Contain("Tábor001"));
    }

    [Test]
    public void Pagination_FilterResetsToPage1()
    {
        var camps = Enumerable.Range(1, 105).Select(i => CreateCamp($"Tábor{i:D3}")).ToArray();
        _apiClient.CampsResult = CreateCampsResponse(camps);

        var cut = Render();

        // Go to page 2
        cut.FindAll("button[aria-label='Stránka 2']")[0].Click();
        Assert.That(cut.Markup, Does.Contain("Tábor101"));

        // Apply search filter - should reset to page 1
        var input = cut.Find("input[type='text']");
        input.Input("Tábor001");

        Assert.That(cut.Markup, Does.Contain("Tábor001"));
    }

    // ============================================================
    // ROW CLICK NAVIGATION
    // ============================================================

    [TestCase(TeamRole.Leader, "organizer", true)]
    [TestCase(TeamRole.Viewer, "parent", false)]
    public void TeamMember_RowAndKeyboardLinkOpenTheAllowedDetail(TeamRole role, string area, bool canCreate)
    {
        _authState.SetState(_authState.Value with { TeamRole = role });
        var campId = Guid.NewGuid();
        _apiClient.CampsResult = CreateCampsResponse(CreateCamp("Test", id: campId));
        var cut = Render();

        Assert.That(cut.FindComponents<McpProposals>(), Is.Empty);
        Assert.That(cut.FindAll("a[href='/organizer/dashboard']"), Is.Empty);
        Assert.That(cut.FindAll("a[href='/organizer/camps/create']").Any(), Is.EqualTo(canCreate));
        Assert.That(cut.Find("[data-row-link]").GetAttribute("href"), Is.EqualTo($"/{area}/camps/{campId}"));
        cut.Find("tbody tr").Click();
        Assert.That(_ctx.Services.GetRequiredService<NavigationManager>().Uri, Does.EndWith($"/{area}/camps/{campId}"));
    }

    [Test]
    public void Viewer_EmptyListDoesNotOfferCreation()
    {
        _authState.SetState(_authState.Value with { TeamRole = TeamRole.Viewer });
        var cut = Render();
        Assert.That(cut.FindAll("a[href='/organizer/camps/create']"), Is.Empty);
        Assert.That(cut.Markup, Does.Not.Contain("Vytvořte"));
    }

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
    // EMPTY STATE
    // ============================================================

    [Test]
    public void ShowsEmptyState_WhenNoCamps()
    {
        _apiClient.CampsResult = CreateCampsResponse();

        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("Žádné tábory"));
        Assert.That(cut.Markup, Does.Contain("Zatím nemáte žádné tábory"));
    }

    [Test]
    public void EmptyState_ShowsCreateAction_WhenNoCamps()
    {
        _apiClient.CampsResult = CreateCampsResponse();

        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("Vytvořit tábor"));
    }

    // D-092: the page names the organizer's events after the types of his events (camps only → "tábor", one other type
    // → its name, a mix or an unknown context → "akce").
    [TestCase(new[] { EventType.Camp }, "Tábory", "Vytvořit nový tábor", "Hledat tábory podle názvu", "Žádné tábory")]
    [TestCase(new[] { EventType.Training }, "Soustředění", "Vytvořit nové soustředění", "Hledat soustředění podle názvu", "Žádná soustředění")]
    [TestCase(new[] { EventType.Camp, EventType.Training }, "Akce", "Vytvořit novou akci", "Hledat akce podle názvu", "Žádné akce")]
    [TestCase(new[] { EventType.Other }, "Akce", "Vytvořit novou akci", "Hledat akce podle názvu", "Žádné akce")]
    public void NamesTheEventsAfterTheTypesOfTheOrganizersEvents(
        EventType[] types, string heading, string createButton, string searchPlaceholder, string emptyTitle)
    {
        _authState.SetState(new AuthState { OrganizerId = TestOrganizerId, EventTypes = types });
        _apiClient.CampsResult = CreateCampsResponse();

        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("h1").TextContent.Trim(), Is.EqualTo(heading));
            Assert.That(cut.FindAll("a").Any(a => a.TextContent.Contains(createButton)), Is.True, createButton);
            Assert.That(cut.Markup, Does.Contain(searchPlaceholder));
            Assert.That(cut.Markup, Does.Contain(emptyTitle));
        });
    }

    // Nothing known about the events (an older server sends no types) is "akce", never "tábory".
    [Test]
    public void WithoutTheTypes_NamesTheEventsAkce()
    {
        _authState.SetState(new AuthState { OrganizerId = TestOrganizerId, EventTypes = null });

        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("h1").TextContent.Trim(), Is.EqualTo("Akce"));
            Assert.That(cut.Markup, Does.Contain("Vytvořit novou akci"));
        });
    }

    [Test]
    public void EmptyState_OfTrainings_SpeaksOfTrainings()
    {
        _authState.SetState(new AuthState { OrganizerId = TestOrganizerId, EventTypes = [EventType.Training] });
        _apiClient.CampsResult = CreateCampsResponse();

        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Markup, Does.Contain("Zatím nemáte žádná soustředění"));
            Assert.That(cut.Markup, Does.Contain("Vytvořte své první soustředění."));
            Assert.That(cut.Markup, Does.Not.Contain("tábor"));
        });
    }

    [Test]
    public void EmptyState_FilteredMessage_WhenFiltersActive()
    {
        _apiClient.CampsResult = CreateCampsResponse(CreateCamp("Letní tábor"));

        var cut = Render();

        var input = cut.Find("input[type='text']");
        input.Input("neexistuje");

        Assert.That(cut.Markup, Does.Contain("Žádné tábory neodpovídají zadaným filtrům."));
    }

    // ============================================================
    // LOADING STATE
    // ============================================================

    [Test]
    public void ShowsLoadingSkeletons_WhenLoading()
    {
        _apiClient.CampsGate = new TaskCompletionSource();

        var cut = Render();

        Assert.That(cut.FindAll("[role='status'][aria-label='Načítání']"), Is.Not.Empty);
    }

    [Test]
    public void DoesNotShowTable_WhenLoading()
    {
        _apiClient.CampsGate = new TaskCompletionSource();

        var cut = Render();

        Assert.That(cut.Markup, Does.Not.Contain("<table"));
    }

    // ============================================================
    // ERROR HANDLING
    // ============================================================

    private static IEnumerable<TestCaseData> LoadErrors()
    {
        yield return new TestCaseData(
                new ApiException("Server Error", 500, "", new Dictionary<string, IEnumerable<string>>(), null!),
                "Nepodařilo se načíst data.")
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
        _apiClient.CampsException = error;

        var cut = Render();

        Assert.That(cut.Find("[role='alert']").TextContent, Does.Contain(expectedMessage));
        Assert.That(cut.FindAll("table"), Is.Empty);
    }

    // ============================================================
    // COMBINED FILTERS
    // ============================================================

    [Test]
    public void CombinedFilters_SearchAndYear()
    {
        var camp1 = CreateCamp("Letní tábor 2024", startDate: new DateTime(2024, 7, 1), endDate: new DateTime(2024, 7, 14));
        var camp2 = CreateCamp("Letní tábor 2023", startDate: new DateTime(2023, 7, 1), endDate: new DateTime(2023, 7, 14));
        var camp3 = CreateCamp("Zimní výlet 2024", startDate: new DateTime(2024, 12, 1), endDate: new DateTime(2024, 12, 14));
        _apiClient.CampsResult = CreateCampsResponse(camp1, camp2, camp3);

        var cut = Render();

        // Filter by year 2024
        var yearSelect = cut.FindAll("select").First(s => s.InnerHtml.Contains("Rok:"));
        yearSelect.Change("2024");

        // And search for "Letní"
        var input = cut.Find("input[type='text']");
        input.Input("Letní");

        Assert.That(cut.Markup, Does.Contain("Letní tábor 2024"));
        Assert.That(cut.Markup, Does.Not.Contain("Letní tábor 2023"));
        Assert.That(cut.Markup, Does.Not.Contain("Zimní výlet 2024"));
    }

    [Test]
    public void CombinedFilters_SearchAndStatus()
    {
        var camp1 = CreateCamp("Letní tábor");
        camp1.IsRegistrationOpen = true;
        var camp2 = CreateCamp("Letní výlet");
        camp2.IsRegistrationOpen = false;
        var camp3 = CreateCamp("Zimní tábor");
        camp3.IsRegistrationOpen = true;
        _apiClient.CampsResult = CreateCampsResponse(camp1, camp2, camp3);

        var cut = Render();

        // Filter by open status
        var statusSelect = cut.FindAll("select").First(s => s.InnerHtml.Contains("Stav:"));
        statusSelect.Change("open");

        // And search for "Letní"
        var input = cut.Find("input[type='text']");
        input.Input("Letní");

        Assert.That(cut.Markup, Does.Contain("Letní tábor"));
        Assert.That(cut.Markup, Does.Not.Contain("Letní výlet"));
        Assert.That(cut.Markup, Does.Not.Contain("Zimní tábor"));
    }

    // ============================================================
    // PENDING APPLICATION COUNT
    // ============================================================

    [Test]
    public void CampWithPendingApplications_ShowsBadge()
    {
        var camp = CreateCamp("Camp with pending");
        camp.PendingApplicationCount = 5;
        _apiClient.CampsResult = CreateCampsResponse(camp);

        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("5 nových"));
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
    public void GenderBreakdown_FallsBackToSingleBar_WhenNoBreakdown()
    {
        var camp = CreateCamp("Test");
        camp.CurrentApplicationCount = 15;
        camp.GenderBreakdown = null;
        _apiClient.CampsResult = CreateCampsResponse(camp);

        var cut = Render();

        Assert.Throws<Bunit.ElementNotFoundException>(() => cut.Find("[data-segmented]"));
    }

    [Test]
    public void GenderBreakdown_OnlyMale_ShowsSingleGender()
    {
        var camp = CreateCamp("Test");
        camp.CurrentApplicationCount = 5;
        camp.GenderBreakdown = new GenderBreakdownResponse { MaleCount = 5, FemaleCount = 0, OtherCount = 0 };
        _apiClient.CampsResult = CreateCampsResponse(camp);

        var cut = Render();

        var genderText = cut.Find("[data-gender-breakdown]");
        Assert.That(genderText.TextContent, Does.Contain("5 chlapců"));
        Assert.That(genderText.TextContent, Does.Not.Contain("dív"));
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
            PageSize = 1000
        };
    }

    // ============================================================
    // FAKES
    // ============================================================

    private class FakeApiClient : FakeTabormatApiClientBase
    {
        public PaginatedResponseOfCampListItemResponse CampsResult { get; set; } = new()
        {
            Items = new List<CampListItemResponse>(),
            TotalCount = 0,
            Page = 1,
            PageSize = 1000
        };
        public Exception? CampsException { get; set; }
        /// <summary>When set, the call completes only together with this task (the page keeps loading).</summary>
        public TaskCompletionSource? CampsGate { get; set; }
        public Guid? LastCampsOrganizerId { get; private set; }
        public int? LastCampsPageSize { get; private set; }

        public override async Task<PaginatedResponseOfCampListItemResponse> GetOrganizerCampsAsync(Guid organizerId, int? page = null, int? pageSize = null, string? sortBy = null, CancellationToken ct = default)
        {
            LastCampsOrganizerId = organizerId;
            LastCampsPageSize = pageSize;
            if (CampsGate != null) await CampsGate.Task.WaitAsync(ct);
            if (CampsException != null) throw CampsException;
            return CampsResult;
        }
    }
}
