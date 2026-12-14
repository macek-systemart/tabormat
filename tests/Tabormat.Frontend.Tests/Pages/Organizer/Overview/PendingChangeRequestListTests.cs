using Bunit;
using NUnit.Framework;
using Tabormat.Frontend.Pages.Organizer;
using Tabormat.Frontend.Store.ApplicationNavigation;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.Pages.Organizer.Overview;

/// <summary>/organizer/change-requests (D-144): the requests to correct a sent application that wait across events, opening the application.</summary>
[TestFixture]
public class PendingChangeRequestListTests : OverviewListTestBase
{
    private static readonly Guid ApplicationId = Guid.NewGuid();
    private static readonly Guid RequestId = Guid.NewGuid();

    private IRenderedComponent<PendingChangeRequestList> Render(string query = "") => RenderAt<PendingChangeRequestList>("/organizer/change-requests" + query);

    private static ChangeRequestResponse Request(Guid id) => new()
    {
        Id = id, ApplicationId = ApplicationId, CampId = SummerCampId, CampName = "Letní tábor Sázava", ChildName = "Ondřej Testový",
        Status = ChangeRequestStatus.Pending, CreatedAt = new DateTime(2026, 5, 6, 7, 30, 0, DateTimeKind.Utc),
        Fields =
        [
            new ChangeRequestFieldResponse { Key = "lastName", Label = "Příjmení", CurrentValue = "Testovy", RequestedValue = "Testový" },
            new ChangeRequestFieldResponse { Key = "birthNumber", Label = "Rodné číslo", ValuesHidden = true },
        ],
    };

    [Test]
    public void Default_AsksForAllCamps_AtTheOrganizer()
    {
        Render();

        Assert.That(_api.ChangeRequestRequests.Single(), Is.EqualTo(new ListRequest(OrganizerId, null, null, 1, 50, null)));
    }

    [Test]
    public void QueryString_IsTheFilter()
    {
        Render($"?campId={SummerCampId}&page=2");

        Assert.That(_api.ChangeRequestRequests.Single(), Is.EqualTo(new ListRequest(OrganizerId, null, SummerCampId, 2, 50, null)));
    }

    [Test]
    public void Rows_ShowChildFieldsCampAndTime_AndOpenTheApplication()
    {
        _api.ChangeRequests = [Request(RequestId)];

        var cut = Render();

        var row = cut.Find($"tr[data-change-request-id='{RequestId}']");
        var link = row.QuerySelector("[data-row-link]")!;
        Assert.Multiple(() =>
        {
            Assert.That(link.TextContent, Is.EqualTo("Ondřej Testový"));
            Assert.That(link.GetAttribute("href"), Is.EqualTo($"/organizer/camps/{SummerCampId}/participants/{ApplicationId}"));
            Assert.That(row.QuerySelector("[data-row-fields]")!.TextContent, Does.Contain("příjmení, rodné číslo"));
            Assert.That(row.TextContent, Does.Contain("Letní tábor Sázava"));
            Assert.That(row.TextContent, Does.Contain("06.05.2026 09:30"), "filed in Prague time");
            Assert.That(row.TextContent, Does.Not.Contain("Testovy"), "the values are decided in the application, not listed");
        });

        row.Click();
        Assert.That(CurrentAddress, Is.EqualTo($"/organizer/camps/{SummerCampId}/participants/{ApplicationId}"));
    }

    [Test]
    public void OpeningARow_HandsTheApplicationsToTheDetail_AsChangeRequestsList()
    {
        _api.ChangeRequests = [Request(RequestId), Request(Guid.NewGuid())];
        var cut = Render();

        cut.Find($"tr[data-change-request-id='{RequestId}'] [data-row-link]").Click();

        var action = _dispatcher.OfType<SetApplicationNavigationAction>().Single();
        Assert.That(action.SourceLabel, Is.EqualTo("Žádosti o opravu"));
        Assert.That(action.SourceUrl, Is.EqualTo("/organizer/change-requests"));
    }

    [Test]
    public void Heading_WithoutASecondBreadcrumb()
    {
        var cut = Render();

        Assert.That(cut.Find("h1").TextContent, Is.EqualTo("Žádosti o opravu"));
        Assert.That(cut.FindAll("nav"), Is.Empty);
    }

    [Test]
    public void Empty_SaysNothingWaits()
    {
        var cut = Render();

        Assert.That(cut.Find("[data-overview-empty]").TextContent, Does.Contain("Žádná žádost o opravu nečeká na vaše rozhodnutí."));
    }

    [Test]
    public void LoadFailure_ShowsTheError()
    {
        _api.ListError = new HttpRequestException("down");

        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("Nepodařilo se připojit k serveru."));
    }
}
