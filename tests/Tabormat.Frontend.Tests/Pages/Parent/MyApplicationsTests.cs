using Bunit;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Pages.Parent;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared.DTOs;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.Pages.Parent;

[TestFixture]
public class MyApplicationsTests
{
    private BunitContext _ctx = null!;
    private FakeParentApplicationsApiClient _apiClient = null!;

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _apiClient = new FakeParentApplicationsApiClient();
        _ctx.Services.AddSingleton<ITabormatApiClient>(_apiClient);
        _ctx.Services.AddPlatformOfEvents();
    }

    [TearDown]
    public void TearDown()
    {
        _ctx.Dispose();
    }

    private IRenderedComponent<MyApplications> Render()
    {
        return _ctx.Render<MyApplications>();
    }

    private static ParentApplicationListItemResponse CreateApplication(
        Guid? applicationId = null,
        Guid? campId = null,
        string campName = "Letní tábor",
        ApplicationStatus status = ApplicationStatus.New,
        DateTime? submittedAt = null)
    {
        return new ParentApplicationListItemResponse
        {
            ApplicationId = applicationId ?? Guid.NewGuid(),
            CampId = campId ?? Guid.NewGuid(),
            CampName = campName,
            Status = status,
            SubmittedAt = submittedAt,
            IsPaid = null,
            InvoiceStatus = null
        };
    }

    private static ApplicationDetailResponse CreateApplicationDetail(
        Guid applicationId,
        string? childFirstName = "Jan",
        string? childLastName = "Novák")
    {
        return new ApplicationDetailResponse
        {
            ApplicationId = applicationId,
            Status = ApplicationStatus.New,
            Camp = new ApplicationDetailCampSummary
            {
                Id = Guid.NewGuid(),
                Name = "Letní tábor",
                StartDate = new DateTime(2026, 7, 1),
                EndDate = new DateTime(2026, 7, 10)
            },
            ChildSummary = childFirstName is null && childLastName is null
                ? null
                : new ApplicationDetailChildSummary
                {
                    FirstName = childFirstName ?? string.Empty,
                    LastName = childLastName ?? string.Empty,
                    Age = 10
                }
        };
    }

    private static PaginatedResponseOfParentApplicationListItemResponse CreateResponse(
        int totalCount = 0,
        int page = 1,
        params ParentApplicationListItemResponse[] applications)
    {
        return new PaginatedResponseOfParentApplicationListItemResponse
        {
            Items = applications.ToList(),
            Page = page,
            PageSize = 10,
            TotalCount = totalCount == 0 ? applications.Length : totalCount
        };
    }

    [Test]
    public void NewReplies_OnlyOnSubmittedApplications_LinkStraightToMessagesOnDesktopAndMobile()
    {
        var auth = _ctx.AddAuthorization();
        auth.SetAuthorized("parent@example.com");
        auth.SetRoles("Parent");
        var sent = CreateApplication(submittedAt: new DateTime(2026, 3, 5));
        var draft = CreateApplication();
        _apiClient.ApplicationsGetResult = CreateResponse(2, 1, sent, draft);
        _apiClient.Unread = [new(sent.ApplicationId, 2), new(draft.ApplicationId, 1)];
        var cut = Render();
        var links = cut.FindAll("[data-parent-messages]");
        Assert.That(links, Has.Count.EqualTo(2));
        foreach (var link in links)
        {
            Assert.That(link.GetAttribute("href"), Is.EqualTo($"/parent/applications/{sent.ApplicationId}?tab=messages"));
            Assert.That(link.TextContent, Does.Contain("2 nové zprávy"));
        }
    }

    [Test]
    public void CallsApiOnInitWithDefaultPaging()
    {
        _apiClient.ApplicationsGetResult = CreateResponse();

        Render();

        Assert.That(_apiClient.ApplicationsGetCalled, Is.True);
        Assert.That(_apiClient.LastPage, Is.EqualTo(1));
        Assert.That(_apiClient.LastPageSize, Is.EqualTo(100));
        Assert.That(_apiClient.LastSortBy, Is.EqualTo("submittedAt"));
        Assert.That(_apiClient.LastStatus, Is.Null);
    }

    // L18 of the independent review of W7: the label of the list says how many items an application still lacks, that everything is done, and nothing where nothing was counted.
    [Test]
    public void EachApplicationSaysHowManyItemsAreMissing_OrThatEverythingIsDone_AndNothingWhereNothingWasCounted()
    {
        var lacking = CreateApplication(campName: "Chybí");
        lacking.ReadinessMissingCount = 2;
        var done = CreateApplication(campName: "Hotovo");
        done.ReadinessMissingCount = 0;
        var uncounted = CreateApplication(campName: "Bez počtu");
        _apiClient.ApplicationsGetResult = CreateResponse(3, 1, lacking, done, uncounted);

        var cut = Render();

        string BadgeOf(ParentApplicationListItemResponse application) =>
            cut.Find($"[data-application-row][data-application-id='{application.ApplicationId}'] [data-readiness-badge]").GetAttribute("data-readiness-badge")!;
        Assert.Multiple(() =>
        {
            Assert.That(BadgeOf(lacking), Is.EqualTo("missing"));
            Assert.That(cut.Find($"[data-application-row][data-application-id='{lacking.ApplicationId}'] [data-readiness-badge]").TextContent, Does.Contain("Chybí 2 položky"));
            Assert.That(BadgeOf(done), Is.EqualTo("done"));
            Assert.That(cut.Find($"[data-application-row][data-application-id='{done.ApplicationId}'] [data-readiness-badge]").TextContent, Does.Contain("Vše hotovo"));
            Assert.That(cut.FindAll($"[data-application-row][data-application-id='{uncounted.ApplicationId}'] [data-readiness-badge]"), Is.Empty, "a label never says \"Vše hotovo\" about what it did not count");
        });
    }

    // D-127 (B-432): a substitute reads his place in the line, never "Vše hotovo" or a count of what he lacks: the server counts nothing for him.
    [Test]
    public void ASubstitute_ShowsThePlaceInTheLine_AndNoReadinessLabel()
    {
        var substitute = CreateApplication(status: ApplicationStatus.Waitlisted);
        substitute.WaitlistPosition = 1;
        _apiClient.ApplicationsGetResult = CreateResponse(0, 1, substitute);
        _apiClient.DetailsByApplicationId[substitute.ApplicationId] = CreateApplicationDetail(substitute.ApplicationId);

        var cut = Render();

        var row = cut.Find($"[data-application-row][data-application-id='{substitute.ApplicationId}']");
        Assert.Multiple(() =>
        {
            Assert.That(row.TextContent, Does.Contain("Náhradník — pořadí 1"));
            Assert.That(row.QuerySelectorAll("[data-readiness-badge]"), Is.Empty);
        });
    }

    [Test]
    public void ShowsLoadingSkeletonWhileLoading()
    {
        _apiClient.ApplicationsGetGate = new TaskCompletionSource();

        var cut = Render();

        Assert.That(cut.FindAll("[role='status'][aria-label='Načítání']"), Is.Not.Empty);
    }

    [Test]
    // A top-level section of the parent: no in-page breadcrumb starting at the catalog it is not part of (the
    // AppShell header shows the section).
    public void RendersHeading_WithoutCatalogBreadcrumb()
    {
        _apiClient.ApplicationsGetResult = CreateResponse();

        var cut = Render();

        Assert.That(cut.Find("h1").TextContent, Is.EqualTo("Moje přihlášky"));
        Assert.That(cut.Markup, Does.Not.Contain("Katalog táborů"));
    }

    // D-092: the column names the events of the applications on the page (all one type → its name, different types or none
    // → "akce"); the action of the empty state names the events of the catalog.
    [TestCase(new[] { EventType.Camp }, "Tábor")]
    [TestCase(new[] { EventType.Training, EventType.Training }, "Soustředění")]
    [TestCase(new[] { EventType.Camp, EventType.Training }, "Akce")]
    [TestCase(new[] { EventType.Other }, "Akce")]
    public void TableColumn_NamesTheEventsOfTheApplicationsOnThePage(EventType[] types, string column)
    {
        var applications = types.Select(t =>
        {
            var application = CreateApplication(status: ApplicationStatus.Approved, submittedAt: new DateTime(2026, 2, 3));
            application.EventType = t;
            _apiClient.DetailsByApplicationId[application.ApplicationId] = CreateApplicationDetail(application.ApplicationId);
            return application;
        }).ToArray();
        _apiClient.ApplicationsGetResult = CreateResponse(0, applications.Length, applications);

        var cut = Render();

        Assert.That(cut.FindAll("th").Select(th => th.TextContent.Trim()), Does.Contain(column));
    }

    [TestCase(new[] { EventType.Camp }, "Procházet tábory")]
    [TestCase(new[] { EventType.Training }, "Procházet soustředění")]
    [TestCase(new[] { EventType.Camp, EventType.Training }, "Procházet akce")]
    public void EmptyState_ActionNamesTheEventsOfTheCatalog(EventType[] catalog, string action)
    {
        _ctx.Services.AddPlatformOfEvents(catalog);
        _apiClient.ApplicationsGetResult = CreateResponse();

        var cut = Render();

        var cta = cut.FindAll("a").FirstOrDefault(a => a.TextContent.Contains(action));
        Assert.That(cta, Is.Not.Null, action);
        Assert.That(cta!.GetAttribute("href"), Is.EqualTo("/parent/camps"));
    }

    [Test]
    public void RendersTableWithExpectedColumns()
    {
        var application = CreateApplication(status: ApplicationStatus.Approved, submittedAt: new DateTime(2026, 2, 3));
        _apiClient.ApplicationsGetResult = CreateResponse(0, 1, application);
        _apiClient.DetailsByApplicationId[application.ApplicationId] = CreateApplicationDetail(application.ApplicationId);

        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("Tábor"));
        Assert.That(cut.Markup, Does.Contain("Dítě"));
        Assert.That(cut.Markup, Does.Contain("Stav"));
        Assert.That(cut.FindAll("th").Select(th => th.TextContent.Trim()), Does.Contain("Podáno"));
        Assert.That(cut.FindAll("th").Last().TextContent.Trim(), Is.EqualTo("Možnosti"));
        Assert.That(cut.FindAll("[data-application-row]").Count, Is.EqualTo(1));
    }

    // UX review B-233: with applications to events of different types the first column is "Akce" (D-092); the column of
    // the "Detail" links must not be called "Akce" too, so its heading is only for a screen reader.
    [Test]
    public void TableHeadings_WhenTheEventColumnIsAkce_NoSecondColumnIsCalledAkce()
    {
        var applications = new[] { EventType.Camp, EventType.Training }.Select(t =>
        {
            var application = CreateApplication(status: ApplicationStatus.Approved, submittedAt: new DateTime(2026, 2, 3));
            application.EventType = t;
            _apiClient.DetailsByApplicationId[application.ApplicationId] = CreateApplicationDetail(application.ApplicationId);
            return application;
        }).ToArray();
        _apiClient.ApplicationsGetResult = CreateResponse(0, applications.Length, applications);

        var cut = Render();

        var headings = cut.FindAll("th");
        Assert.Multiple(() =>
        {
            Assert.That(headings.Select(th => th.TextContent.Trim()), Is.EqualTo(new[] { "Akce", "Dítě", "Stav", "Podáno", "Možnosti" }));
            Assert.That(headings.Last().QuerySelector(".sr-only")?.TextContent, Is.EqualTo("Možnosti"), "the last heading is not visible");
        });
    }

    [Test]
    public void RendersStatusPillForKnownStatus()
    {
        var application = CreateApplication(status: ApplicationStatus.Approved);
        _apiClient.ApplicationsGetResult = CreateResponse(0, 1, application);
        _apiClient.DetailsByApplicationId[application.ApplicationId] = CreateApplicationDetail(application.ApplicationId);

        var cut = Render();

        // The table cell's badge (the status filter also offers "Schváleno", as an <option>).
        Assert.That(cut.FindAll("td > span").Select(s => s.TextContent.Trim()), Does.Contain("Schváleno"));
    }

    // D-128: a substitute reads its place in the line right in the list.
    [Test]
    public void ASubstitute_ShowsThePlaceInTheLine()
    {
        var application = CreateApplication(status: ApplicationStatus.Waitlisted);
        application.WaitlistPosition = 2;
        _apiClient.ApplicationsGetResult = CreateResponse(0, 1, application);
        _apiClient.DetailsByApplicationId[application.ApplicationId] = CreateApplicationDetail(application.ApplicationId);

        var cut = Render();

        Assert.That(cut.FindAll("td > span").Select(s => s.TextContent.Trim()), Does.Contain("Náhradník — pořadí 2"));
    }

    [Test]
    public void FormatsSubmittedDateAsCzechDate()
    {
        var application = CreateApplication(submittedAt: new DateTime(2026, 2, 12));
        _apiClient.ApplicationsGetResult = CreateResponse(0, 1, application);
        _apiClient.DetailsByApplicationId[application.ApplicationId] = CreateApplicationDetail(application.ApplicationId);

        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("12.02.2026"));
    }

    [Test]
    // Regression: a never-submitted draft showed the pill „Nová“ and the date „Koncept“, so the parent believed it was
    // sent. It now says „Neodeslaná“ and has no submission date.
    public void Draft_ShowsNotSubmittedPillAndNoDate()
    {
        var application = CreateApplication(status: ApplicationStatus.New, submittedAt: null);
        _apiClient.ApplicationsGetResult = CreateResponse(0, 1, application);
        _apiClient.DetailsByApplicationId[application.ApplicationId] = CreateApplicationDetail(application.ApplicationId);

        var cut = Render();

        var row = cut.Find("[data-application-row]");
        Assert.That(row.QuerySelector("td > span")!.TextContent.Trim(), Is.EqualTo("Neodeslaná"));
        Assert.That(row.QuerySelectorAll("td")[3].TextContent.Trim(), Is.EqualTo("—"));
        Assert.That(cut.Find("[data-application-card]").TextContent, Does.Contain("Neodeslaná"));
        Assert.That(cut.Markup, Does.Not.Contain("Koncept"));
    }

    [Test]
    public void SubmittedNewApplication_ShowsNova()
    {
        var application = CreateApplication(status: ApplicationStatus.New, submittedAt: new DateTime(2026, 2, 3, 10, 0, 0, DateTimeKind.Utc));
        _apiClient.ApplicationsGetResult = CreateResponse(0, 1, application);
        _apiClient.DetailsByApplicationId[application.ApplicationId] = CreateApplicationDetail(application.ApplicationId);

        var cut = Render();

        Assert.That(cut.Find("[data-application-row]").QuerySelector("td > span")!.TextContent.Trim(), Is.EqualTo("Nová"));
    }

    // Regression: a long camp name in a nowrap table pushed the „Detail“ column out of the card at 1366 px.
    [Test]
    public void CampNameWraps_OtherColumnsStayOnOneLine()
    {
        var application = CreateApplication(campName: "Velmi dlouhý název letního tábora v Krkonoších pro děti", submittedAt: new DateTime(2026, 2, 3));
        _apiClient.ApplicationsGetResult = CreateResponse(0, 1, application);
        _apiClient.DetailsByApplicationId[application.ApplicationId] = CreateApplicationDetail(application.ApplicationId);

        var cut = Render();

        Assert.That(cut.Find("table").ClassList, Does.Not.Contain("whitespace-nowrap"));
        Assert.That(cut.Find("[data-camp-cell]").ClassList, Does.Not.Contain("whitespace-nowrap").And.Contain("break-words"));
        var detailCell = cut.Find("[data-application-row] a[data-open-detail]").ParentElement!;
        Assert.That(detailCell.ClassList, Does.Contain("whitespace-nowrap"));
    }

    [Test]
    public void StatusFilter_DefaultOptionAndPhoneTouchTarget()
    {
        var application = CreateApplication(submittedAt: new DateTime(2026, 2, 3));
        _apiClient.ApplicationsGetResult = CreateResponse(0, 1, application);
        _apiClient.DetailsByApplicationId[application.ApplicationId] = CreateApplicationDetail(application.ApplicationId);

        var cut = Render();

        Assert.That(cut.Find("[data-status-filter] option").TextContent.Trim(), Is.EqualTo("Všechny stavy"));
        Assert.That(cut.Find("[data-status-filter]").ClassList, Does.Contain("w-full"));
        Assert.That(cut.Find("[data-application-card] a[data-open-detail]").ClassList, Does.Contain("h-11"));
    }

    // UX review 2026-11: every phone card ended in a full-width green button (a wall of green that drowned the
    // status). The whole card opens the detail through one quiet link; the filter has no card of its own.
    [Test]
    public void PhoneCard_IsALinkWithoutAFilledButton_AndTheFilterHasNoCard()
    {
        var application = CreateApplication(submittedAt: new DateTime(2026, 2, 3));
        _apiClient.ApplicationsGetResult = CreateResponse(0, 1, application);
        _apiClient.DetailsByApplicationId[application.ApplicationId] = CreateApplicationDetail(application.ApplicationId);

        var cut = Render();

        var card = cut.Find("[data-application-card]");
        var link = card.QuerySelector("a[data-open-detail]")!;
        Assert.That(card.ClassList, Does.Contain("relative"));
        Assert.That(link.ClassList, Does.Contain("after:absolute"));
        Assert.That(link.ClassList, Does.Not.Contain("bg-primary"));
        Assert.That(cut.Find("[data-status-filter]").Closest(".bg-bg-card"), Is.Null);
    }

    [Test]
    public void LoadsAndDisplaysChildNameFromDetailEndpoint()
    {
        var application = CreateApplication();
        _apiClient.ApplicationsGetResult = CreateResponse(0, 1, application);
        _apiClient.DetailsByApplicationId[application.ApplicationId] = CreateApplicationDetail(
            application.ApplicationId,
            childFirstName: "Ema",
            childLastName: "Novotná");

        var cut = Render();

        Assert.That(_apiClient.DetailCalledIds, Does.Contain(application.ApplicationId));
        Assert.That(cut.Markup, Does.Contain("Ema Novotná"));
    }

    [Test]
    public void ShowsFallbackChildNameWhenDetailLoadFails()
    {
        var application = CreateApplication();
        _apiClient.ApplicationsGetResult = CreateResponse(0, 1, application);
        _apiClient.DetailThrowIds.Add(application.ApplicationId);

        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("Dítě neuvedeno"));
    }

    [Test]
    public void ShowsFallbackChildNameWhenSummaryMissing()
    {
        var application = CreateApplication();
        _apiClient.ApplicationsGetResult = CreateResponse(0, 1, application);
        _apiClient.DetailsByApplicationId[application.ApplicationId] = CreateApplicationDetail(
            application.ApplicationId,
            childFirstName: null,
            childLastName: null);

        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("Dítě neuvedeno"));
    }

    [Test]
    public void StatusFilterCallsApiWithSelectedStatus()
    {
        _apiClient.ApplicationsGetResult = CreateResponse();
        var cut = Render();

        var filter = cut.Find("select[data-status-filter]");
        filter.Change("Approved");

        cut.WaitForAssertion(() =>
        {
            Assert.That(_apiClient.LastStatus, Is.EqualTo("Approved"));
            Assert.That(_apiClient.LastPage, Is.EqualTo(1));
        });
    }

    [Test]
    public void ShowsClearFilterButtonWhenStatusSelected()
    {
        _apiClient.ApplicationsGetResult = CreateResponse();
        var cut = Render();

        cut.Find("select[data-status-filter]").Change("Rejected");

        cut.WaitForAssertion(() =>
        {
            Assert.That(cut.FindAll("[data-clear-filter]").Count, Is.EqualTo(1));
        });
    }

    [Test]
    public void ClearFilterResetsStatusAndReloads()
    {
        _apiClient.ApplicationsGetResult = CreateResponse();
        var cut = Render();

        cut.Find("select[data-status-filter]").Change("Cancelled");
        cut.Find("[data-clear-filter]").Click();

        cut.WaitForAssertion(() =>
        {
            Assert.That(_apiClient.LastStatus, Is.Null);
            Assert.That(_apiClient.LastPage, Is.EqualTo(1));
        });
    }

    [Test]
    public void DetailLinkPointsToParentApplicationDetail()
    {
        var applicationId = Guid.NewGuid();
        var application = CreateApplication(applicationId: applicationId);
        _apiClient.ApplicationsGetResult = CreateResponse(0, 1, application);
        _apiClient.DetailsByApplicationId[application.ApplicationId] = CreateApplicationDetail(application.ApplicationId);

        var cut = Render();

        var detailLinks = cut.FindAll("[data-open-detail]");
        Assert.That(detailLinks.Count, Is.GreaterThanOrEqualTo(1));
        Assert.That(detailLinks[0].GetAttribute("href"), Is.EqualTo($"/parent/applications/{applicationId}"));
    }

    [Test]
    public void ShowsEmptyStateWithBrowseCampsCta()
    {
        _apiClient.ApplicationsGetResult = CreateResponse();

        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("Zatím nemáte žádné přihlášky."));
        var cta = cut.FindAll("a").FirstOrDefault(a => a.TextContent.Contains("Procházet tábory"));
        Assert.That(cta, Is.Not.Null);
        Assert.That(cta!.GetAttribute("href"), Is.EqualTo("/parent/camps"));
    }

    [Test]
    public void RendersOneCardPerApplication()
    {
        var application = CreateApplication();
        _apiClient.ApplicationsGetResult = CreateResponse(0, 1, application);
        _apiClient.DetailsByApplicationId[application.ApplicationId] = CreateApplicationDetail(application.ApplicationId);

        var cut = Render();

        Assert.That(cut.FindAll("[data-application-card]").Count, Is.EqualTo(1));
    }

    [Test]
    public void ShowsPaginationWhenMultiplePages()
    {
        var application = CreateApplication();
        _apiClient.ApplicationsGetResult = CreateResponse(25, 1, application);
        _apiClient.DetailsByApplicationId[application.ApplicationId] = CreateApplicationDetail(application.ApplicationId);

        var cut = Render();

        Assert.That(cut.FindAll("nav[aria-label='Stránkování']").Count, Is.EqualTo(1));
    }

    [Test]
    public void PaginationCallsApiWithNewPage()
    {
        var application = CreateApplication();
        _apiClient.ApplicationsGetResult = CreateResponse(25, 1, application);
        _apiClient.DetailsByApplicationId[application.ApplicationId] = CreateApplicationDetail(application.ApplicationId);
        var cut = Render();

        _apiClient.ApplicationsGetResult = CreateResponse(25, 2, application);
        cut.Find("button[aria-label='Stránka 2']").Click();

        cut.WaitForAssertion(() =>
        {
            Assert.That(_apiClient.LastPage, Is.EqualTo(2));
        });
    }

    [Test]
    public void ShowsProblemDetailsError()
    {
        _apiClient.ApplicationsGetException = new ApiException<ProblemDetails>(
            "Error", 400, "", null!,
            new ProblemDetails { Detail = "Nelze načíst přihlášky." }, null!);

        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("Nelze načíst přihlášky."));
    }

    [Test]
    public void ShowsGenericApiError()
    {
        _apiClient.ApplicationsGetException = new ApiException("Error", 500, "", null!, null!);

        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("Nepodařilo se načíst přihlášky."));
    }

    [Test]
    public void ShowsHttpRequestError()
    {
        _apiClient.ApplicationsGetException = new HttpRequestException("Connection error");

        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("Nepodařilo se připojit k serveru."));
    }

    [Test]
    public void ShowsUnexpectedError()
    {
        _apiClient.ApplicationsGetException = new InvalidOperationException("Unexpected");

        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("Nastala neočekávaná chyba. Zkuste to prosím znovu."));
    }

    private class FakeParentApplicationsApiClient : FakeTabormatApiClientBase
    {
        public PaginatedResponseOfParentApplicationListItemResponse ApplicationsGetResult { get; set; } = new()
        {
            Items = new List<ParentApplicationListItemResponse>(),
            Page = 1,
            PageSize = 10,
            TotalCount = 0
        };

        public ICollection<ParentConversationUnreadResponse> Unread { get; set; } = [];
        public override Task<ICollection<ParentConversationUnreadResponse>> GetParentConversationUnreadAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(Unread);

        public Exception? ApplicationsGetException { get; set; }
        /// <summary>When set, the call completes only together with this task (the page keeps loading).</summary>
        public TaskCompletionSource? ApplicationsGetGate { get; set; }
        public bool ApplicationsGetCalled { get; private set; }
        public string? LastStatus { get; private set; }
        public int? LastPage { get; private set; }
        public int? LastPageSize { get; private set; }
        public string? LastSortBy { get; private set; }

        public Dictionary<Guid, ApplicationDetailResponse> DetailsByApplicationId { get; } = new();
        public HashSet<Guid> DetailCalledIds { get; } = new();
        public HashSet<Guid> DetailThrowIds { get; } = new();

        public override async Task<PaginatedResponseOfParentApplicationListItemResponse> GetMyApplicationsAsync(
            string? status = null,
            Guid? campId = null,
            DateTimeOffset? submittedFrom = null,
            DateTimeOffset? submittedTo = null,
            int? page = null,
            int? pageSize = null,
            string? sortBy = null,
            CancellationToken ct = default)
        {
            ApplicationsGetCalled = true;
            LastStatus = status;
            LastPage = page;
            LastPageSize = pageSize;
            LastSortBy = sortBy;

            if (ApplicationsGetGate != null) await ApplicationsGetGate.Task.WaitAsync(ct);

            if (ApplicationsGetException is not null)
            {
                throw ApplicationsGetException;
            }

            return ApplicationsGetResult;
        }

        public override Task<ApplicationDetailResponse> GetApplicationDetailAsync(Guid applicationId, CancellationToken ct = default)
        {
            DetailCalledIds.Add(applicationId);

            if (DetailThrowIds.Contains(applicationId))
            {
                throw new ApiException("Error", 500, "", null!, null!);
            }

            if (DetailsByApplicationId.TryGetValue(applicationId, out var detail))
            {
                return Task.FromResult(detail);
            }

            return Task.FromResult(CreateApplicationDetail(applicationId, null, null));
        }
    }
}
