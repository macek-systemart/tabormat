using Bunit;
using NUnit.Framework;
using Tabormat.Frontend.Pages.Organizer;
using Tabormat.Frontend.Store.ApplicationNavigation;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.Pages.Organizer.Overview;

/// <summary>/organizer/documents (B-032): documents waiting for review across camps, opening the application's Dokumenty tab.</summary>
[TestFixture]
public class PendingDocumentListTests : OverviewListTestBase
{
    private static readonly Guid ApplicationId = Guid.NewGuid();
    private static readonly Guid DocumentId = Guid.NewGuid();

    private IRenderedComponent<PendingDocumentList> Render(string query = "") => RenderAt<PendingDocumentList>("/organizer/documents" + query);

    [Test]
    public void Default_AsksForAllCamps_LongestWaitingFirst()
    {
        Render();

        Assert.That(_api.DocumentRequests.Single(), Is.EqualTo(new ListRequest(OrganizerId, null, null, 1, 50, null)));
    }

    [Test]
    public void QueryString_IsTheFilter()
    {
        Render($"?campId={SummerCampId}&sort=uploadedAt_desc&page=2");

        Assert.That(_api.DocumentRequests.Single(), Is.EqualTo(new ListRequest(OrganizerId, null, SummerCampId, 2, 50, "uploadedAt_desc")));
    }

    [Test]
    public void Rows_ShowChildDocumentCampAndUpload_AndOpenTheDocumentsTab()
    {
        _api.Documents =
        [
            new()
            {
                DocumentId = DocumentId, ApplicationId = ApplicationId, CampId = SummerCampId, CampName = "Letní tábor Sázava",
                ChildFirstName = "Ondřej", ChildLastName = "Testový", DocumentName = "Potvrzení od lékaře",
                UploadedAt = new DateTime(2026, 5, 6, 7, 30, 0, DateTimeKind.Utc), ApplicationStatus = ApplicationStatus.New,
            },
        ];

        var cut = Render();

        var row = cut.Find($"tr[data-document-id='{DocumentId}']");
        var link = row.QuerySelector("[data-row-link]")!;
        Assert.Multiple(() =>
        {
            Assert.That(link.TextContent, Is.EqualTo("Ondřej Testový"));
            Assert.That(link.GetAttribute("href"), Is.EqualTo($"/organizer/camps/{SummerCampId}/participants/{ApplicationId}?tab=documents"));
            Assert.That(row.QuerySelector("[data-row-document]")!.TextContent, Does.Contain("Potvrzení od lékaře"));
            Assert.That(row.TextContent, Does.Contain("Letní tábor Sázava"));
            Assert.That(row.TextContent, Does.Contain("06.05.2026 09:30"), "uploaded in Prague time");
        });

        row.Click();
        Assert.That(CurrentAddress, Is.EqualTo($"/organizer/camps/{SummerCampId}/participants/{ApplicationId}?tab=documents"));
    }

    [Test]
    public void OpeningARow_HandsTheApplicationsToTheDetail_AsDocumentsList()
    {
        _api.Documents =
        [
            new() { DocumentId = DocumentId, ApplicationId = ApplicationId, CampId = SummerCampId, DocumentName = "Potvrzení" },
            new() { DocumentId = Guid.NewGuid(), ApplicationId = ApplicationId, CampId = SummerCampId, DocumentName = "Kartička" },
        ];
        var cut = Render();

        cut.Find($"tr[data-document-id='{DocumentId}'] [data-row-link]").Click();

        var action = _dispatcher.OfType<SetApplicationNavigationAction>().Single();
        Assert.That(action.Items, Is.EqualTo(new[] { new ApplicationNavigationItem(SummerCampId, ApplicationId), new ApplicationNavigationItem(SummerCampId, ApplicationId) }),
            "the reducer keeps each application once (ApplicationNavigationReducersTests)");
        Assert.That(action.SourceLabel, Is.EqualTo("Dokumenty ke kontrole"));
        Assert.That(action.SourceUrl, Is.EqualTo("/organizer/documents"));
    }

    // The trail is in the shell's header (AppShell breadcrumbs); the page has no second breadcrumb landmark.
    [Test]
    public void Heading_WithoutASecondBreadcrumb()
    {
        var cut = Render();

        Assert.That(cut.Find("h1").TextContent, Is.EqualTo("Dokumenty ke kontrole"));
        Assert.That(cut.FindAll("nav"), Is.Empty);
    }

    [Test]
    public void Empty_SaysEverythingIsReviewed()
    {
        var cut = Render();

        Assert.That(cut.Find("[data-overview-empty]").TextContent, Does.Contain("Všechny nahrané dokumenty jsou zkontrolované."));
    }

    [Test]
    public void LoadFailure_ShowsTheError()
    {
        _api.ListError = new HttpRequestException("down");

        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("Nepodařilo se připojit k serveru."));
    }
}
