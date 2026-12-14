using Bunit;
using NUnit.Framework;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Pages.Organizer;
using Tabormat.Frontend.Store.ApplicationNavigation;
using Tabormat.Frontend.Store.Auth;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.Pages.Organizer.Overview;

/// <summary>
/// /organizer/applications (B-032): the organizer's applications across camps. Default New + Čeká na doplnění, the
/// filters in the query string (the dashboard tile opens ?status=New), rows linking to the application detail.
/// </summary>
[TestFixture]
public class ApplicationListTests : OverviewListTestBase
{
    private static readonly Guid OndrejId = Guid.NewGuid();

    private static OrganizerApplicationListItemResponse Ondrej() => new()
    {
        ApplicationId = OndrejId, CampId = SummerCampId, CampName = "Letní tábor Sázava", ChildFirstName = "Ondřej",
        ChildLastName = "Testový", Status = ApplicationStatus.PendingCompletion, SubmittedAt = new DateTime(2026, 5, 3, 22, 30, 0, DateTimeKind.Utc),
    };

    private IRenderedComponent<ApplicationList> Render(string query = "") => RenderAt<ApplicationList>("/organizer/applications" + query);

    [Test]
    public void Default_AsksForNewAndPendingCompletionOfAllCamps()
    {
        Render();

        Assert.That(_api.ApplicationRequests.Single(),
            Is.EqualTo(new ListRequest(OrganizerId, "New,PendingCompletion", null, 1, 50, null)));
    }

