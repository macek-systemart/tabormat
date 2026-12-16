using Bunit;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Pages.Parent;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared.DTOs;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.Pages.Parent;

// "Moje děti" (/parent/children): the parent's children collected from their applications (name, age at the camp,
// the camps with the application state). It used to only redirect to /parent/applications.
[TestFixture]
public class MyChildrenTests
{
    private BunitContext _ctx = null!;
    private FakeChildrenApiClient _apiClient = null!;

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _apiClient = new FakeChildrenApiClient();
        _ctx.Services.AddSingleton<ITabormatApiClient>(_apiClient);
        _ctx.Services.AddPlatformOfEvents();
    }

    [TearDown]
    public void TearDown() => _ctx.Dispose();

    private IRenderedComponent<MyChildren> Render() => _ctx.Render<MyChildren>();

    private void AddApplication(string firstName, string lastName, string campName, DateTime start, int? age,
        ApplicationStatus status = ApplicationStatus.Approved, DateTime? submittedAt = null, bool withChild = true)
    {
        var id = Guid.NewGuid();
        _apiClient.Details[id] = new ApplicationDetailResponse
        {
            ApplicationId = id,
            Status = status,
            SubmittedAt = submittedAt,
            Camp = new ApplicationDetailCampSummary { Id = Guid.NewGuid(), Name = campName, StartDate = start, EndDate = start.AddDays(13) },
            ChildSummary = withChild ? new ApplicationDetailChildSummary { FirstName = firstName, LastName = lastName, Age = age } : null
        };
        _apiClient.Applications.Add(new ParentApplicationListItemResponse
        {
            ApplicationId = id,
            CampName = campName,
            Status = status,
            SubmittedAt = submittedAt
        });
    }

    private static readonly DateTime Submitted = new(2026, 3, 1, 9, 0, 0, DateTimeKind.Utc);

    [Test]
    public void DoesNotRedirect_RendersPageHeading()
    {
        var cut = Render();

        var nav = _ctx.Services.GetRequiredService<NavigationManager>();
        Assert.That(nav.Uri, Is.EqualTo("http://localhost/"));
        Assert.That(cut.Find("h1").TextContent.Trim(), Is.EqualTo("Moje děti"));
    }

    [Test]
    public void GroupsApplicationsByChild_SortedByName()
    {
        // The same child typed differently in an older application; the card shows the name of the newest one.
        AddApplication("jan", "novák ", "Letní tábor", new DateTime(2026, 7, 1), 10, submittedAt: Submitted);
        AddApplication("Eva", "Nováková", "Příměstský tábor", new DateTime(2026, 8, 3), 8, submittedAt: Submitted);
        AddApplication("Jan", "Novák", "Zimní tábor", new DateTime(2027, 1, 2), 11, status: ApplicationStatus.New, submittedAt: Submitted);

        var cut = Render();

        var cards = cut.FindAll("[data-child-card]");
        Assert.That(cards.Select(c => c.QuerySelector("h2")!.TextContent.Trim()), Is.EqualTo(new[] { "Eva Nováková", "Jan Novák" }));
        Assert.That(cards[1].QuerySelector("[data-application-count]")!.TextContent.Trim(), Is.EqualTo("2 přihlášky"));
        Assert.That(cards[0].QuerySelector("[data-application-count]")!.TextContent.Trim(), Is.EqualTo("1 přihláška"));
        // Newest camp first.
        Assert.That(cards[1].QuerySelectorAll("[data-child-application] a").Select(a => a.TextContent.Trim()),
            Is.EqualTo(new[] { "Zimní tábor", "Letní tábor" }));
    }

    [Test]
    public void Application_ShowsCampLinkDatesAgeAndStatus()
    {
        AddApplication("Jan", "Novák", "Letní tábor", new DateTime(2026, 7, 1), 10, submittedAt: Submitted);
        var applicationId = _apiClient.Applications[0].ApplicationId;

        var cut = Render();

        var row = cut.Find("[data-child-application]");
        Assert.That(row.QuerySelector("a")!.GetAttribute("href"), Is.EqualTo($"/parent/applications/{applicationId}"));
        Assert.That(row.QuerySelector("[data-camp-term]")!.TextContent.Trim(), Is.EqualTo("01.07.2026 – 14.07.2026 · věk na začátku akce 10 let"));
        Assert.That(cut.FindComponent<Tabormat.Frontend.Components.Special.StatusPill>().Instance.ApplicationStatus,
            Is.EqualTo(Tabormat.Shared.Enums.ApplicationStatus.Approved));
    }

    [TestCase(1, "1 rok")]
    [TestCase(3, "3 roky")]
    [TestCase(5, "5 let")]
    public void Age_UsesCzechPlural(int age, string expected)
    {
        AddApplication("Jan", "Novák", "Letní tábor", new DateTime(2026, 7, 1), age, submittedAt: Submitted);

        var cut = Render();

        Assert.That(cut.Find("[data-camp-term]").TextContent.Trim(), Does.EndWith($"věk na začátku akce {expected}"));
    }

    [Test]
    public void WithoutADateOfBirth_TheTermStandsAlone()
    {
        AddApplication("Jan", "Novák", "Letní tábor", new DateTime(2026, 7, 1), age: null, submittedAt: Submitted);

        Assert.That(Render().Find("[data-camp-term]").TextContent.Trim(), Is.EqualTo("01.07.2026 – 14.07.2026"));
    }

    [Test]
    public void ApplicationLink_IsNamedAsTheApplicationNotTheCamp()
    {
        AddApplication("Jan", "Novák", "Letní tábor", new DateTime(2026, 7, 1), 10, submittedAt: Submitted);

        var cut = Render();

        var link = cut.Find("[data-child-application] a");
        Assert.That(link.GetAttribute("aria-label"), Is.EqualTo("Přihláška: Letní tábor"));
        Assert.That(link.TextContent, Does.Contain("Letní tábor"));
        Assert.That(link.ClassList, Does.Contain("min-h-11"));
    }

    [Test]
    public void UnsubmittedApplication_ShowsDraftBadge()
    {
        AddApplication("Jan", "Novák", "Letní tábor", new DateTime(2026, 7, 1), 10, status: ApplicationStatus.New, submittedAt: null);

        var cut = Render();

        Assert.That(cut.Find("[data-application-status]").TextContent.Trim(), Is.EqualTo("Neodeslaná"));
    }

    [Test]
    public void ApplicationWithoutChildData_IsSkipped_EmptyStateWhenNoChildIsKnown()
    {
        AddApplication("", "", "Letní tábor", new DateTime(2026, 7, 1), 0, status: ApplicationStatus.New, withChild: false);

        var cut = Render();

        Assert.That(cut.FindAll("[data-child-card]"), Is.Empty);
        Assert.That(cut.Markup, Does.Contain("Zatím tu nejsou žádné děti."));
    }

    [Test]
    public void NoApplications_ShowsEmptyStateWithCatalogLink()
    {
        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("Zatím tu nejsou žádné děti."));
        Assert.That(cut.Markup, Does.Contain("Děti se tu zobrazí, jakmile pro ně podáte přihlášku."));
        Assert.That(cut.FindAll("a").Any(a => a.GetAttribute("href") == "/parent/camps"), Is.True);
        Assert.That(_apiClient.DetailCalls, Is.Zero);
    }

    // D-092: the action of the empty state names the events of the catalog.
    [TestCase(new[] { EventType.Camp }, "Procházet tábory")]
    [TestCase(new[] { EventType.Training }, "Procházet soustředění")]
    [TestCase(new[] { EventType.Camp, EventType.Other }, "Procházet akce")]
    public void NoApplications_ActionNamesTheEventsOfTheCatalog(EventType[] catalog, string action)
    {
        _ctx.Services.AddPlatformOfEvents(catalog);

        var cut = Render();

        Assert.That(cut.FindAll("a").Any(a => a.TextContent.Contains(action)), Is.True, action);
    }

    [Test]
    public void LoadsEveryPageOfApplications()
    {
        for (var i = 0; i < 101; i++)
        {
            AddApplication("Jan", "Novák", $"Tábor {i:D3}", new DateTime(2026, 7, 1).AddDays(i), 10, submittedAt: Submitted);
        }

        var cut = Render();

        Assert.That(_apiClient.RequestedPages, Is.EqualTo(new[] { 1, 2 }));
        Assert.That(cut.Find("[data-application-count]").TextContent.Trim(), Is.EqualTo("101 přihlášek"));
    }

    [Test]
    public void LoadError_ShowsErrorState_RetryLoadsChildren()
    {
        _apiClient.ListException = new HttpRequestException("offline");
        var cut = Render();
        Assert.That(cut.Markup, Does.Contain("Nepodařilo se připojit k serveru."));

        _apiClient.ListException = null;
        AddApplication("Jan", "Novák", "Letní tábor", new DateTime(2026, 7, 1), 10, submittedAt: Submitted);
        cut.Find("[data-retry-button]").Click();

        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[data-child-card]"), Has.Count.EqualTo(1)));
    }

    [Test]
    public void DetailLoadError_ShowsErrorInsteadOfIncompleteList()
    {
        AddApplication("Jan", "Novák", "Letní tábor", new DateTime(2026, 7, 1), 10, submittedAt: Submitted);
        _apiClient.DetailException = new ApiException("Server error", 500, string.Empty, null!, null!);

        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("Nepodařilo se načíst děti."));
        Assert.That(cut.FindAll("[data-child-card]"), Is.Empty);
    }

    private sealed class FakeChildrenApiClient : FakeTabormatApiClientBase
    {
        public List<ParentApplicationListItemResponse> Applications { get; } = new();
        public Dictionary<Guid, ApplicationDetailResponse> Details { get; } = new();
        public Exception? ListException { get; set; }
        public Exception? DetailException { get; set; }
        public List<int> RequestedPages { get; } = new();
        public int DetailCalls { get; private set; }

        public override Task<PaginatedResponseOfParentApplicationListItemResponse> GetMyApplicationsAsync(string? status = null, Guid? campId = null,
            DateTimeOffset? submittedFrom = null, DateTimeOffset? submittedTo = null, int? page = null, int? pageSize = null,
            string? sortBy = null, CancellationToken ct = default)
        {
            if (ListException is not null) throw ListException;
            var p = page ?? 1;
            var size = pageSize ?? 10;
            RequestedPages.Add(p);
            return Task.FromResult(new PaginatedResponseOfParentApplicationListItemResponse
            {
                Items = Applications.Skip((p - 1) * size).Take(size).ToList(),
                Page = p,
                PageSize = size,
                TotalCount = Applications.Count
            });
        }

        public override Task<ApplicationDetailResponse> GetApplicationDetailAsync(Guid applicationId, CancellationToken ct = default)
        {
            DetailCalls++;
            if (DetailException is not null) throw DetailException;
            return Task.FromResult(Details[applicationId]);
        }
    }
}
