using Bunit;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Components.Special;
using Tabormat.Frontend.Pages.Organizer;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.Pages.Organizer;

/// <summary>
/// The page /organizer/camps/{id}/invoices is a frame around <see cref="InvoiceManagementPanel"/> (tested in
/// InvoiceManagementPanelTests): heading, breadcrumb and the camp it names.
/// </summary>
[TestFixture]
public class InvoiceManagementTests
{
    private BunitContext _ctx = null!;
    private FakeApiClient _apiClient = null!;
    private static readonly Guid TestCampId = Guid.NewGuid();

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _ctx.Services.AddSingleton<TimeProvider>(TestClock.InPrague());
        _apiClient = new FakeApiClient();
        var notificationService = new FakeNotificationService();
        _ctx.Services.AddSingleton<ITabormatApiClient>(_apiClient);
        _ctx.Services.AddAuthStateOfEvents();
        _ctx.Services.AddSingleton<INotificationService>(notificationService);
        _ctx.Services.AddSingleton<IFileDownloadService>(new FakeFileDownloadService());
        _ctx.Services.AddSingleton<IApiErrorHandler>(new ApiErrorHandler(notificationService));
        _ctx.Services.AddSingleton(new HttpClient(new StubHttpMessageHandler()) { BaseAddress = new Uri("http://localhost/") });
    }

    [TearDown]
    public void TearDown() => _ctx.Dispose();

    private IRenderedComponent<InvoiceManagement> Render() =>
        _ctx.Render<InvoiceManagement>(p => p.Add(x => x.CampId, TestCampId));

    [Test]
    public void RendersPageHeading()
    {
        var cut = Render();
        var h1 = cut.Find("h1");
        Assert.That(h1.TextContent, Does.Contain("Faktury"));
    }

    [Test]
    public void RendersBreadcrumb_DashboardLink()
    {
        var cut = Render();
        var dashLink = cut.FindAll("a").FirstOrDefault(a => a.TextContent.Trim() == "Přehled");
        Assert.That(dashLink, Is.Not.Null);
        Assert.That(dashLink!.GetAttribute("href"), Does.Contain("/organizer/dashboard"));
    }

    // D-092: the trail names the organizer's events after the types of his events (one other type → its name, a mix → "akce").
    [TestCase(new[] { EventType.Training }, "Soustředění")]
    [TestCase(new[] { EventType.Camp, EventType.Training }, "Akce")]
    public void Breadcrumb_NamesTheEventsAfterTheTypesOfTheOrganizersEvents(EventType[] types, string expected)
    {
        _ctx.Services.AddAuthStateOfEvents(types);
        var cut = Render();
        var eventsLink = cut.FindAll("a").FirstOrDefault(a => a.TextContent.Trim() == expected);
        Assert.That(eventsLink, Is.Not.Null);
        Assert.That(eventsLink!.GetAttribute("href"), Does.Contain("/organizer/camps"));
    }

    [Test]
    public void RendersBreadcrumb_CampsLink()
    {
        var cut = Render();
        var campsLink = cut.FindAll("a").FirstOrDefault(a => a.TextContent.Trim() == "Tábory");
        Assert.That(campsLink, Is.Not.Null);
        Assert.That(campsLink!.GetAttribute("href"), Does.Contain("/organizer/camps"));
    }

    [Test]
    public void RendersBreadcrumb_DetailLink()
    {
        var cut = Render();
        var detailLink = cut.FindAll("a").FirstOrDefault(a => a.TextContent.Trim() == "Detail");
        Assert.That(detailLink, Is.Not.Null);
        Assert.That(detailLink!.GetAttribute("href"), Does.Contain($"/organizer/camps/{TestCampId}"));
    }

    [Test]
    public void RendersBreadcrumb_CurrentPage()
    {
        var cut = Render();
        var spans = cut.FindAll("span");
        var current = spans.FirstOrDefault(s => s.TextContent.Trim() == "Faktury" && s.ClassName?.Contains("text-text-primary") == true);
        Assert.That(current, Is.Not.Null);
    }

    [Test]
    public void Header_ShowsCampName_InBreadcrumbAndUnderHeading()
    {
        _apiClient.CampName = "Letní tábor Bobři";
        var cut = Render();

        var detailLink = cut.FindAll("a").FirstOrDefault(a => a.GetAttribute("href") == $"/organizer/camps/{TestCampId}");
        Assert.That(detailLink, Is.Not.Null);
        Assert.That(detailLink!.TextContent.Trim(), Is.EqualTo("Letní tábor Bobři"));
        Assert.That(cut.Find("[data-invoices-camp-name]").TextContent.Trim(), Is.EqualTo("Letní tábor Bobři"));
    }

    [Test]
    public void ShowsTheInvoicePanelOfTheCamp_WithTheHeadingNextToItsActions()
    {
        _apiClient.EventType = EventType.Training;
        var cut = Render();

        var panel = cut.FindComponent<InvoiceManagementPanel>();
        Assert.Multiple(() =>
        {
            Assert.That(panel.Instance.CampId, Is.EqualTo(TestCampId));
            Assert.That(panel.Instance.EventType, Is.EqualTo(EventType.Training));
            Assert.That(_apiClient.LastInvoicesCampId, Is.EqualTo(TestCampId));
            Assert.That(cut.Find("h1").Closest("div.min-w-0")!.ParentElement,
                Is.SameAs(cut.Find("[data-invoice-actions]").ParentElement), "the heading shares the row with the actions");
        });
    }

    // D-052: a free camp (0 Kč) gets no invoice actions on this page either, only the note why.
    [Test]
    public void FreeCamp_PanelOffersNoInvoiceActions()
    {
        _apiClient.Price = 0m;
        var cut = Render();

        cut.WaitForAssertion(() => Assert.That(cut.FindComponent<InvoiceManagementPanel>().Instance.IsFreeEvent, Is.True));
        Assert.That(cut.FindAll("[data-invoice-actions]"), Is.Empty);
        Assert.That(cut.Find("[data-free-event-invoices]").TextContent, Does.Contain("Tábor je zdarma"));
    }

    // The camp only names the page: without it the breadcrumb says "Detail" and the invoices are still there.
    [Test]
    public void CampFailsToLoad_BreadcrumbSaysDetail_AndTheInvoicesStillShow()
    {
        _apiClient.CampException = new HttpRequestException("Network error");
        _apiClient.InvoicesResult.Items = new List<CampInvoiceListItemResponse>
        {
            new()
            {
                Id = Guid.NewGuid(), ApplicationId = Guid.NewGuid(), InvoiceNumber = "FAK-2024-001", Amount = 1500m,
                Currency = "CZK", Status = InvoiceStatus.Issued, DueDate = new DateTime(2024, 7, 1), ChildFirstName = "Jan", ChildLastName = "Novák"
            }
        };
        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("a").Any(a => a.TextContent.Trim() == "Detail"), Is.True);
            Assert.That(cut.FindAll("[data-invoices-camp-name]"), Is.Empty);
            Assert.That(cut.FindAll("tr[data-invoice-id]"), Has.Count.EqualTo(1));
        });
    }

    private sealed class FakeApiClient : FakeTabormatApiClientBase
    {
        public string CampName { get; set; } = string.Empty;
        public EventType EventType { get; set; } = EventType.Camp;
        public decimal Price { get; set; } = 3000m;
        public Exception? CampException { get; set; }
        public Guid? LastInvoicesCampId { get; private set; }

        public PaginatedResponseOfCampInvoiceListItemResponse InvoicesResult { get; } = new()
        {
            Items = new List<CampInvoiceListItemResponse>(),
            TotalCount = 0,
            Page = 1,
            PageSize = 1000
        };

        public override Task<CampDetailResponse> GetCampDetailAsync(Guid campId, CancellationToken ct = default) =>
            CampException is not null
                ? Task.FromException<CampDetailResponse>(CampException)
                : Task.FromResult(new CampDetailResponse { EventType = EventType, Name = CampName, Price = Price });

        public override Task<PaginatedResponseOfCampInvoiceListItemResponse> GetInvoicesAsync(Guid campId, string? status = null, bool? isPaid = null, bool? overdueOnly = null, int? page = null, int? pageSize = null, string? sortBy = null, CancellationToken ct = default)
        {
            LastInvoicesCampId = campId;
            return Task.FromResult(InvoicesResult);
        }
    }
}