    [Test]
    public void QueryString_IsTheFilter()
    {
        var cut = Render($"?status=Approved&campId={AutumnCampId}&sort=camp&page=3");

        Assert.That(_api.ApplicationRequests.Single(),
            Is.EqualTo(new ListRequest(OrganizerId, "Approved", AutumnCampId, 3, 50, "camp")));
        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-overview-status-filter]").GetAttribute("value"), Is.EqualTo("Approved"));
            Assert.That(cut.Find("[data-overview-camp-filter]").GetAttribute("value"), Is.EqualTo(AutumnCampId.ToString()));
            Assert.That(cut.Find("[data-overview-sort]").GetAttribute("value"), Is.EqualTo("camp"));
            Assert.That(cut.FindAll("[data-overview-clear-filters]"), Has.Count.EqualTo(1));
        });
    }

    [TestCase("?status=all", null)]
    [TestCase("?status=New", "New")]
    [TestCase("?status=Bogus", "New,PendingCompletion")]
    [TestCase("?status=7", "New,PendingCompletion")]
    public void StatusQuery_MapsToTheApi(string query, string? expectedStatus)
    {
        Render(query);

        Assert.That(_api.ApplicationRequests.Single().Status, Is.EqualTo(expectedStatus));
    }

    [Test]
    public void Rows_ShowChildCampStatusAndDate_AndLinkToTheDetail()
    {
        _api.Applications = [Ondrej()];

        var cut = Render();

        var row = cut.Find($"tr[data-application-id='{OndrejId}']");
        var link = row.QuerySelector("[data-row-link]")!;
        Assert.Multiple(() =>
        {
            Assert.That(link.TextContent, Is.EqualTo("Ondřej Testový"));
            Assert.That(link.GetAttribute("href"), Is.EqualTo($"/organizer/camps/{SummerCampId}/participants/{OndrejId}"));
            Assert.That(row.QuerySelectorAll("[data-row-camp]").Select(c => c.TextContent.Trim()), Has.All.EqualTo("Letní tábor Sázava"));
            Assert.That(row.TextContent, Does.Contain("Čeká na doplnění"));
            Assert.That(row.TextContent, Does.Contain("04.05.2026"), "the submission date in Prague time, dd.MM.yyyy");
        });
    }

    // B-032: the detail's Previous / Next follow the rows of the page in their order, the link back keeps the filters.
    [Test]
    public void OpeningARow_HandsTheOrderToTheDetail()
    {
        var baraId = Guid.NewGuid();
        _api.Applications =
        [
            Ondrej(),
            new() { ApplicationId = baraId, CampId = AutumnCampId, CampName = "Podzimní soustředění", ChildFirstName = "Bára", Status = ApplicationStatus.New },
        ];
        var cut = Render("?status=all&sort=camp");

        cut.Find($"tr[data-application-id='{baraId}'] [data-row-link]").Click();

        var action = _dispatcher.OfType<SetApplicationNavigationAction>().Single();
        Assert.Multiple(() =>
        {
            Assert.That(action.Items, Is.EqualTo(new[]
            {
                new ApplicationNavigationItem(SummerCampId, OndrejId), new ApplicationNavigationItem(AutumnCampId, baraId),
            }));
            Assert.That(action.SourceLabel, Is.EqualTo("Přihlášky"));
            Assert.That(action.SourceUrl, Does.StartWith("/organizer/applications?"));
            Assert.That(action.SourceUrl, Does.Contain("status=all").And.Contain("sort=camp"));
        });
    }

    [Test]
    public void RowClick_OpensTheDetail()
    {
        _api.Applications = [Ondrej()];
        var cut = Render();

        cut.Find($"tr[data-application-id='{OndrejId}']").Click();

        Assert.That(CurrentAddress, Is.EqualTo($"/organizer/camps/{SummerCampId}/participants/{OndrejId}"));
        Assert.That(_dispatcher.OfType<SetApplicationNavigationAction>().Single().Items, Has.Count.EqualTo(1));
    }

    [Test]
    public void CampFilter_ListsTheOrganizersCampsByDate()
    {
        var cut = Render();

        var options = cut.FindAll("[data-overview-camp-filter] option").Select(o => o.TextContent).ToList();
        Assert.That(options, Is.EqualTo(new[] { "Tábor: Všechny", "Letní tábor Sázava", "Podzimní soustředění" }));
    }

    [Test]
    public void CampsThatFailToLoad_LeaveTheListAndAnEmptyCampFilter()
    {
        _api.CampsError = new HttpRequestException("down");
        _api.Applications = [Ondrej()];

        var cut = Render();

        Assert.That(cut.FindAll("[data-overview-camp-filter] option").Select(o => o.TextContent), Is.EqualTo(new[] { "Tábor: Všechny" }));
        Assert.That(cut.FindAll("tr[data-application-id]"), Has.Count.EqualTo(1));
    }

    [Test]
    public void ChangingAFilter_NavigatesToItsAddress_AndReloads()
    {
        var cut = Render("?page=2");

        cut.Find("[data-overview-status-filter]").Change("Approved");
        cut.WaitForAssertion(() => Assert.That(_api.ApplicationRequests, Has.Count.EqualTo(2)));
        Assert.That(CurrentAddress, Is.EqualTo("/organizer/applications?status=Approved"), "a new filter starts on the first page");

        cut.Find("[data-overview-camp-filter]").Change(SummerCampId.ToString());
        cut.WaitForAssertion(() => Assert.That(_api.ApplicationRequests, Has.Count.EqualTo(3)));
        Assert.That(_api.ApplicationRequests[^1], Is.EqualTo(new ListRequest(OrganizerId, "Approved", SummerCampId, 1, 50, null)));

        cut.Find("[data-overview-sort]").Change("submittedAt");
        cut.WaitForAssertion(() => Assert.That(_api.ApplicationRequests[^1].SortBy, Is.EqualTo("submittedAt")));
        Assert.That(CurrentAddress, Does.Contain("sort=submittedAt"));
    }

    [Test]
    public void ClearFilters_ReturnsToTheDefault()
    {
        var cut = Render($"?status=all&campId={SummerCampId}&sort=camp");

        cut.Find("[data-overview-clear-filters]").Click();

        cut.WaitForAssertion(() => Assert.That(_api.ApplicationRequests[^1],
            Is.EqualTo(new ListRequest(OrganizerId, "New,PendingCompletion", null, 1, 50, null))));
        Assert.That(CurrentAddress, Is.EqualTo("/organizer/applications"));
        Assert.That(cut.FindAll("[data-overview-clear-filters]"), Is.Empty);
    }

    // "Přihlášky" in the menu, opened on the tile's ?status=New list, shows the default list again.
    [Test]
    public void NavigationWithoutTheQuery_DropsTheFilter()
    {
        var cut = Render("?status=New");

        _navigation.NavigateTo("/organizer/applications");

        cut.WaitForAssertion(() => Assert.That(_api.ApplicationRequests[^1].Status, Is.EqualTo("New,PendingCompletion")));
    }

    [Test]
    public void Empty_SaysNothingWaits_OrNothingMatchesTheFilters()
    {
        var unfiltered = Render();
        Assert.That(unfiltered.Find("[data-overview-empty]").TextContent, Does.Contain("Nic nečeká na vyřízení"));

        _navigation.NavigateTo("/organizer/applications?status=Rejected");
        unfiltered.WaitForAssertion(() =>
            Assert.That(unfiltered.Find("[data-overview-empty]").TextContent, Does.Contain("Žádné přihlášky neodpovídají zadaným filtrům.")));
    }

    [Test]
    public void LoadFailure_ShowsTheErrorWithRetry()
    {
        _api.ListError = new ApiException("boom", 500, null!, null!, null!);

        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("Nepodařilo se načíst přihlášky."));
        _api.ListError = null;
        _api.Applications = [Ondrej()];
        cut.FindAll("button").First(b => b.TextContent.Contains("Zkusit znovu")).Click();
        cut.WaitForAssertion(() => Assert.That(cut.FindAll("tr[data-application-id]"), Has.Count.EqualTo(1)));
    }

    [Test]
    public void ManyPages_ShowThePagination_AndAPageNavigates()
    {
        _api.Applications = [Ondrej()];
        _api.TotalCount = 120;

        var cut = Render();

        cut.FindAll("nav button, button").First(b => b.TextContent.Trim() == "2").Click();
        cut.WaitForAssertion(() => Assert.That(_api.ApplicationRequests[^1].Page, Is.EqualTo(2)));
        Assert.That(CurrentAddress, Is.EqualTo("/organizer/applications?page=2"));
    }

    // A session restored after the page opened: the list loads once the organizer is known.
    [Test]
    public void UnknownOrganizer_LoadsOnceItIsKnown()
    {
        _auth.Value = new AuthState();

        var cut = Render();
        Assert.That(_api.ApplicationRequests, Is.Empty);

        _auth.SetState(new AuthState { OrganizerId = OrganizerId });

        cut.WaitForAssertion(() => Assert.That(_api.ApplicationRequests, Has.Count.EqualTo(1)));
    }
}
