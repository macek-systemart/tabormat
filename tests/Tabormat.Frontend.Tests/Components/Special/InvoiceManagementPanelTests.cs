using AngleSharp.Dom;
using Bunit;
using Microsoft.Extensions.Time.Testing;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Components.Data;
using Tabormat.Frontend.Components.Feedback;
using Tabormat.Frontend.Components.Forms;
using Tabormat.Frontend.Components.Special;
using Tabormat.Frontend.Services;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.Web.Virtualization;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using System.Net;
using System.Text.Json;
using Tabormat.Frontend.Tests.TestDoubles;

namespace Tabormat.Frontend.Tests.Components.Special;

[TestFixture]
public class InvoiceManagementPanelTests
{
    private BunitContext _ctx = null!;
    private FakeTimeProvider _clock = null!;
    private FakeApiClient _apiClient = null!;
    private FakeNotificationService _notificationService = null!;
    private FakeFileDownloadService _fileDownloadService = null!;
    /// <summary>The invoice PDF of the preview is fetched with a plain HttpClient (a binary blob, not JSON).</summary>
    private StubHttpMessageHandler _httpHandler = null!;
    private static readonly Guid TestOrganizerId = Guid.NewGuid();
    private static readonly Guid TestCampId = Guid.NewGuid();

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _clock = TestClock.InPrague();
        _ctx.Services.AddSingleton<TimeProvider>(_clock);
        _apiClient = new FakeApiClient();
        _notificationService = new FakeNotificationService();
        _fileDownloadService = new FakeFileDownloadService();
        _httpHandler = new StubHttpMessageHandler();
        _httpHandler.RespondBytes(PdfBytes, "application/pdf");

        _ctx.Services.AddSingleton<ITabormatApiClient>(_apiClient);
        _ctx.Services.AddSingleton<INotificationService>(_notificationService);
        _ctx.Services.AddSingleton<IFileDownloadService>(_fileDownloadService);
        _ctx.Services.AddSingleton<IApiErrorHandler>(new ApiErrorHandler(_notificationService));
        _ctx.Services.AddSingleton(new HttpClient(_httpHandler) { BaseAddress = new Uri("http://localhost/") });
        // The ⋯ menu of an invoice row is fixed to the viewport and placed by script (B-103).
        _ctx.JSInterop.SetupVoid("Tabormat.placeMenu", _ => true).SetVoidResult();
        // The PDF preview offers "Otevřít PDF" on phones, from a blob: URL made by script (B-104).
        _ctx.JSInterop.Setup<string?>("Tabormat.createObjectUrl", _ => true).SetResult("blob:preview");
        _ctx.JSInterop.SetupVoid("Tabormat.revokeObjectUrl", _ => true).SetVoidResult();
    }

    [TearDown]
    public void TearDown()
    {
        _apiClient.InvoicesGate?.TrySetCanceled();
        _httpHandler.Dispose();
        _ctx.Dispose();
    }

    private static readonly byte[] PdfBytes = { 0x25, 0x50, 0x44, 0x46 }; // %PDF

    /// <summary>Holds the PDF of the preview until the returned task is completed.</summary>
    private TaskCompletionSource HoldThePreviewPdf()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _httpHandler.Responder = async _ =>
        {
            await gate.Task;
            var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(PdfBytes) };
            response.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/pdf");
            return response;
        };
        return gate;
    }

    private IRenderedComponent<InvoiceManagementPanel> Render()
    {
        return _ctx.Render<InvoiceManagementPanel>(p => p
            .Add(x => x.CampId, TestCampId));
    }

    // The first span of the status cell is the status badge; the generated / uploaded origin is a separate note after it.
    private static string StatusOf(IRenderedComponent<InvoiceManagementPanel> cut, Guid invoiceId) =>
        cut.Find($"tr[data-invoice-id='{invoiceId}'] [data-invoice-status] span").TextContent.Trim();

    private static IElement OpenModal(IRenderedComponent<InvoiceManagementPanel> cut, string openButtonSelector)
    {
        OpenRowMenus(cut);
        cut.Find(openButtonSelector).Click();
        return cut.Find("[role='dialog']");
    }

    /// <summary>
    /// Opens the ⋯ menu of every invoice row (B-103): Náhled PDF, Odeslat upomínku, Stornovat and Vrátit platbu are its
    /// items, with the titles and hooks of the former row buttons, and exist only while the menu is open.
    /// </summary>
    private static IRenderedComponent<InvoiceManagementPanel> OpenRowMenus(IRenderedComponent<InvoiceManagementPanel> cut)
    {
        while (cut.FindAll("[data-invoice-more][aria-expanded='false']") is { Count: > 0 } closed)
        {
            closed[0].Click(new MouseEventArgs { Detail = 1 });
        }
        return cut;
    }

    // ============================================================
    // RENDERING & STRUCTURE
    // ============================================================

    // ============================================================
    // FREE EVENT (D-052)
    // ============================================================

    private IRenderedComponent<InvoiceManagementPanel> RenderFreeEvent(EventType eventType = EventType.Camp) =>
        _ctx.Render<InvoiceManagementPanel>(p => p
            .Add(x => x.CampId, TestCampId)
            .Add(x => x.EventType, eventType)
            .Add(x => x.IsFreeEvent, true));

    // A free event has no invoices: instead of the invoice actions and an empty list the panel says why and where the
    // price is set.
    [Test]
    public void FreeEvent_WithoutInvoices_ExplainsWhyAndOffersNoInvoiceAction()
    {
        var cut = RenderFreeEvent();

        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[data-free-event-invoices]"), Has.Count.EqualTo(1)));
        var note = cut.Find("[data-free-event-invoices]");
        Assert.Multiple(() =>
        {
            Assert.That(note.TextContent, Does.Contain("Tábor je zdarma"));
            Assert.That(note.TextContent, Does.Contain("U tábora s cenou 0 Kč se rodičům faktury nevystavují."));
            Assert.That(note.QuerySelector("a")!.GetAttribute("href"), Is.EqualTo($"/organizer/camps/{TestCampId}/edit"));
            Assert.That(note.QuerySelector("a")!.TextContent.Trim(), Is.EqualTo("Upravit cenu"));
            Assert.That(cut.FindAll("[data-invoice-actions]"), Is.Empty, "no generate, upload or send action");
            Assert.That(cut.FindAll("[data-invoices-filters]"), Is.Empty);
            Assert.That(cut.Markup, Does.Not.Contain("Žádné faktury"));
        });
    }

    [Test]
    public void FreeEvent_WordsTheNoteByTheEventType()
    {
        var cut = RenderFreeEvent(EventType.Other);

        cut.WaitForAssertion(() =>
            Assert.That(cut.Find("[data-free-event-invoices]").TextContent, Does.Contain("Akce je zdarma")
                .And.Contain("U akce s cenou 0 Kč se rodičům faktury nevystavují. Pokud chcete fakturovat, nastavte cenu v úpravě akce.")));
    }

    // Invoices issued before the event became free stay readable and can be paid or cancelled; they are not sent again.
    [Test]
    public void FreeEvent_WithEarlierInvoices_ListsThemWithoutSendOrReminder()
    {
        var invoice = CreateInvoice(status: InvoiceStatus.Sent);
        _apiClient.InvoicesResult.Items = new List<CampInvoiceListItemResponse> { invoice };

        var cut = RenderFreeEvent();

        cut.WaitForAssertion(() => Assert.That(cut.FindAll($"tr[data-invoice-id='{invoice.Id}']"), Has.Count.EqualTo(1)));
        OpenRowMenus(cut);
        var titles = cut.FindAll($"tr[data-invoice-id='{invoice.Id}'] button").Select(b => b.GetAttribute("title")).ToList();
        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-free-event-invoices]").GetAttribute("role"), Is.EqualTo("status"));
            Assert.That(cut.Find("[data-free-event-invoices]").TextContent, Does.Contain("Dříve vystavené faktury zůstávají k nahlédnutí"));
            Assert.That(cut.FindAll("[data-invoice-actions]"), Is.Empty);
            Assert.That(titles, Does.Not.Contain("Odeslat e-mailem").And.Not.Contain("Odeslat upomínku"));
            Assert.That(titles, Does.Contain("Stáhnout PDF").And.Contain("Zaznamenat platbu").And.Contain("Stornovat"));
        });
    }

    // The banner over earlier invoices names the way out ("nastavte cenu") and links it, like the empty state.
    [Test]
    public void FreeEvent_WithEarlierInvoices_LinksThePriceEdit()
    {
        _apiClient.InvoicesResult.Items = new List<CampInvoiceListItemResponse> { CreateInvoice(status: InvoiceStatus.Sent) };

        var cut = RenderFreeEvent();

        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[data-free-event-invoices] a"), Has.Count.EqualTo(1)));
        var link = cut.Find("[data-free-event-invoices] a");
        Assert.Multiple(() =>
        {
            Assert.That(link.TextContent.Trim(), Is.EqualTo("Upravit cenu"));
            Assert.That(link.GetAttribute("href"), Is.EqualTo($"/organizer/camps/{TestCampId}/edit"));
        });
    }

    // The server refuses to send a free event's invoice (D-068): the preview offers no "Odeslat e-mailem" either.
    [Test]
    public void FreeEvent_PreviewOfAnEarlierInvoice_HasNoSendButton()
    {
        _apiClient.InvoicesResult.Items = new List<CampInvoiceListItemResponse> { CreateInvoice(status: InvoiceStatus.Issued) };
        var cut = RenderFreeEvent();
        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[data-invoice-more]"), Is.Not.Empty));

        OpenRowMenus(cut);
        cut.FindAll("button[title='Náhled PDF']").First().Click();

        cut.WaitForAssertion(() =>
        {
            Assert.That(cut.FindAll("[data-preview-modal]"), Has.Count.EqualTo(1));
            Assert.That(cut.FindAll("[data-preview-send-btn]"), Is.Empty);
        });
    }

    // The page /invoices learns the price only after the panel's first render: the actions go away when it does.
    [Test]
    public void FreeEventFlag_ArrivingAfterTheFirstRender_TakesTheActionsAway()
    {
        var cut = Render();
        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[data-invoice-actions]"), Has.Count.EqualTo(1)));

        cut.Render(p => p.Add(x => x.IsFreeEvent, true));

        Assert.That(cut.FindAll("[data-invoice-actions]"), Is.Empty);
        Assert.That(cut.FindAll("[data-free-event-invoices]"), Has.Count.EqualTo(1));
    }

    // A priced event keeps every action and no free-event note.
    [Test]
    public void PricedEvent_OffersTheInvoiceActions_WithoutTheFreeEventNote()
    {
        var cut = Render();

        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[data-invoice-actions] button"), Has.Count.EqualTo(5)));
        Assert.That(cut.FindAll("[data-free-event-invoices]"), Is.Empty);
    }

    // The host (tab or page) supplies the heading; it shares one row with the invoice actions.
    [Test]
    public void Heading_IsShownInTheRowOfTheActions()
    {
        var cut = _ctx.Render<InvoiceManagementPanel>(p => p
            .Add(x => x.CampId, TestCampId)
            .Add(x => x.Heading, (RenderFragment)(b => b.AddMarkupContent(0, "<h2 data-test-heading>Faktury</h2>"))));

        var heading = cut.Find("[data-test-heading]");
        Assert.That(heading.ParentElement, Is.SameAs(cut.Find("[data-invoice-actions]").ParentElement));
    }

    [Test]
    public void Heading_IsOptional()
    {
        var cut = Render();

        Assert.That(cut.FindAll("h1, h2"), Is.Empty);
        Assert.That(cut.FindAll("[data-invoice-actions] button"), Has.Count.EqualTo(5));
    }

    // The host knows the event type (the tab from its state, the page from the camp it loads).
    [TestCase(Tabormat.Shared.Enums.EventType.Camp, "tento tábor")]
    [TestCase(Tabormat.Shared.Enums.EventType.Training, "toto soustředění")]
    [TestCase(Tabormat.Shared.Enums.EventType.Other, "tuto akci")]
    public void EmptyState_NamesTheEventTypeOfTheHost(Tabormat.Shared.Enums.EventType eventType, string expectedPhrase)
    {
        var cut = _ctx.Render<InvoiceManagementPanel>(p => p
            .Add(x => x.CampId, TestCampId)
            .Add(x => x.EventType, eventType));

        Assert.That(cut.Markup, Does.Contain($"Zatím nebyly vytvořeny žádné faktury pro {expectedPhrase}."));
    }

    // The generate dialog shows its form (participant, dates, next number, submit) only when someone can get an invoice: an
    // approved application without a valid invoice (B-029); with nobody to invoice it only says why.
    private void GivenOneInvoiceableParticipant() =>
        _apiClient.ParticipantsResult.Items = new List<ParticipantListItemResponse>
        {
            new() { ApplicationId = Guid.NewGuid(), ChildFirstName = "Jan", ChildLastName = "Novák", Status = ApplicationStatus.Approved }
        };

    // The tab and the page were two copies with their own test hooks; e2e and bUnit still locate by both names, so
    // the shared panel keeps them side by side on the same element.
    [Test]
    public void Hooks_OfTheFormerTabAndPage_SitOnTheSameElements()
    {
        GivenOneInvoiceableParticipant();
        var paidId = Guid.NewGuid();
        _apiClient.InvoicesResult.Items = new List<CampInvoiceListItemResponse>
        {
            CreateInvoice(status: InvoiceStatus.Issued),
            CreateInvoice(id: paidId, status: InvoiceStatus.Paid)
        };
        var cut = Render();
        OpenRowMenus(cut);

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-invoice-actions]").HasAttribute("data-inv-actions"), Is.True);
            Assert.That(cut.Find("button[title='Hromadné nahrání faktur']").HasAttribute("data-inv-bulk-upload-btn"), Is.True);
            Assert.That(cut.Find("button[title='Nahrát fakturu']").HasAttribute("data-inv-upload-btn"), Is.True);
            Assert.That(cut.Find("button[title='Vygenerovat fakturu']").HasAttribute("data-inv-generate-btn"), Is.True);
            Assert.That(cut.FindAll("[data-bulk-send-open]"), Has.Count.EqualTo(1));
            Assert.That(cut.FindAll("[data-bulk-generate-open]"), Has.Count.EqualTo(1));
            Assert.That(cut.FindAll("[data-invoices-filters]"), Has.Count.EqualTo(1));
            Assert.That(cut.Find("select[aria-label='Filtr stavu faktury']").HasAttribute("data-inv-status-filter"), Is.True);
            Assert.That(cut.FindAll("table[data-invoices-table]"), Has.Count.EqualTo(1));
            var refund = cut.Find($"tr[data-invoice-id='{paidId}'] button[title='Vrátit platbu']");
            Assert.That(refund.HasAttribute("data-refund-btn") && refund.HasAttribute("data-inv-refund-btn"), Is.True);
        });

        cut.Find("button[title='Zaznamenat platbu']").Click();
        Assert.That(cut.Find("[role='dialog']").HasAttribute("data-inv-payment-modal"), Is.True);
        cut.FindAll("[role='dialog'] button").Single(b => b.TextContent.Trim() == "Zrušit").Click();

        OpenRowMenus(cut);
        cut.Find("button[title='Stornovat']").Click();
        var cancel = cut.Find("[role='dialog']");
        Assert.That(cancel.HasAttribute("data-inv-cancel-modal"), Is.True);
        Assert.That(cancel.QuerySelector("[data-cancel-notice]")!.HasAttribute("data-inv-cancel-notice"), Is.True);
        cut.FindAll("[role='dialog'] button").Single(b => b.TextContent.Trim() == "Zrušit").Click();

        cut.Find("button[title='Vygenerovat fakturu']").Click();
        var generate = cut.Find("[role='dialog']");
        Assert.Multiple(() =>
        {
            Assert.That(generate.HasAttribute("data-inv-generate-modal"), Is.True);
            foreach (var hook in new[] { "close", "issue-date", "due-date" })
            {
                Assert.That(generate.QuerySelector($"[data-generate-{hook}]")!.HasAttribute($"data-inv-generate-{hook}"), Is.True, hook);
            }
        });
        cut.Find("[data-generate-close]").Click();

        cut.Find("button[title='Nahrát fakturu']").Click();
        var upload = cut.Find("[role='dialog']");
        Assert.Multiple(() =>
        {
            Assert.That(upload.HasAttribute("data-inv-upload-modal"), Is.True);
            foreach (var hook in new[] { "close", "participant-select", "amount", "due-date", "variable-symbol" })
            {
                Assert.That(upload.QuerySelector($"[data-upload-{hook}]")!.HasAttribute($"data-inv-upload-{hook}"), Is.True, hook);
            }
        });
        cut.Find("[data-upload-close]").Click();

        cut.Find("button[title='Hromadné nahrání faktur']").Click();
        var bulkUpload = cut.Find("[role='dialog']");
        Assert.Multiple(() =>
        {
            Assert.That(bulkUpload.HasAttribute("data-inv-bulk-upload-modal"), Is.True);
            foreach (var hook in new[] { "bulk-amount", "bulk-due-date", "bulk-upload-submit" })
            {
                Assert.That(bulkUpload.QuerySelector($"[data-{hook}]")!.HasAttribute($"data-inv-{hook}"), Is.True, hook);
            }
        });
    }

    [Test]
    public void HeaderActions_WrapAndKeepEachLabelOnOneLine()
    {
        // At 390 px five buttons in a non-wrapping row pushed "Vygenerovat fakturu" outside the viewport.
        var cut = Render();

        var bar = cut.Find("[data-invoice-actions]");
        Assert.That(bar.ClassList, Does.Contain("flex-wrap"));
        var buttons = bar.QuerySelectorAll("button");
        Assert.That(buttons, Has.Length.EqualTo(5));
        Assert.That(buttons.All(b => b.ClassList.Contains("whitespace-nowrap")), Is.True);
    }

    // On a phone the four secondary actions go two to a row: text only (icons hidden below sm, the primary keeps its
    // icon), so a pair fits 358 px instead of five full-width rows above the first invoice.
    [Test]
    public void HeaderActions_OnPhones_SecondaryActionsAreTextOnly()
    {
        var cut = Render();

        var buttons = cut.Find("[data-invoice-actions]").QuerySelectorAll("button").ToList();
        var primary = buttons.Single(b => b.HasAttribute("data-inv-generate-btn"));
        Assert.Multiple(() =>
        {
            foreach (var secondary in buttons.Where(b => b != primary))
            {
                Assert.That(secondary.QuerySelector(".material-symbols-outlined")!.ClassList, Does.Contain("max-sm:hidden!"),
                    secondary.TextContent.Trim());
            }
            Assert.That(primary.QuerySelector(".material-symbols-outlined")!.ClassList, Does.Not.Contain("max-sm:hidden!"));
        });
    }

    [Test]
    public void InvoiceTable_ActionsColumnIsStickyToTheRight()
    {
        _apiClient.InvoicesResult.Items = new List<CampInvoiceListItemResponse> { CreateInvoice() };
        var cut = Render();

        var sticky = cut.FindAll("[data-sticky-actions]");
        Assert.That(sticky, Has.Count.EqualTo(2), "header cell and the row's actions cell");
        Assert.That(sticky.All(c => c.ClassList.Contains("md:sticky") && c.ClassList.Contains("md:right-0")), Is.True);
    }

    [TestCase("generate", "button[title='Vygenerovat fakturu']")]
    [TestCase("upload", "button[title='Nahrát fakturu']")]
    [TestCase("bulk-upload", "button[title='Hromadné nahrání faktur']")]
    public void SingleInvoiceDialogs_HaveCloseButton(string key, string openSelector)
    {
        var cut = Render();
        cut.Find(openSelector).Click();

        var close = cut.Find($"[data-{key}-close]");
        Assert.That(close.GetAttribute("aria-label"), Is.EqualTo("Zavřít"));
        close.Click();
        Assert.That(cut.FindAll($"#{key}-modal-title"), Is.Empty);
    }

    // ============================================================
    // API CALLS
    // ============================================================

    [Test]
    public void CallsInvoicesApi_WithCampId()
    {
        Render();
        Assert.That(_apiClient.LastInvoicesCampId, Is.EqualTo(TestCampId));
    }

    [Test]
    public void CallsInvoicesApi_WithLargePageSize()
    {
        Render();
        Assert.That(_apiClient.LastInvoicesPageSize, Is.EqualTo(100));
    }

    // ============================================================
    // LOADING STATE
    // ============================================================

    [Test]
    public void ShowsLoadingStatus_WhileInvoicesLoad()
    {
        _apiClient.InvoicesGate = new TaskCompletionSource();
        var cut = Render();

        Assert.That(cut.FindAll("[role='status'][aria-label='Načítání']"), Is.Not.Empty);
        Assert.That(cut.FindAll("table"), Is.Empty);
    }

    // ============================================================
    // ERROR STATE
    // ============================================================

    private static IEnumerable<TestCaseData> LoadErrors()
    {
        yield return new TestCaseData(
                new ApiException<ProblemDetails>("Error", 400, null!, null!, new ProblemDetails { Detail = "Chyba serveru" }, null!),
                "Chyba serveru")
            .SetArgDisplayNames("ApiException with detail");
        yield return new TestCaseData(new ApiException("Error", 500, null!, null!, null!), "Nepodařilo se načíst seznam faktur.")
            .SetArgDisplayNames("ApiException without body");
        yield return new TestCaseData(new HttpRequestException("Connection failed"), "Nepodařilo se připojit k serveru.")
            .SetArgDisplayNames("HttpRequestException");
        yield return new TestCaseData(new InvalidOperationException("boom"), "Nastala neočekávaná chyba. Zkuste to prosím znovu.")
            .SetArgDisplayNames("unexpected exception");
    }

    [TestCaseSource(nameof(LoadErrors))]
    public void ShowsErrorState_WhenInvoicesFailToLoad(Exception error, string expectedMessage)
    {
        _apiClient.InvoicesException = error;
        var cut = Render();

        Assert.That(cut.FindComponent<ErrorState>().Instance.Message, Is.EqualTo(expectedMessage));
        Assert.That(cut.FindAll("table"), Is.Empty);
    }

    // ============================================================
    // EMPTY STATE
    // ============================================================

    [Test]
    public void ShowsEmptyState_WhenNoInvoices()
    {
        var cut = Render();
        Assert.That(cut.Markup, Does.Contain("Žádné faktury"));
        Assert.That(cut.Markup, Does.Contain("Zatím nebyly vytvořeny žádné faktury pro tento tábor."));
    }

    [Test]
    public void ShowsEmptyState_WhenFiltersMatchNothing()
    {
        _apiClient.InvoicesResult.Items = new List<CampInvoiceListItemResponse>
        {
            CreateInvoice(status: InvoiceStatus.Paid)
        };
        var cut = Render();

        // Apply status filter for Draft
        var selects = cut.FindAll("select");
        var statusSelect = selects.First();
        statusSelect.Change("Draft");

        Assert.That(cut.Markup, Does.Contain("Žádné faktury neodpovídají zadaným filtrům."));
    }

    // ============================================================
    // TABLE HEADERS
    // ============================================================

    [Test]
    public void RendersTableHeaders()
    {
        _apiClient.InvoicesResult.Items = new List<CampInvoiceListItemResponse> { CreateInvoice() };
        var cut = Render();

        var headers = cut.FindAll("th");
        var headerTexts = headers.Select(h => h.TextContent.Trim()).ToList();

        Assert.That(headerTexts, Does.Contain("Číslo"));
        Assert.That(headerTexts, Does.Contain("Účastník"));
        Assert.That(headerTexts, Does.Contain("Částka"));
        Assert.That(headerTexts, Does.Contain("Stav"));
        Assert.That(headerTexts, Does.Contain("Uhrazeno"));
        Assert.That(headerTexts, Does.Contain("Splatnost"));
        Assert.That(headerTexts, Does.Contain("Akce"));
    }

    // B-101: Číslo, Účastník and Splatnost sort the table by a click; the order is in the address next to ?tab=.
    [Test]
    public void SortableColumns_SortTheInvoices_AndKeepTheOrderInTheAddress()
    {
        var nav = _ctx.Services.GetRequiredService<NavigationManager>();
        nav.NavigateTo($"/organizer/camps/{TestCampId}?tab=invoices");
        _apiClient.InvoicesResult.Items = new List<CampInvoiceListItemResponse>
        {
            CreateInvoice(invoiceNumber: "20260002", firstName: "Jan", lastName: "Čermák", dueDate: new DateTime(2025, 7, 10)),
            CreateInvoice(invoiceNumber: "20260001", firstName: "Ivo", lastName: "Cibulka", dueDate: new DateTime(2025, 7, 20)),
            CreateInvoice(invoiceNumber: "20260003", firstName: "Ota", lastName: "Chalupa", dueDate: new DateTime(2025, 7, 1)),
        };
        var cut = Render();
        IEnumerable<string> Numbers() => cut.FindAll("tr[data-invoice-id] td:first-child").Select(td => td.TextContent.Trim());

        Assert.That(cut.FindAll("th[data-sort-key]").Select(th => th.GetAttribute("data-sort-key")), Is.EqualTo(new[] { "number", "participant", "due" }));

        cut.Find("th[data-sort-key='due'] button").Click();
        Assert.That(Numbers(), Is.EqualTo(new[] { "20260003", "20260002", "20260001" }));
        Assert.That(new Uri(nav.Uri).Query, Is.EqualTo("?tab=invoices&sort=due"));

        cut.Find("th[data-sort-key='participant'] button").Click();
        Assert.That(Numbers(), Is.EqualTo(new[] { "20260001", "20260002", "20260003" }), "Cibulka, Čermák, Chalupa");

        cut.Find("th[data-sort-key='number'] button").Click();
        cut.Find("th[data-sort-key='number'] button").Click();
        Assert.That(Numbers(), Is.EqualTo(new[] { "20260003", "20260002", "20260001" }));
        Assert.That(cut.Find("th[data-sort-key='number']").GetAttribute("aria-sort"), Is.EqualTo("descending"));
        Assert.That(new Uri(nav.Uri).Query, Is.EqualTo("?tab=invoices&sort=-number"));
    }

    [Test]
    public void SortFromTheAddress_IsApplied()
    {
        _ctx.Services.GetRequiredService<NavigationManager>().NavigateTo($"/organizer/camps/{TestCampId}/invoices?sort=-due");
        _apiClient.InvoicesResult.Items = new List<CampInvoiceListItemResponse>
        {
            CreateInvoice(invoiceNumber: "A", dueDate: new DateTime(2025, 7, 1)),
            CreateInvoice(invoiceNumber: "B", dueDate: new DateTime(2025, 7, 20)),
        };
        var cut = Render();

        Assert.That(cut.FindAll("tr[data-invoice-id] td:first-child").Select(td => td.TextContent.Trim()), Is.EqualTo(new[] { "B", "A" }));
    }

    // ============================================================
    // TABLE DATA
    // ============================================================

    [Test]
    public void RendersInvoiceNumber()
    {
        _apiClient.InvoicesResult.Items = new List<CampInvoiceListItemResponse>
        {
            CreateInvoice(invoiceNumber: "FAK-2024-001")
        };
        var cut = Render();
        Assert.That(cut.Markup, Does.Contain("FAK-2024-001"));
    }

    [TestCase("Jan", "Novák", "JN", "Jan Novák")]
    [TestCase("Jan", null, "J", "Jan")]
    [TestCase(null, "Novák", "?", "Novák")]
    [TestCase(null, null, "?", "—")]
    public void ParticipantCell_ShowsInitialsAndName(string? firstName, string? lastName, string initials, string name)
    {
        var id = Guid.NewGuid();
        _apiClient.InvoicesResult.Items = new List<CampInvoiceListItemResponse>
        {
            CreateInvoice(id: id, firstName: firstName, lastName: lastName)
        };
        var cut = Render();

        var row = cut.Find($"tr[data-invoice-id='{id}']");
        Assert.That(row.QuerySelector("[data-invoice-initials]")!.TextContent.Trim(), Is.EqualTo(initials));
        Assert.That(row.QuerySelector("[data-invoice-participant]")!.TextContent.Trim(), Is.EqualTo(name));
    }

    [Test]
    public void RendersAmount()
    {
        _apiClient.InvoicesResult.Items = new List<CampInvoiceListItemResponse>
        {
            CreateInvoice(amount: 1500.50m, currency: "CZK")
        };
        var cut = Render();
        // Czech formatting with haléře and the crown symbol: 1 500,50 Kč (non-breaking group separator)
        Assert.That(cut.Markup, Does.Contain("1\u00A0500,50\u00A0Kč"));
        Assert.That(cut.Markup, Does.Not.Contain("CZK"));
    }

    [Test]
    public void RendersDueDate()
    {
        _apiClient.InvoicesResult.Items = new List<CampInvoiceListItemResponse>
        {
            CreateInvoice(dueDate: new DateTime(2024, 6, 15))
        };
        var cut = Render();
        Assert.That(cut.Markup, Does.Contain("15.06.2024"));
    }

    [Test]
    public void RendersPaidDate_WhenPaid()
    {
        _apiClient.InvoicesResult.Items = new List<CampInvoiceListItemResponse>
        {
            CreateInvoice(status: InvoiceStatus.Paid, paidAt: new DateTime(2024, 6, 10))
        };
        var cut = Render();
        Assert.That(cut.Markup, Does.Contain("10.06.2024"));
    }

    // B-196: the column said "—" for a partially paid invoice although part of it was paid.
    [Test]
    public void PaidColumn_PartiallyPaid_ShowsThePaidPart()
    {
        var partialId = Guid.NewGuid();
        var paidId = Guid.NewGuid();
        _apiClient.InvoicesResult.Items =
        [
            PartiallyPaidInvoice(partialId),
            CreateInvoice(id: paidId, status: InvoiceStatus.Paid, paidAt: new DateTime(2024, 6, 10)),
        ];
        var cut = Render();

        string PaidOf(Guid id) => cut.Find($"tr[data-invoice-id='{id}'] [data-invoice-paid]").TextContent.Replace('\u00a0', ' ').Trim();
        Assert.Multiple(() =>
        {
            Assert.That(PaidOf(partialId), Is.EqualTo("1 000,00 Kč"));
            Assert.That(PaidOf(paidId), Is.EqualTo("10.06.2024"));
        });
    }

    [Test]
    public void RendersDash_WhenNotPaid()
    {
        _apiClient.InvoicesResult.Items = new List<CampInvoiceListItemResponse>
        {
            CreateInvoice(status: InvoiceStatus.Issued, paidAt: null)
        };
        var cut = Render();
        // Check that "—" appears in the paid column area
        var tds = cut.FindAll("td");
        var paidTd = tds.Where(td => td.TextContent.Trim() == "—").ToList();
        Assert.That(paidTd, Is.Not.Empty);
    }

    // The status labels also appear in the status filter and as a column header, so the label is read from the
    // row's own status cell.
    [TestCase(InvoiceStatus.Draft, true, "Koncept")]
    [TestCase(InvoiceStatus.Issued, true, "Vystaveno")]
    [TestCase(InvoiceStatus.Issued, false, "Vystaveno")]
    [TestCase(InvoiceStatus.Sent, true, "Odesláno")]
    [TestCase(InvoiceStatus.Paid, true, "Uhrazeno")]
    [TestCase(InvoiceStatus.Overdue, true, "Po splatnosti")]
    [TestCase(InvoiceStatus.Cancelled, true, "Stornováno")]
    public void RendersStatusPill_InTheInvoiceRow(InvoiceStatus status, bool isGenerated, string expectedLabel)
    {
        var id = Guid.NewGuid();
        _apiClient.InvoicesResult.Items = new List<CampInvoiceListItemResponse>
        {
            CreateInvoice(id: id, status: status, isGenerated: isGenerated)
        };
        var cut = Render();

        Assert.That(StatusOf(cut, id), Is.EqualTo(expectedLabel));
    }

    // The row says what the status filter says: each filter option is the word of the rows it selects (an issued invoice
    // was „Vygenerovaná“ / „Nahraná“ in the row but „Vystaveno“ in the filter).
    [TestCase(InvoiceStatus.Issued)]
    [TestCase(InvoiceStatus.Sent)]
    [TestCase(InvoiceStatus.Paid)]
    [TestCase(InvoiceStatus.Overdue)]
    [TestCase(InvoiceStatus.Cancelled)]
    public void StatusFilterOption_HasTheSameWordAsTheRowsItSelects(InvoiceStatus status)
    {
        var id = Guid.NewGuid();
        _apiClient.InvoicesResult.Items = new List<CampInvoiceListItemResponse>
        {
            CreateInvoice(id: id, status: status, isGenerated: true)
        };
        var cut = Render();

        var option = cut.FindAll("select").First().QuerySelectorAll("option").Single(o => o.GetAttribute("value") == status.ToString());

        Assert.That(StatusOf(cut, id), Is.EqualTo(option.TextContent.Trim()));
    }

    // How an issued invoice came to be stays visible, as a note next to the status.
    [TestCase(true, "Vygenerovaná")]
    [TestCase(false, "Nahraná")]
    public void IssuedInvoiceRow_ShowsTheOriginNextToTheStatus(bool isGenerated, string expectedOrigin)
    {
        var id = Guid.NewGuid();
        _apiClient.InvoicesResult.Items = new List<CampInvoiceListItemResponse>
        {
            CreateInvoice(id: id, status: InvoiceStatus.Issued, isGenerated: isGenerated)
        };
        var cut = Render();

        Assert.That(cut.Find($"tr[data-invoice-id='{id}'] [data-invoice-origin]").TextContent.Trim(), Is.EqualTo(expectedOrigin));
    }

    [Test]
    public void RendersDataInvoiceIdAttribute()
    {
        var invoiceId = Guid.NewGuid();
        _apiClient.InvoicesResult.Items = new List<CampInvoiceListItemResponse>
        {
            CreateInvoice(id: invoiceId)
        };
        var cut = Render();
        var rows = cut.FindAll("tr[data-invoice-id]");
        Assert.That(rows, Has.Count.EqualTo(1));
        Assert.That(rows[0].GetAttribute("data-invoice-id"), Is.EqualTo(invoiceId.ToString()));
    }

    [Test]
    public void RendersMultipleInvoices()
    {
        _apiClient.InvoicesResult.Items = new List<CampInvoiceListItemResponse>
        {
            CreateInvoice(invoiceNumber: "FAK-001"),
            CreateInvoice(invoiceNumber: "FAK-002"),
            CreateInvoice(invoiceNumber: "FAK-003")
        };
        var cut = Render();
        Assert.That(cut.Markup, Does.Contain("FAK-001"));
        Assert.That(cut.Markup, Does.Contain("FAK-002"));
        Assert.That(cut.Markup, Does.Contain("FAK-003"));
    }

    // ============================================================
    // ACTION BUTTONS VISIBILITY
    // ============================================================

    [Test]
    public void ShowsAllActions_ForIssuedInvoice()
    {
        _apiClient.InvoicesResult.Items = new List<CampInvoiceListItemResponse>
        {
            CreateInvoice(status: InvoiceStatus.Issued)
        };
        var cut = Render();
        OpenRowMenus(cut);
        var buttons = cut.FindAll("button[title]");
        var titles = buttons.Select(b => b.GetAttribute("title")).ToList();

        Assert.That(titles, Does.Contain("Stáhnout PDF"));
        Assert.That(titles, Does.Contain("Odeslat e-mailem"));
        Assert.That(titles, Does.Contain("Zaznamenat platbu"));
        Assert.That(titles, Does.Contain("Stornovat"));
        Assert.That(titles, Does.Not.Contain("Odeslat upomínku"));
    }

    [Test]
    public void ShowsOnlyDownload_ForPaidInvoice()
    {
        _apiClient.InvoicesResult.Items = new List<CampInvoiceListItemResponse>
        {
            CreateInvoice(status: InvoiceStatus.Paid)
        };
        var cut = Render();
        OpenRowMenus(cut);
        var buttons = cut.FindAll("button[title]");
        var titles = buttons.Select(b => b.GetAttribute("title")).ToList();

        Assert.That(titles, Does.Contain("Stáhnout PDF"));
        Assert.That(titles, Does.Not.Contain("Odeslat e-mailem"));
        Assert.That(titles, Does.Not.Contain("Zaznamenat platbu"));
        Assert.That(titles, Does.Not.Contain("Stornovat"));
        Assert.That(titles, Does.Not.Contain("Odeslat upomínku"));
    }

    [Test]
    public void ShowsOnlyDownload_ForCancelledInvoice()
    {
        _apiClient.InvoicesResult.Items = new List<CampInvoiceListItemResponse>
        {
            CreateInvoice(status: InvoiceStatus.Cancelled)
        };
        var cut = Render();
        OpenRowMenus(cut);
        var buttons = cut.FindAll("button[title]");
        var titles = buttons.Select(b => b.GetAttribute("title")).ToList();

        Assert.That(titles, Does.Contain("Stáhnout PDF"));
        Assert.That(titles, Does.Not.Contain("Odeslat e-mailem"));
        Assert.That(titles, Does.Not.Contain("Zaznamenat platbu"));
        Assert.That(titles, Does.Not.Contain("Stornovat"));
        Assert.That(titles, Does.Not.Contain("Odeslat upomínku"));
    }

    // B-172: the server refuses to send an overdue invoice ("Nelze odeslat fakturu po splatnosti."); the row offered it.
    [Test]
    public void ShowsActions_ForOverdueInvoice_TheReminderNotTheSend()
    {
        _apiClient.InvoicesResult.Items = new List<CampInvoiceListItemResponse>
        {
            CreateInvoice(status: InvoiceStatus.Overdue)
        };
        var cut = Render();
        OpenRowMenus(cut);
        var buttons = cut.FindAll("button[title]");
        var titles = buttons.Select(b => b.GetAttribute("title")).ToList();

        Assert.That(titles, Does.Contain("Stáhnout PDF"));
        Assert.That(titles, Does.Not.Contain("Odeslat e-mailem"));
        Assert.That(titles, Does.Contain("Zaznamenat platbu"));
        Assert.That(titles, Does.Contain("Stornovat"));
        Assert.That(titles, Does.Contain("Odeslat upomínku"));
    }

    // B-103: six icons took a third of the table. Download, send and payment stay in the row; preview, reminder, cancel
    // and refund are in the row's ⋯ menu, with the same titles, which exist only while it is open.
    [Test]
    public void RowActions_ThreeInTheRow_TheRestInTheMoreMenu()
    {
        var id = Guid.NewGuid();
        _apiClient.InvoicesResult.Items = [CreateInvoice(id: id, status: InvoiceStatus.Sent)];
        var cut = Render();

        var row = $"tr[data-invoice-id='{id}']";
        var inRow = cut.FindAll($"{row} [data-sticky-actions] button[title]").Select(b => b.GetAttribute("title")).ToList();
        Assert.Multiple(() =>
        {
            Assert.That(inRow, Is.EqualTo(new[] { "Stáhnout PDF", "Odeslat e-mailem", "Zaznamenat platbu", "Další akce" }));
            Assert.That(cut.Find($"{row} [data-invoice-more]").GetAttribute("aria-haspopup"), Is.EqualTo("menu"));
            Assert.That(cut.FindAll($"{row} [role='menuitem']"), Is.Empty, "closed: the items are not in the page");
        });

        cut.Find($"{row} [data-invoice-more]").Click(new MouseEventArgs { Detail = 1 });

        var items = cut.FindAll($"{row} [role='menuitem']");
        Assert.Multiple(() =>
        {
            Assert.That(items.Select(i => i.QuerySelector("span:last-child")!.TextContent.Trim()), Is.EqualTo(new[] { "Náhled PDF", "Odeslat upomínku", "Stornovat" }));
            Assert.That(items.Select(i => i.GetAttribute("title")), Is.EqualTo(new[] { "Náhled PDF", "Odeslat upomínku", "Stornovat" }));
            Assert.That(items[0].HasAttribute("data-preview-btn") && items[1].HasAttribute("data-reminder-btn"), Is.True);
            Assert.That(cut.Find("[data-invoice-menu] [role='menu']").ClassList, Does.Contain("fixed"), "placed by script, not clipped by the table");
        });
        Assert.That(_ctx.JSInterop.Invocations.Count(i => i.Identifier == "Tabormat.placeMenu"), Is.EqualTo(1));
    }

    // A menu item works as the button did: Stornovat opens the cancel dialog and the menu closes.
    [Test]
    public void RowMenu_Stornovat_OpensTheCancelDialog_AndClosesTheMenu()
    {
        var id = Guid.NewGuid();
        _apiClient.InvoicesResult.Items = [CreateInvoice(id: id, status: InvoiceStatus.Issued)];
        var cut = Render();

        cut.Find($"tr[data-invoice-id='{id}'] [data-invoice-more]").Click(new MouseEventArgs { Detail = 1 });
        cut.Find($"tr[data-invoice-id='{id}'] [role='menuitem'][title='Stornovat']").Click();

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-inv-cancel-modal]"), Has.Count.EqualTo(1));
            Assert.That(cut.FindAll("[role='menu']"), Is.Empty);
            Assert.That(cut.Find("[data-invoice-more]").GetAttribute("aria-expanded"), Is.EqualTo("false"));
        });
    }

    // The menu is built from the invoice as it is now: after a send in the row it offers the reminder.
    [Test]
    public void RowMenu_FollowsTheInvoice_AfterASendInTheRow()
    {
        var id = Guid.NewGuid();
        _apiClient.InvoicesResult.Items = [CreateInvoice(id: id, status: InvoiceStatus.Issued)];
        _apiClient.SendResult = new SendInvoiceResponse { InvoiceId = id, Status = InvoiceStatus.Sent };
        var cut = Render();

        cut.Find($"tr[data-invoice-id='{id}'] button[title='Odeslat e-mailem']").Click();
        cut.Find($"tr[data-invoice-id='{id}'] [data-invoice-more]").Click(new MouseEventArgs { Detail = 1 });

        Assert.That(cut.FindAll($"tr[data-invoice-id='{id}'] [role='menuitem']").Select(i => i.GetAttribute("title")),
            Does.Contain("Odeslat upomínku"));
    }

    // ============================================================
    // REMINDER BUTTON
    // ============================================================

    [Test]
    public void ReminderButton_ShownForSentInvoice()
    {
        _apiClient.InvoicesResult.Items = new List<CampInvoiceListItemResponse>
        {
            CreateInvoice(status: InvoiceStatus.Sent)
        };
        var cut = Render();
        OpenRowMenus(cut);
        var buttons = cut.FindAll("button[title]");
        var titles = buttons.Select(b => b.GetAttribute("title")).ToList();

        Assert.That(titles, Does.Contain("Odeslat upomínku"));
    }

    [Test]
    public void ReminderButton_NotShownForDraftInvoice()
    {
        _apiClient.InvoicesResult.Items = new List<CampInvoiceListItemResponse>
        {
            CreateInvoice(status: InvoiceStatus.Draft)
        };
        var cut = Render();
        OpenRowMenus(cut);
        var buttons = cut.FindAll("button[title]");
        var titles = buttons.Select(b => b.GetAttribute("title")).ToList();

        Assert.That(titles, Does.Not.Contain("Odeslat upomínku"));
    }

    [Test]
    public async Task ReminderButton_Click_CallsSendReminderAsync()
    {
        var invoiceId = Guid.NewGuid();
        _apiClient.InvoicesResult.Items = new List<CampInvoiceListItemResponse>
        {
            CreateInvoice(id: invoiceId, status: InvoiceStatus.Overdue)
        };
        var cut = Render();
        OpenRowMenus(cut);
        var reminderBtn = cut.Find("[data-reminder-btn]");
        await cut.InvokeAsync(() => reminderBtn.Click());

        Assert.That(_apiClient.LastSendReminderInvoiceId, Is.EqualTo(invoiceId));
    }

    [Test]
    public async Task ReminderButton_Success_ShowsSuccessToast()
    {
        _apiClient.InvoicesResult.Items = new List<CampInvoiceListItemResponse>
        {
            CreateInvoice(status: InvoiceStatus.Overdue)
        };
        var cut = Render();
        OpenRowMenus(cut);
        var reminderBtn = cut.Find("[data-reminder-btn]");
        await cut.InvokeAsync(() => reminderBtn.Click());

        Assert.That(_notificationService.LastSuccessMessage, Is.EqualTo("Upomínka byla odeslána."));
    }

    [Test]
    public async Task ReminderButton_Error_ShowsErrorToast()
    {
        _apiClient.InvoicesResult.Items = new List<CampInvoiceListItemResponse>
        {
            CreateInvoice(status: InvoiceStatus.Overdue)
        };
        _apiClient.SendReminderException = new Exception("fail");
        var cut = Render();
        OpenRowMenus(cut);
        var reminderBtn = cut.Find("[data-reminder-btn]");
        await cut.InvokeAsync(() => reminderBtn.Click());

        Assert.That(_notificationService.LastErrorMessage, Is.EqualTo("Odeslání upomínky se nezdařilo."));
    }

    // ============================================================
    // DOWNLOAD PDF ACTION
    // ============================================================

    [Test]
    public void DownloadPdf_CallsFileDownloadService()
    {
        var invoiceId = Guid.NewGuid();
        _apiClient.InvoicesResult.Items = new List<CampInvoiceListItemResponse>
        {
            CreateInvoice(id: invoiceId, status: InvoiceStatus.Issued, invoiceNumber: "INV-001")
        };
        var cut = Render();

        var downloadBtn = cut.FindAll("button[title='Stáhnout PDF']").First();
        downloadBtn.Click();

        Assert.That(_fileDownloadService.LastUrl, Does.Contain($"api/Invoices/{invoiceId}/file"));
    }

    [Test]
    public void DownloadPdf_ShowsSuccessToast()
    {
        _apiClient.InvoicesResult.Items = new List<CampInvoiceListItemResponse>
        {
            CreateInvoice(status: InvoiceStatus.Issued)
        };
        var cut = Render();

        var downloadBtn = cut.FindAll("button[title='Stáhnout PDF']").First();
        downloadBtn.Click();

        Assert.That(_notificationService.LastSuccessMessage, Is.EqualTo("PDF bylo staženo."));
    }

    [Test]
    public void DownloadPdf_ShowsErrorToast_OnFailure()
    {
        _apiClient.InvoicesResult.Items = new List<CampInvoiceListItemResponse>
        {
            CreateInvoice(status: InvoiceStatus.Issued)
        };
        _fileDownloadService.ShouldThrow = new Exception("fail");
        var cut = Render();

        var downloadBtn = cut.FindAll("button[title='Stáhnout PDF']").First();
        downloadBtn.Click();

        Assert.That(_notificationService.LastErrorMessage, Is.EqualTo("Nastala neočekávaná chyba. Zkuste to prosím znovu."));
    }

    // ============================================================
    // SEND EMAIL ACTION
    // ============================================================

    [Test]
    public void SendEmail_CallsApi()
    {
        var invoiceId = Guid.NewGuid();
        _apiClient.InvoicesResult.Items = new List<CampInvoiceListItemResponse>
        {
            CreateInvoice(id: invoiceId, status: InvoiceStatus.Issued)
        };
        var cut = Render();

        var sendBtn = cut.FindAll("button[title='Odeslat e-mailem']").First();
        sendBtn.Click();

        Assert.That(_apiClient.LastSendInvoiceId, Is.EqualTo(invoiceId));
    }

    [Test]
    public void SendEmail_ShowsSuccessToast()
    {
        _apiClient.InvoicesResult.Items = new List<CampInvoiceListItemResponse>
        {
            CreateInvoice(status: InvoiceStatus.Issued)
        };
        var cut = Render();

        var sendBtn = cut.FindAll("button[title='Odeslat e-mailem']").First();
        sendBtn.Click();

        Assert.That(_notificationService.LastSuccessMessage, Is.EqualTo("Faktura byla odeslána e-mailem."));
    }

    [Test]
    public void SendEmail_UpdatesStatusInTheRow()
    {
        var id = Guid.NewGuid();
        _apiClient.InvoicesResult.Items = new List<CampInvoiceListItemResponse>
        {
            CreateInvoice(id: id, status: InvoiceStatus.Issued)
        };
        _apiClient.SendResult = new SendInvoiceResponse { Status = InvoiceStatus.Sent };
        var cut = Render();
        Assert.That(StatusOf(cut, id), Is.EqualTo("Vystaveno"));

        cut.FindAll("button[title='Odeslat e-mailem']").First().Click();

        Assert.That(StatusOf(cut, id), Is.EqualTo("Odesláno"));
    }

    private static IEnumerable<TestCaseData> SendErrors()
    {
        yield return new TestCaseData(
                new ApiException<ProblemDetails>("Error", 400, null!, null!, new ProblemDetails { Detail = "Faktura nemá soubor" }, null!),
                "Faktura nemá soubor")
            .SetArgDisplayNames("ApiException with detail");
        yield return new TestCaseData(new Exception("fail"), "Odeslání faktury se nezdařilo.")
            .SetArgDisplayNames("unexpected exception");
    }

    [TestCaseSource(nameof(SendErrors))]
    public void SendEmail_ShowsErrorToast(Exception error, string expectedMessage)
    {
        var id = Guid.NewGuid();
        _apiClient.InvoicesResult.Items = new List<CampInvoiceListItemResponse> { CreateInvoice(id: id, status: InvoiceStatus.Issued) };
        _apiClient.SendException = error;
        var cut = Render();

        cut.FindAll("button[title='Odeslat e-mailem']").First().Click();

        Assert.That(_notificationService.LastErrorMessage, Is.EqualTo(expectedMessage));
        Assert.That(StatusOf(cut, id), Is.EqualTo("Vystaveno"), "a failed send keeps the status");
    }

    // Regression: the API answers send / reminder errors as { "error": "…" } – NSwag keeps it in ProblemDetails.Extensions
    // (Detail is null), so reading Detail showed the generic text instead of the reason.
    [Test]
    public void SendEmail_ServiceError_ShowsServerReason()
    {
        const string reason = "Rodiči nelze odeslat e-mail: jeho účet byl smazán nebo nemá platnou e-mailovou adresu.";
        _apiClient.InvoicesResult.Items = new List<CampInvoiceListItemResponse> { CreateInvoice(status: InvoiceStatus.Issued) };
        _apiClient.SendException = TestDoubles.ApiErrorResponses.ServiceError(400, reason);
        var cut = Render();

        cut.FindAll("button[title='Odeslat e-mailem']").First().Click();

        Assert.That(_notificationService.LastErrorMessage, Is.EqualTo(reason));
    }

    [Test]
    public async Task ReminderButton_ServiceError_ShowsServerReason()
    {
        const string reason = "Upomínku lze odeslat jen k odeslané faktuře nebo faktuře po splatnosti.";
        _apiClient.InvoicesResult.Items = new List<CampInvoiceListItemResponse> { CreateInvoice(status: InvoiceStatus.Overdue) };
        _apiClient.SendReminderException = TestDoubles.ApiErrorResponses.ServiceError(400, reason);
        var cut = Render();

        OpenRowMenus(cut);
        await cut.InvokeAsync(() => cut.Find("[data-reminder-btn]").Click());

        Assert.That(_notificationService.LastErrorMessage, Is.EqualTo(reason));
    }

    [Test]
    public void PreviewModal_SendButton_ServiceError_ShowsServerReason()
    {
        const string reason = "Rodiči nelze odeslat e-mail: jeho účet byl smazán nebo nemá platnou e-mailovou adresu.";
        _apiClient.InvoicesResult.Items = new List<CampInvoiceListItemResponse> { CreateInvoice(status: InvoiceStatus.Issued) };
        _apiClient.SendException = TestDoubles.ApiErrorResponses.ServiceError(400, reason);
        var cut = Render();

        OpenRowMenus(cut);
        cut.FindAll("button[title='Náhled PDF']").First().Click();
        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[data-preview-send-btn]"), Has.Count.EqualTo(1)));
        cut.Find("[data-preview-send-btn]").Click();

        cut.WaitForAssertion(() => Assert.That(_notificationService.LastErrorMessage, Is.EqualTo(reason)));
    }

    // ============================================================
    // PREVIEW PDF MODAL
    // ============================================================

    [Test]
    public void PreviewButton_IsVisibleForAllInvoices()
    {
        _apiClient.InvoicesResult.Items = new List<CampInvoiceListItemResponse>
        {
            CreateInvoice(status: InvoiceStatus.Issued),
            CreateInvoice(status: InvoiceStatus.Cancelled, invoiceNumber: "FAK-2024-002"),
            CreateInvoice(status: InvoiceStatus.Paid, invoiceNumber: "FAK-2024-003")
        };
        var cut = Render();

        OpenRowMenus(cut);
        var previewButtons = cut.FindAll("button[title='Náhled PDF']");
        Assert.That(previewButtons, Has.Count.EqualTo(3));
    }

    [Test]
    public void PreviewButton_OpensModal_WithLoadingStatusUntilThePdfArrives()
    {
        var invoiceId = Guid.NewGuid();
        _apiClient.InvoicesResult.Items = new List<CampInvoiceListItemResponse>
        {
            CreateInvoice(id: invoiceId, status: InvoiceStatus.Issued, invoiceNumber: "FAK-2024-010")
        };
        var previewGate = HoldThePreviewPdf();
        var cut = Render();

        OpenRowMenus(cut);
        cut.FindAll("button[title='Náhled PDF']").First().Click();

        var modal = cut.Find("[data-preview-modal]");
        Assert.That(modal.TextContent, Does.Contain("Náhled faktury"));
        Assert.That(modal.TextContent, Does.Contain("FAK-2024-010"));
        Assert.That(modal.QuerySelector("[data-preview-loading]")!.TextContent.Trim(), Is.EqualTo("Načítání náhledu..."));
        Assert.That(modal.QuerySelectorAll("[data-preview-iframe]"), Is.Empty);

        previewGate.SetResult();

        cut.WaitForState(() => cut.FindAll("[data-preview-modal] [data-preview-iframe]").Count == 1);
        Assert.That(cut.FindAll("[data-preview-loading]"), Is.Empty);
    }

    [Test]
    public async Task PreviewModal_ShowsPdfIframe_AfterLoad()
    {
        var invoiceId = Guid.NewGuid();
        _apiClient.InvoicesResult.Items = new List<CampInvoiceListItemResponse>
        {
            CreateInvoice(id: invoiceId, status: InvoiceStatus.Issued)
        };
        _httpHandler.RespondBytes(PdfBytes, "application/pdf");
        var cut = Render();

        OpenRowMenus(cut);
        var previewBtn = cut.FindAll("button[title='Náhled PDF']").First();
        previewBtn.Click();

        cut.WaitForAssertion(() =>
        {
            var iframe = cut.Find("[data-preview-iframe]");
            Assert.That(iframe, Is.Not.Null);
            Assert.That(iframe.GetAttribute("src"), Does.StartWith("data:application/pdf;base64,"));
        });
    }

    [Test]
    public async Task PreviewModal_ShowsError_OnHttpFailure()
    {
        var invoiceId = Guid.NewGuid();
        _apiClient.InvoicesResult.Items = new List<CampInvoiceListItemResponse>
        {
            CreateInvoice(id: invoiceId, status: InvoiceStatus.Issued)
        };
        _httpHandler.Respond(HttpStatusCode.NotFound);
        var cut = Render();

        OpenRowMenus(cut);
        var previewBtn = cut.FindAll("button[title='Náhled PDF']").First();
        previewBtn.Click();

        cut.WaitForAssertion(() =>
        {
            Assert.That(cut.Markup, Does.Contain("data-preview-error"));
            Assert.That(cut.Markup, Does.Contain("Nepodařilo se načíst náhled faktury."));
        });
    }

    [Test]
    public async Task PreviewModal_ShowsError_OnNetworkException()
    {
        var invoiceId = Guid.NewGuid();
        _apiClient.InvoicesResult.Items = new List<CampInvoiceListItemResponse>
        {
            CreateInvoice(id: invoiceId, status: InvoiceStatus.Issued)
        };
        _httpHandler.Throw(new HttpRequestException("Network error"));
        var cut = Render();

        OpenRowMenus(cut);
        var previewBtn = cut.FindAll("button[title='Náhled PDF']").First();
        previewBtn.Click();

        cut.WaitForAssertion(() =>
        {
            Assert.That(cut.Markup, Does.Contain("data-preview-error"));
            Assert.That(cut.Markup, Does.Contain("Nepodařilo se připojit k serveru."));
        });
    }

    [Test]
    public async Task PreviewModal_CloseButton_ClosesModal()
    {
        _apiClient.InvoicesResult.Items = new List<CampInvoiceListItemResponse>
        {
            CreateInvoice(status: InvoiceStatus.Issued)
        };
        var cut = Render();

        OpenRowMenus(cut);
        cut.FindAll("button[title='Náhled PDF']").First().Click();
        cut.WaitForAssertion(() => Assert.That(cut.Markup, Does.Contain("data-preview-modal")));

        var closeBtn = cut.FindAll("[data-preview-modal] button").First(b => b.TextContent.Trim() == "Zavřít");
        closeBtn.Click();

        Assert.That(cut.Markup, Does.Not.Contain("data-preview-modal"));
    }

    [Test]
    public async Task PreviewModal_SendButton_VisibleForIssuedInvoice()
    {
        _apiClient.InvoicesResult.Items = new List<CampInvoiceListItemResponse>
        {
            CreateInvoice(status: InvoiceStatus.Issued)
        };
        var cut = Render();

        OpenRowMenus(cut);
        cut.FindAll("button[title='Náhled PDF']").First().Click();

        cut.WaitForAssertion(() =>
        {
            var sendBtn = cut.FindAll("[data-preview-send-btn]");
            Assert.That(sendBtn, Has.Count.EqualTo(1));
        });
    }

    [Test]
    public async Task PreviewModal_SendButton_HiddenForPaidInvoice()
    {
        _apiClient.InvoicesResult.Items = new List<CampInvoiceListItemResponse>
        {
            CreateInvoice(status: InvoiceStatus.Paid)
        };
        var cut = Render();

        OpenRowMenus(cut);
        cut.FindAll("button[title='Náhled PDF']").First().Click();

        cut.WaitForAssertion(() =>
        {
            Assert.That(cut.Markup, Does.Contain("data-preview-modal"));
            var sendBtns = cut.FindAll("[data-preview-send-btn]");
            Assert.That(sendBtns, Has.Count.EqualTo(0));
        });
    }

    // B-172: the preview offered "Odeslat e-mailem" for an overdue invoice, which the server refuses.
    [Test]
    public void PreviewModal_SendButton_HiddenForOverdueInvoice()
    {
        _apiClient.InvoicesResult.Items = new List<CampInvoiceListItemResponse> { CreateInvoice(status: InvoiceStatus.Overdue) };
        var cut = Render();

        OpenRowMenus(cut);
        cut.FindAll("button[title='Náhled PDF']").First().Click();

        cut.WaitForAssertion(() =>
        {
            Assert.That(cut.FindAll("[data-preview-modal]"), Has.Count.EqualTo(1));
            Assert.That(cut.FindAll("[data-preview-send-btn]"), Is.Empty);
        });
    }

    [Test]
    public async Task PreviewModal_SendButton_HiddenForCancelledInvoice()
    {
        _apiClient.InvoicesResult.Items = new List<CampInvoiceListItemResponse>
        {
            CreateInvoice(status: InvoiceStatus.Cancelled)
        };
        var cut = Render();

        OpenRowMenus(cut);
        cut.FindAll("button[title='Náhled PDF']").First().Click();

        cut.WaitForAssertion(() =>
        {
            Assert.That(cut.Markup, Does.Contain("data-preview-modal"));
            var sendBtns = cut.FindAll("[data-preview-send-btn]");
            Assert.That(sendBtns, Has.Count.EqualTo(0));
        });
    }

    [Test]
    public async Task PreviewModal_SendButton_SendsEmail_AndClosesModal()
    {
        var invoiceId = Guid.NewGuid();
        _apiClient.InvoicesResult.Items = new List<CampInvoiceListItemResponse>
        {
            CreateInvoice(id: invoiceId, status: InvoiceStatus.Issued)
        };
        _apiClient.SendResult = new SendInvoiceResponse { Status = InvoiceStatus.Sent };
        var cut = Render();

        OpenRowMenus(cut);
        cut.FindAll("button[title='Náhled PDF']").First().Click();

        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[data-preview-send-btn]"), Has.Count.EqualTo(1)));

        cut.Find("[data-preview-send-btn]").Click();

        cut.WaitForAssertion(() =>
        {
            Assert.That(_apiClient.LastSendInvoiceId, Is.EqualTo(invoiceId));
            Assert.That(_notificationService.LastSuccessMessage, Is.EqualTo("Faktura byla odeslána e-mailem."));
            Assert.That(cut.Markup, Does.Not.Contain("data-preview-modal"));
        });
    }

    [Test]
    public async Task PreviewModal_SendButton_ShowsError_OnApiException()
    {
        _apiClient.InvoicesResult.Items = new List<CampInvoiceListItemResponse>
        {
            CreateInvoice(status: InvoiceStatus.Issued)
        };
        _apiClient.SendException = new ApiException<ProblemDetails>(
            "Error", 400, null!, null!, new ProblemDetails { Detail = "Faktura nemá soubor" }, null!);
        var cut = Render();

        OpenRowMenus(cut);
        cut.FindAll("button[title='Náhled PDF']").First().Click();
        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[data-preview-send-btn]"), Has.Count.EqualTo(1)));

        cut.Find("[data-preview-send-btn]").Click();

        cut.WaitForAssertion(() =>
        {
            Assert.That(_notificationService.LastErrorMessage, Is.EqualTo("Faktura nemá soubor"));
        });
    }

    [Test]
    public async Task PreviewModal_FetchesPdf_WithCorrectUrl()
    {
        var invoiceId = Guid.NewGuid();
        _apiClient.InvoicesResult.Items = new List<CampInvoiceListItemResponse>
        {
            CreateInvoice(id: invoiceId, status: InvoiceStatus.Issued)
        };
        var cut = Render();

        OpenRowMenus(cut);
        cut.FindAll("button[title='Náhled PDF']").First().Click();

        cut.WaitForAssertion(() =>
        {
            Assert.That(_httpHandler.Requests.Last().Uri!.ToString(), Does.Contain($"api/Invoices/{invoiceId}/file"));
        });
    }

    // ============================================================
    // REFUND
    // ============================================================

    [Test]
    public void RefundButton_ShownOnlyForPaidInvoice()
    {
        var paidId = Guid.NewGuid();
        _apiClient.InvoicesResult.Items = new List<CampInvoiceListItemResponse>
        {
            CreateInvoice(id: paidId, status: InvoiceStatus.Paid, invoiceNumber: "FAK-2024-001"),
            CreateInvoice(status: InvoiceStatus.Sent, invoiceNumber: "FAK-2024-002"),
            CreateInvoice(status: InvoiceStatus.Cancelled, invoiceNumber: "FAK-2024-003")
        };
        var cut = Render();

        OpenRowMenus(cut);
        var buttons = cut.FindAll("button[title='Vrátit platbu']");
        Assert.That(buttons, Has.Count.EqualTo(1));
        Assert.That(buttons[0].Closest("tr")!.GetAttribute("data-invoice-id"), Is.EqualTo(paidId.ToString()));
    }

    // Regression: a refund existed only as POST api/invoices/{id}/refund; the organizer had no way to record one.
    [Test]
    public void Refund_Confirm_RefundsPaidInvoiceAndReloadsList()
    {
        var invoiceId = Guid.NewGuid();
        _apiClient.InvoicesResult.Items = new List<CampInvoiceListItemResponse>
        {
            CreateInvoice(id: invoiceId, status: InvoiceStatus.Paid, invoiceNumber: "FAK-2024-001", amount: 1500m)
        };
        _apiClient.RefundInvoiceStatusAfter = InvoiceStatus.Sent;
        var cut = Render();

        OpenRowMenus(cut);
        cut.Find("button[title='Vrátit platbu']").Click();
        var amount = 1500m.ToString("N2", System.Globalization.CultureInfo.GetCultureInfo("cs-CZ"));
        Assert.That(cut.Find("[data-refund-summary]").TextContent.Trim(),
            Is.EqualTo($"Faktura FAK-2024-001: zaznamená se vrácení celé uhrazené částky {amount}\u00A0Kč."));
        cut.Find("[data-refund-dialog] textarea").Input("Storno účasti.");
        cut.Find("[data-refund-confirm]").Click();

        cut.WaitForAssertion(() => Assert.That(StatusOf(cut, invoiceId), Is.EqualTo("Odesláno")));
        OpenRowMenus(cut);
        Assert.That(cut.FindAll("button[title='Vrátit platbu']"), Is.Empty);
        Assert.Multiple(() =>
        {
            Assert.That(_apiClient.LastRefundInvoiceId, Is.EqualTo(invoiceId));
            Assert.That(_apiClient.LastRefundRequest!.RefundReason, Is.EqualTo("Storno účasti."));
            Assert.That(_notificationService.LastSuccessMessage, Is.EqualTo("Vrácení platby bylo zaznamenáno."));
            Assert.That(_apiClient.InvoicesCallCount, Is.EqualTo(2), "the list is reloaded after the refund");
            Assert.That(cut.FindAll("[data-refund-dialog]"), Is.Empty);
        });
    }

    [Test]
    public void Refund_Cancel_ClosesDialogWithoutCallingApi()
    {
        _apiClient.InvoicesResult.Items = new List<CampInvoiceListItemResponse> { CreateInvoice(status: InvoiceStatus.Paid) };
        var cut = Render();

        OpenRowMenus(cut);
        cut.Find("button[title='Vrátit platbu']").Click();
        cut.FindAll("[role='dialog'] button").Single(b => b.TextContent.Trim() == "Zrušit").Click();

        Assert.That(cut.FindAll("[data-refund-dialog]"), Is.Empty);
        Assert.That(_apiClient.LastRefundInvoiceId, Is.Null);
    }

    // ============================================================
    // PAYMENT MODAL
    // ============================================================

    [Test]
    public void PaymentButton_OpensModal()
    {
        _apiClient.InvoicesResult.Items = new List<CampInvoiceListItemResponse>
        {
            CreateInvoice(status: InvoiceStatus.Issued, invoiceNumber: "FAK-2024-001")
        };
        var cut = Render();

        var dialog = OpenModal(cut, "button[title='Zaznamenat platbu']");

        Assert.That(dialog.QuerySelector("h3")!.TextContent.Trim(), Is.EqualTo("Zaznamenat platbu"));
        Assert.That(dialog.TextContent, Does.Contain("Faktura: FAK-2024-001"));
        Assert.That(dialog.QuerySelector("label")!.TextContent.Trim(), Is.EqualTo("Částka (Kč)"));
    }

    [Test]
    public void PaymentModal_PrefillsAmount()
    {
        _apiClient.InvoicesResult.Items = new List<CampInvoiceListItemResponse>
        {
            CreateInvoice(status: InvoiceStatus.Issued, amount: 2500m)
        };
        var cut = Render();

        var payBtn = cut.FindAll("button[title='Zaznamenat platbu']").First();
        payBtn.Click();

        var input = cut.Find("input[type='number']");
        Assert.That(input.GetAttribute("value"), Does.Contain("2500"));
    }

    [Test]
    public void PaymentModal_CanClose()
    {
        _apiClient.InvoicesResult.Items = new List<CampInvoiceListItemResponse>
        {
            CreateInvoice(status: InvoiceStatus.Issued)
        };
        var cut = Render();

        var payBtn = cut.FindAll("button[title='Zaznamenat platbu']").First();
        payBtn.Click();
        Assert.That(cut.Markup, Does.Contain("Zaznamenat platbu"));

        // Click cancel
        var cancelBtn = cut.FindAll("button").First(b => b.TextContent.Trim() == "Zrušit");
        cancelBtn.Click();

        // Modal should be closed — no dialog role
        var dialogs = cut.FindAll("[role='dialog']");
        Assert.That(dialogs, Has.Count.EqualTo(0));
    }

    [Test]
    public void PaymentModal_CallsApi_WithAmount()
    {
        var invoiceId = Guid.NewGuid();
        _apiClient.InvoicesResult.Items = new List<CampInvoiceListItemResponse>
        {
            CreateInvoice(id: invoiceId, status: InvoiceStatus.Issued, amount: 1000m)
        };
        _apiClient.PaymentsResult = new RecordPaymentResponse { Status = PaymentStatus.Paid, PaidAt = TestClock.PragueJustAfterMidnight.UtcDateTime, InvoiceStatus = InvoiceStatus.Paid, InvoicePaidAt = TestClock.PragueJustAfterMidnight.UtcDateTime };
        var cut = Render();

        var payBtn = cut.FindAll("button[title='Zaznamenat platbu']").First();
        payBtn.Click();

        // Submit the payment
        var submitBtn = cut.FindAll("button").First(b => b.TextContent.Trim() == "Zaznamenat platbu");
        submitBtn.Click();

        Assert.That(_apiClient.LastPaymentsInvoiceId, Is.EqualTo(invoiceId));
        Assert.That(_apiClient.LastPaymentsRequest?.Amount, Is.EqualTo(1000m));
    }

    // A partial payment: the organizer overwrites the prefilled invoice amount.
    [Test]
    public void PaymentModal_SendsTheEditedAmount()
    {
        var invoiceId = Guid.NewGuid();
        _apiClient.InvoicesResult.Items = new List<CampInvoiceListItemResponse>
        {
            CreateInvoice(id: invoiceId, status: InvoiceStatus.Issued, amount: 1000m)
        };
        var cut = Render();

        OpenModal(cut, "button[title='Zaznamenat platbu']");
        cut.Find("[role='dialog'] input[type='number']").Change("400");
        cut.FindAll("[role='dialog'] button").Single(b => b.TextContent.Trim() == "Zaznamenat platbu").Click();

        Assert.That(_apiClient.LastPaymentsInvoiceId, Is.EqualTo(invoiceId));
        Assert.That(_apiClient.LastPaymentsRequest!.Amount, Is.EqualTo(400m));
    }

    [TestCase("0")]
    [TestCase("-5")]
    public void PaymentModal_NonPositiveAmount_DisablesSubmitAndRecordsNothing(string amount)
    {
        _apiClient.InvoicesResult.Items = new List<CampInvoiceListItemResponse>
        {
            CreateInvoice(status: InvoiceStatus.Issued, amount: 1000m)
        };
        var cut = Render();

        OpenModal(cut, "button[title='Zaznamenat platbu']");
        cut.Find("[role='dialog'] input[type='number']").Change(amount);
        var submit = cut.FindAll("[role='dialog'] button").Single(b => b.TextContent.Trim() == "Zaznamenat platbu");
        Assert.That(submit.HasAttribute("disabled"), Is.True);
        submit.Click();

        Assert.That(_apiClient.LastPaymentsInvoiceId, Is.Null);
        Assert.That(cut.FindAll("[role='dialog']"), Has.Count.EqualTo(1), "the dialog stays open");
    }

    // ============================================================
    // PARTIAL PAYMENTS (D-053)
    // ============================================================

    private static CampInvoiceListItemResponse PartiallyPaidInvoice(Guid id, InvoiceStatus status = InvoiceStatus.PartiallyPaid) =>
        new()
        {
            Id = id,
            InvoiceNumber = "FAK-2024-007",
            ChildFirstName = "Test",
            ChildLastName = "Účastník",
            Amount = 3000m,
            PaidAmount = 1000m,
            AmountDue = 2000m,
            Currency = "CZK",
            Status = status,
            DueDate = new DateTime(2024, 7, 1),
            SentAt = new DateTime(2024, 6, 1),
            ApplicationId = Guid.NewGuid(),
            IsGenerated = true,
            Payments =
            [
                new InvoicePaymentResponse
                {
                    Id = Guid.NewGuid(), Amount = 500m, Currency = "CZK", Status = PaymentStatus.Refunded,
                    PaidAt = new DateTime(2024, 6, 3, 10, 0, 0, DateTimeKind.Utc), CreatedAt = new DateTime(2024, 6, 3, 10, 0, 0, DateTimeKind.Utc)
                },
                new InvoicePaymentResponse
                {
                    Id = Guid.NewGuid(), Amount = 1000m, Currency = "CZK", Status = PaymentStatus.Paid,
                    PaidAt = new DateTime(2024, 6, 5, 10, 0, 0, DateTimeKind.Utc), CreatedAt = new DateTime(2024, 6, 5, 10, 0, 0, DateTimeKind.Utc)
                }
            ]
        };

    [Test]
    public void PartiallyPaid_RowShowsThePillAndWhatIsStillDue()
    {
        var id = Guid.NewGuid();
        _apiClient.InvoicesResult.Items = [PartiallyPaidInvoice(id), CreateInvoice(status: InvoiceStatus.Sent, amount: 3000m)];
        var cut = Render();

        var row = cut.Find($"tr[data-invoice-id='{id}']");
        Assert.Multiple(() =>
        {
            Assert.That(StatusOf(cut, id), Is.EqualTo("Částečně uhrazeno"));
            Assert.That(row.QuerySelector("[data-invoice-remaining]")!.TextContent.Replace('\u00a0', ' ').Trim(),
                Is.EqualTo("zbývá 2 000,00 Kč"));
            Assert.That(cut.FindAll("[data-invoice-remaining]"), Has.Count.EqualTo(1), "an unpaid invoice has nothing paid to subtract");
        });
    }

    // D-053: an invoice with a payment is refunded, not cancelled; it is not sent again (the reminder asks for the rest).
    [TestCase(InvoiceStatus.PartiallyPaid)]
    [TestCase(InvoiceStatus.Overdue)]
    public void PartiallyPaid_OffersPaymentReminderAndRefund_NotCancelNorSend(InvoiceStatus status)
    {
        var id = Guid.NewGuid();
        _apiClient.InvoicesResult.Items = [PartiallyPaidInvoice(id, status)];
        var cut = Render();

        OpenRowMenus(cut);
        var titles = cut.FindAll($"tr[data-invoice-id='{id}'] button[title]").Select(b => b.GetAttribute("title")).ToList();
        Assert.That(titles, Does.Contain("Zaznamenat platbu").And.Contain("Odeslat upomínku").And.Contain("Vrátit platbu"));
        Assert.That(titles, Does.Not.Contain("Stornovat"));
        if (status == InvoiceStatus.PartiallyPaid)
        {
            Assert.That(titles, Does.Not.Contain("Odeslat e-mailem"));
        }
    }

    [Test]
    public void PartiallyPaid_StatusFilterOffersIt()
    {
        var id = Guid.NewGuid();
        _apiClient.InvoicesResult.Items = [PartiallyPaidInvoice(id), CreateInvoice(status: InvoiceStatus.Sent)];
        var cut = Render();

        cut.Find("select[data-inv-status-filter]").Change("PartiallyPaid");

        Assert.That(cut.FindAll("tr[data-invoice-id]").Select(r => r.GetAttribute("data-invoice-id")), Is.EqualTo(new[] { id.ToString() }));
    }

    [Test]
    public void PaymentModal_PartiallyPaid_PrefillsTheRestAndListsThePayments()
    {
        var id = Guid.NewGuid();
        _apiClient.InvoicesResult.Items = [PartiallyPaidInvoice(id)];
        var cut = Render();

        var dialog = OpenModal(cut, "button[title='Zaznamenat platbu']");

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[role='dialog'] input[type='number']").GetAttribute("value"), Does.Contain("2000"));
            Assert.That(cut.Find("[role='dialog'] input[type='number']").GetAttribute("max"), Is.EqualTo("2001"));
            Assert.That(dialog.QuerySelector("[data-payment-paid]")!.TextContent.Replace('\u00a0', ' '), Is.EqualTo("1 000,00 Kč"));
            Assert.That(dialog.QuerySelector("[data-payment-remaining]")!.TextContent.Replace('\u00a0', ' '), Is.EqualTo("2 000,00 Kč"));
            var items = dialog.QuerySelectorAll("[data-payment-history-item]").Select(i => i.TextContent.Replace('\u00a0', ' ')).ToList();
            Assert.That(items, Has.Count.EqualTo(2));
            Assert.That(items[0], Does.Contain("03.06.2024").And.Contain("500,00 Kč").And.Contain("vráceno"));
            Assert.That(items[1], Does.Contain("05.06.2024").And.Contain("1 000,00 Kč").And.Not.Contain("vráceno"));
        });
    }

    // D-053: more than the rest (+1 Kč) is refused already in the dialog; the rest +1 Kč is allowed (D-017).
    [TestCase("2002", true)]
    [TestCase("2001", false)]
    [TestCase("500", false)]
    public void PaymentModal_MoreThanTheRest_DisablesSubmitWithAReason(string amount, bool refused)
    {
        _apiClient.InvoicesResult.Items = [PartiallyPaidInvoice(Guid.NewGuid())];
        var cut = Render();

        OpenModal(cut, "button[title='Zaznamenat platbu']");
        cut.Find("[role='dialog'] input[type='number']").Change(amount);
        var submit = cut.FindAll("[role='dialog'] button").Single(b => b.TextContent.Trim() == "Zaznamenat platbu");

        Assert.That(submit.HasAttribute("disabled"), Is.EqualTo(refused));
        Assert.That(cut.FindAll("[data-payment-amount-error]"), Has.Count.EqualTo(refused ? 1 : 0));
        // The field itself is marked invalid too (screen readers, red border), not only the text under it.
        Assert.That(cut.Find("[role='dialog'] input[type='number']").GetAttribute("aria-invalid"), Is.EqualTo(refused ? "true" : null));
        if (refused)
        {
            Assert.That(cut.Find("[data-payment-amount-error]").TextContent.Replace('\u00a0', ' '),
                Does.Contain("Částka převyšuje zbývající částku 2 000,00 Kč."));
        }
    }

    // After an advance the row follows the invoice from the server's answer: partially paid with the rest.
    [Test]
    public void PaymentModal_Advance_RowBecomesPartiallyPaidWithTheRest()
    {
        var id = Guid.NewGuid();
        _apiClient.InvoicesResult.Items = [CreateInvoice(id: id, status: InvoiceStatus.Sent, amount: 3000m)];
        _apiClient.PaymentsResult = new RecordPaymentResponse
        {
            PaymentId = Guid.NewGuid(), Amount = 1000m, Currency = "CZK", Status = PaymentStatus.Paid, PaidAt = new DateTime(2024, 6, 5),
            InvoiceStatus = InvoiceStatus.PartiallyPaid, InvoicePaidAmount = 1000m, InvoiceAmountDue = 2000m
        };
        var cut = Render();

        OpenModal(cut, "button[title='Zaznamenat platbu']");
        cut.Find("[role='dialog'] input[type='number']").Change("1000");
        cut.FindAll("[role='dialog'] button").Single(b => b.TextContent.Trim() == "Zaznamenat platbu").Click();

        Assert.That(StatusOf(cut, id), Is.EqualTo("Částečně uhrazeno"));
        Assert.That(cut.Find($"tr[data-invoice-id='{id}'] [data-invoice-remaining]").TextContent.Replace('\u00a0', ' ').Trim(),
            Is.EqualTo("zbývá 2 000,00 Kč"));
        OpenRowMenus(cut);
        Assert.That(cut.FindAll($"tr[data-invoice-id='{id}'] button[title='Stornovat']"), Is.Empty);
    }

    // D-053: with several paid payments the refund dialog asks which one; the newest is preselected and sent.
    [Test]
    public void RefundDialog_SeveralPayments_SendsTheChosenPayment()
    {
        var id = Guid.NewGuid();
        var invoice = PartiallyPaidInvoice(id, InvoiceStatus.Paid);
        invoice.PaidAmount = 3000m;
        invoice.AmountDue = 0m;
        invoice.Payments[0].Status = PaymentStatus.Paid;
        invoice.Payments.Add(new InvoicePaymentResponse
        {
            Id = Guid.NewGuid(), Amount = 1500m, Currency = "CZK", Status = PaymentStatus.Paid,
            PaidAt = new DateTime(2024, 6, 20, 10, 0, 0, DateTimeKind.Utc), CreatedAt = new DateTime(2024, 6, 20, 10, 0, 0, DateTimeKind.Utc)
        });
        _apiClient.InvoicesResult.Items = [invoice];
        var cut = Render();

        OpenRowMenus(cut);
        cut.Find($"tr[data-invoice-id='{id}'] [data-inv-refund-btn]").Click();
        var options = cut.FindAll("[data-refund-payments] input[type='radio']");
        Assert.That(options, Has.Count.EqualTo(3));
        Assert.That(options[2].HasAttribute("checked"), Is.True, "the newest payment is preselected");
        cut.Find($"[data-refund-payment-option='{invoice.Payments[1].Id}']").Change(true);
        cut.Find("[data-refund-confirm]").Click();

        cut.WaitForAssertion(() => Assert.That(_apiClient.LastRefundRequest?.PaymentId, Is.EqualTo(invoice.Payments[1].Id)));
    }

    [Test]
    public void PaymentModal_ShowsSuccessToast()
    {
        _apiClient.InvoicesResult.Items = new List<CampInvoiceListItemResponse>
        {
            CreateInvoice(status: InvoiceStatus.Issued, amount: 1000m)
        };
        _apiClient.PaymentsResult = new RecordPaymentResponse { Status = PaymentStatus.Paid, PaidAt = TestClock.PragueJustAfterMidnight.UtcDateTime, InvoiceStatus = InvoiceStatus.Paid, InvoicePaidAt = TestClock.PragueJustAfterMidnight.UtcDateTime };
        var cut = Render();

        var payBtn = cut.FindAll("button[title='Zaznamenat platbu']").First();
        payBtn.Click();

        var submitBtn = cut.FindAll("button").First(b => b.TextContent.Trim() == "Zaznamenat platbu");
        submitBtn.Click();

        Assert.That(_notificationService.LastSuccessMessage, Is.EqualTo("Platba byla zaznamenána."));
    }

    [Test]
    public void PaymentModal_UpdatesStatusAndPaidDateInTheRow()
    {
        var id = Guid.NewGuid();
        _apiClient.InvoicesResult.Items = new List<CampInvoiceListItemResponse>
        {
            CreateInvoice(id: id, status: InvoiceStatus.Issued, amount: 1000m)
        };
        _apiClient.PaymentsResult = new RecordPaymentResponse { Status = PaymentStatus.Paid, PaidAt = new DateTime(2024, 6, 10), InvoiceStatus = InvoiceStatus.Paid, InvoicePaidAt = new DateTime(2024, 6, 10) };
        var cut = Render();
        Assert.That(StatusOf(cut, id), Is.EqualTo("Vystaveno"));

        cut.FindAll("button[title='Zaznamenat platbu']").First().Click();
        cut.FindAll("button").First(b => b.TextContent.Trim() == "Zaznamenat platbu").Click();

        Assert.That(StatusOf(cut, id), Is.EqualTo("Uhrazeno"));
        Assert.That(cut.Find($"tr[data-invoice-id='{id}']").TextContent, Does.Contain("10.06.2024"));
    }

    [Test]
    public void PaymentModal_ClosesAfterSuccess()
    {
        _apiClient.InvoicesResult.Items = new List<CampInvoiceListItemResponse>
        {
            CreateInvoice(status: InvoiceStatus.Issued, amount: 1000m)
        };
        _apiClient.PaymentsResult = new RecordPaymentResponse { Status = PaymentStatus.Paid, PaidAt = TestClock.PragueJustAfterMidnight.UtcDateTime, InvoiceStatus = InvoiceStatus.Paid, InvoicePaidAt = TestClock.PragueJustAfterMidnight.UtcDateTime };
        var cut = Render();

        var payBtn = cut.FindAll("button[title='Zaznamenat platbu']").First();
        payBtn.Click();

        var submitBtn = cut.FindAll("button").First(b => b.TextContent.Trim() == "Zaznamenat platbu");
        submitBtn.Click();

        var dialogs = cut.FindAll("[role='dialog']");
        Assert.That(dialogs, Has.Count.EqualTo(0));
    }

    private static IEnumerable<TestCaseData> PaymentErrors()
    {
        yield return new TestCaseData(
                new ApiException<ProblemDetails>("Error", 400, null!, null!, new ProblemDetails { Detail = "Částka je neplatná" }, null!),
                "Částka je neplatná")
            .SetArgDisplayNames("ApiException with detail");
        yield return new TestCaseData(new Exception("fail"), "Zaznamenání platby se nezdařilo.")
            .SetArgDisplayNames("unexpected exception");
    }

    [TestCaseSource(nameof(PaymentErrors))]
    public void PaymentModal_ShowsErrorToast(Exception error, string expectedMessage)
    {
        var id = Guid.NewGuid();
        _apiClient.InvoicesResult.Items = new List<CampInvoiceListItemResponse>
        {
            CreateInvoice(id: id, status: InvoiceStatus.Issued, amount: 1000m)
        };
        _apiClient.PaymentsException = error;
        var cut = Render();

        cut.FindAll("button[title='Zaznamenat platbu']").First().Click();
        cut.FindAll("button").First(b => b.TextContent.Trim() == "Zaznamenat platbu").Click();

        Assert.That(_notificationService.LastErrorMessage, Is.EqualTo(expectedMessage));
        Assert.That(StatusOf(cut, id), Is.EqualTo("Vystaveno"));
    }

    // ============================================================
    // CANCEL MODAL
    // ============================================================

    [Test]
    public void CancelButton_OpensModal()
    {
        _apiClient.InvoicesResult.Items = new List<CampInvoiceListItemResponse>
        {
            CreateInvoice(status: InvoiceStatus.Issued, invoiceNumber: "FAK-2024-005")
        };
        var cut = Render();

        OpenRowMenus(cut);
        var cancelBtn = cut.FindAll("button[title='Stornovat']").First();
        cancelBtn.Click();

        Assert.That(cut.Markup, Does.Contain("Stornovat fakturu"));
        Assert.That(cut.Markup, Does.Contain("FAK-2024-005"));
    }

    // The server e-mails a cancellation only for an invoice the parent already got (Sent / Overdue).
    [TestCase(InvoiceStatus.Sent, "pošleme mu e-mail o stornu")]
    [TestCase(InvoiceStatus.Overdue, "pošleme mu e-mail o stornu")]
    [TestCase(InvoiceStatus.Issued, "e-mail o stornu nepošleme")]
    public void CancelModal_SaysWhetherTheParentGetsAnEmail(InvoiceStatus status, string expected)
    {
        _apiClient.InvoicesResult.Items = new List<CampInvoiceListItemResponse> { CreateInvoice(status: status) };
        var cut = Render();

        OpenRowMenus(cut);
        cut.FindAll("button[title='Stornovat']").First().Click();

        Assert.That(cut.Find("[data-cancel-notice]").TextContent, Does.Contain(expected));
    }

    [Test]
    public void CancelModal_HasReasonTextarea()
    {
        _apiClient.InvoicesResult.Items = new List<CampInvoiceListItemResponse>
        {
            CreateInvoice(status: InvoiceStatus.Issued)
        };
        var cut = Render();

        OpenRowMenus(cut);
        var cancelBtn = cut.FindAll("button[title='Stornovat']").First();
        cancelBtn.Click();

        Assert.That(cut.Markup, Does.Contain("Důvod storna"));
        var textarea = cut.Find("textarea");
        Assert.That(textarea, Is.Not.Null);
        Assert.That(textarea.GetAttribute("maxlength"), Is.EqualTo("500"));
    }

    [Test]
    public void CancelModal_CanClose()
    {
        _apiClient.InvoicesResult.Items = new List<CampInvoiceListItemResponse>
        {
            CreateInvoice(status: InvoiceStatus.Issued)
        };
        var cut = Render();

        OpenRowMenus(cut);
        var cancelActionBtn = cut.FindAll("button[title='Stornovat']").First();
        cancelActionBtn.Click();
        Assert.That(cut.Markup, Does.Contain("Stornovat fakturu"));

        // Find Zrušit button in the cancel modal (it's the last cancel button before Stornovat)
        var modalButtons = cut.FindAll("[role='dialog'] button");
        var closeBtn = modalButtons.First(b => b.TextContent.Trim() == "Zrušit");
        closeBtn.Click();

        var dialogs = cut.FindAll("[role='dialog']");
        Assert.That(dialogs, Has.Count.EqualTo(0));
    }

    [Test]
    public void CancelModal_CallsApi()
    {
        var invoiceId = Guid.NewGuid();
        _apiClient.InvoicesResult.Items = new List<CampInvoiceListItemResponse>
        {
            CreateInvoice(id: invoiceId, status: InvoiceStatus.Issued)
        };
        _apiClient.Cancel2Result = new CancelInvoiceResponse { Status = InvoiceStatus.Cancelled };
        var cut = Render();

        OpenRowMenus(cut);
        var cancelBtn = cut.FindAll("button[title='Stornovat']").First();
        cancelBtn.Click();

        // Type reason
        var textarea = cut.Find("textarea");
        textarea.Change("Špatně vystavena");

        // Submit
        var modalButtons = cut.FindAll("[role='dialog'] button");
        var submitBtn = modalButtons.Last(b => b.TextContent.Trim() == "Stornovat");
        submitBtn.Click();

        Assert.That(_apiClient.LastCancel2InvoiceId, Is.EqualTo(invoiceId));
        Assert.That(_apiClient.LastCancel2Request?.CancelReason, Is.EqualTo("Špatně vystavena"));
    }

    [Test]
    public void CancelModal_CallsApi_WithoutReason()
    {
        var invoiceId = Guid.NewGuid();
        _apiClient.InvoicesResult.Items = new List<CampInvoiceListItemResponse>
        {
            CreateInvoice(id: invoiceId, status: InvoiceStatus.Issued)
        };
        _apiClient.Cancel2Result = new CancelInvoiceResponse { Status = InvoiceStatus.Cancelled };
        var cut = Render();

        OpenRowMenus(cut);
        var cancelBtn = cut.FindAll("button[title='Stornovat']").First();
        cancelBtn.Click();

        // Submit without reason
        var modalButtons = cut.FindAll("[role='dialog'] button");
        var submitBtn = modalButtons.Last(b => b.TextContent.Trim() == "Stornovat");
        submitBtn.Click();

        Assert.That(_apiClient.LastCancel2InvoiceId, Is.EqualTo(invoiceId));
        Assert.That(_apiClient.LastCancel2Request?.CancelReason, Is.Null.Or.Empty);
    }

    [Test]
    public void CancelModal_ShowsSuccessToast()
    {
        _apiClient.InvoicesResult.Items = new List<CampInvoiceListItemResponse>
        {
            CreateInvoice(status: InvoiceStatus.Issued)
        };
        _apiClient.Cancel2Result = new CancelInvoiceResponse { Status = InvoiceStatus.Cancelled };
        var cut = Render();

        OpenRowMenus(cut);
        var cancelBtn = cut.FindAll("button[title='Stornovat']").First();
        cancelBtn.Click();

        var modalButtons = cut.FindAll("[role='dialog'] button");
        var submitBtn = modalButtons.Last(b => b.TextContent.Trim() == "Stornovat");
        submitBtn.Click();

        Assert.That(_notificationService.LastSuccessMessage, Is.EqualTo("Faktura byla stornována."));
    }

    [Test]
    public void CancelModal_UpdatesStatusInTheRow()
    {
        var id = Guid.NewGuid();
        _apiClient.InvoicesResult.Items = new List<CampInvoiceListItemResponse>
        {
            CreateInvoice(id: id, status: InvoiceStatus.Issued)
        };
        _apiClient.Cancel2Result = new CancelInvoiceResponse { Status = InvoiceStatus.Cancelled };
        var cut = Render();
        Assert.That(StatusOf(cut, id), Is.EqualTo("Vystaveno"));

        OpenRowMenus(cut);
        cut.FindAll("button[title='Stornovat']").First().Click();
        cut.FindAll("[role='dialog'] button").Last(b => b.TextContent.Trim() == "Stornovat").Click();

        Assert.That(StatusOf(cut, id), Is.EqualTo("Stornováno"));
    }

    [Test]
    public void CancelModal_ClosesAfterSuccess()
    {
        _apiClient.InvoicesResult.Items = new List<CampInvoiceListItemResponse>
        {
            CreateInvoice(status: InvoiceStatus.Issued)
        };
        _apiClient.Cancel2Result = new CancelInvoiceResponse { Status = InvoiceStatus.Cancelled };
        var cut = Render();

        OpenRowMenus(cut);
        var cancelBtn = cut.FindAll("button[title='Stornovat']").First();
        cancelBtn.Click();

        var modalButtons = cut.FindAll("[role='dialog'] button");
        var submitBtn = modalButtons.Last(b => b.TextContent.Trim() == "Stornovat");
        submitBtn.Click();

        var dialogs = cut.FindAll("[role='dialog']");
        Assert.That(dialogs, Has.Count.EqualTo(0));
    }

    private static IEnumerable<TestCaseData> CancelErrors()
    {
        yield return new TestCaseData(
                new ApiException<ProblemDetails>("Error", 400, null!, null!, new ProblemDetails { Detail = "Nelze stornovat uhrazenou fakturu" }, null!),
                "Nelze stornovat uhrazenou fakturu")
            .SetArgDisplayNames("ApiException with detail");
        yield return new TestCaseData(new Exception("fail"), "Stornování faktury se nezdařilo.")
            .SetArgDisplayNames("unexpected exception");
    }

    [TestCaseSource(nameof(CancelErrors))]
    public void CancelModal_ShowsErrorToast(Exception error, string expectedMessage)
    {
        var id = Guid.NewGuid();
        _apiClient.InvoicesResult.Items = new List<CampInvoiceListItemResponse>
        {
            CreateInvoice(id: id, status: InvoiceStatus.Issued)
        };
        _apiClient.Cancel2Exception = error;
        var cut = Render();

        OpenRowMenus(cut);
        cut.FindAll("button[title='Stornovat']").First().Click();
        cut.FindAll("[role='dialog'] button").Last(b => b.TextContent.Trim() == "Stornovat").Click();

        Assert.That(_notificationService.LastErrorMessage, Is.EqualTo(expectedMessage));
        Assert.That(StatusOf(cut, id), Is.EqualTo("Vystaveno"));
    }

    // ============================================================
    // SEARCH FILTER
    // ============================================================

    [Test]
    public void SearchInput_HasPlaceholder()
    {
        var cut = Render();

        Assert.That(cut.Find("input[type='text']").GetAttribute("placeholder"), Is.EqualTo("Hledat podle čísla faktury nebo jména..."));
    }

    [Test]
    public void Search_FiltersByInvoiceNumber()
    {
        _apiClient.InvoicesResult.Items = new List<CampInvoiceListItemResponse>
        {
            CreateInvoice(invoiceNumber: "FAK-001"),
            CreateInvoice(invoiceNumber: "FAK-002")
        };
        var cut = Render();

        var searchInput = cut.Find("input[type='text']");
        searchInput.Input("FAK-001");

        var rows = cut.FindAll("tr[data-invoice-id]");
        Assert.That(rows, Has.Count.EqualTo(1));
        Assert.That(cut.Markup, Does.Contain("FAK-001"));
    }

    [Test]
    public void Search_FiltersByChildFirstName()
    {
        _apiClient.InvoicesResult.Items = new List<CampInvoiceListItemResponse>
        {
            CreateInvoice(firstName: "Jan", invoiceNumber: "FAK-001"),
            CreateInvoice(firstName: "Petr", invoiceNumber: "FAK-002")
        };
        var cut = Render();

        var searchInput = cut.Find("input[type='text']");
        searchInput.Input("Jan");

        var rows = cut.FindAll("tr[data-invoice-id]");
        Assert.That(rows, Has.Count.EqualTo(1));
    }

    [Test]
    public void Search_FiltersByChildLastName()
    {
        _apiClient.InvoicesResult.Items = new List<CampInvoiceListItemResponse>
        {
            CreateInvoice(lastName: "Novák", invoiceNumber: "FAK-001"),
            CreateInvoice(lastName: "Dvořák", invoiceNumber: "FAK-002")
        };
        var cut = Render();

        var searchInput = cut.Find("input[type='text']");
        searchInput.Input("Dvořák");

        var rows = cut.FindAll("tr[data-invoice-id]");
        Assert.That(rows, Has.Count.EqualTo(1));
    }

    [Test]
    public void Search_CaseInsensitive()
    {
        _apiClient.InvoicesResult.Items = new List<CampInvoiceListItemResponse>
        {
            CreateInvoice(firstName: "Jan", invoiceNumber: "FAK-001"),
            CreateInvoice(firstName: "Petr", invoiceNumber: "FAK-002")
        };
        var cut = Render();

        var searchInput = cut.Find("input[type='text']");
        searchInput.Input("jan");

        var rows = cut.FindAll("tr[data-invoice-id]");
        Assert.That(rows, Has.Count.EqualTo(1));
    }

    // D-047: the invoices page searched only case-insensitively ("novak" missed "Novák"), unlike the camp detail tab.
    [TestCase("novak", "FAK-001")]
    [TestCase("  ZACEK ", "FAK-002")]
    [TestCase("Čermák", "FAK-003")]
    [TestCase("fak-003", "FAK-003")]
    public void Search_IgnoresCaseDiacriticsAndSurroundingSpaces(string typed, string expectedInvoice)
    {
        _apiClient.InvoicesResult.Items = new List<CampInvoiceListItemResponse>
        {
            CreateInvoice(firstName: "Jan", lastName: "Novák", invoiceNumber: "FAK-001"),
            CreateInvoice(firstName: "Jakub", lastName: "Žáček", invoiceNumber: "FAK-002"),
            CreateInvoice(firstName: "Tomáš", lastName: "Cermak", invoiceNumber: "FAK-003")
        };
        var cut = Render();

        cut.Find("input[type='text']").Input(typed);

        var rows = cut.FindAll("tr[data-invoice-id]");
        Assert.That(rows, Has.Count.EqualTo(1));
        Assert.That(rows[0].TextContent, Does.Contain(expectedInvoice));
    }

    // ============================================================
    // STATUS FILTER
    // ============================================================

    [Test]
    public void StatusFilter_RendersAllOptions()
    {
        var cut = Render();
        var selects = cut.FindAll("select");
        var options = selects.First().QuerySelectorAll("option");
        var optionTexts = options.Select(o => o.TextContent.Trim()).ToList();

        Assert.That(optionTexts, Does.Contain("Stav: Vše"));
        Assert.That(optionTexts, Does.Not.Contain("Koncept"), "no invoice is ever a draft (FEATURES §5.2)");
        Assert.That(optionTexts, Does.Contain("Vystaveno"));
        Assert.That(optionTexts, Does.Contain("Odesláno"));
        Assert.That(optionTexts, Does.Contain("Uhrazeno"));
        Assert.That(optionTexts, Does.Contain("Po splatnosti"));
        Assert.That(optionTexts, Does.Contain("Stornováno"));
    }

    [Test]
    public void StatusFilter_FiltersByStatus()
    {
        _apiClient.InvoicesResult.Items = new List<CampInvoiceListItemResponse>
        {
            CreateInvoice(status: InvoiceStatus.Draft, invoiceNumber: "FAK-001"),
            CreateInvoice(status: InvoiceStatus.Paid, invoiceNumber: "FAK-002")
        };
        var cut = Render();

        var selects = cut.FindAll("select");
        selects.First().Change("Paid");

        var rows = cut.FindAll("tr[data-invoice-id]");
        Assert.That(rows, Has.Count.EqualTo(1));
        Assert.That(cut.Markup, Does.Contain("FAK-002"));
    }

    // ============================================================
    // CLEAR FILTERS
    // ============================================================

    [Test]
    public void ClearFiltersButton_NotShown_WhenNoFilters()
    {
        var cut = Render();
        var clearBtn = cut.FindAll("button[title='Vymazat filtry']");
        Assert.That(clearBtn, Has.Count.EqualTo(0));
    }

    [Test]
    public void ClearFiltersButton_Shown_WhenStatusSelected()
    {
        _apiClient.InvoicesResult.Items = new List<CampInvoiceListItemResponse> { CreateInvoice() };
        var cut = Render();

        var selects = cut.FindAll("select");
        selects.First().Change("Draft");

        var clearBtn = cut.FindAll("button[title='Vymazat filtry']");
        Assert.That(clearBtn, Has.Count.EqualTo(1));
    }

    [Test]
    public void ClearFiltersButton_ClearsAll()
    {
        _apiClient.InvoicesResult.Items = new List<CampInvoiceListItemResponse>
        {
            CreateInvoice(status: InvoiceStatus.Draft, invoiceNumber: "FAK-001"),
            CreateInvoice(status: InvoiceStatus.Paid, invoiceNumber: "FAK-002")
        };
        var cut = Render();

        var selects = cut.FindAll("select");
        selects.First().Change("Draft");

        // Only Draft visible
        Assert.That(cut.FindAll("tr[data-invoice-id]"), Has.Count.EqualTo(1));

        // Clear
        var clearBtn = cut.Find("button[title='Vymazat filtry']");
        clearBtn.Click();

        // Both visible again
        Assert.That(cut.FindAll("tr[data-invoice-id]"), Has.Count.EqualTo(2));
    }

    // ============================================================
    // PAGINATION
    // ============================================================

    [Test]
    public void Pagination_NotShown_ForFewItems()
    {
        _apiClient.InvoicesResult.Items = new List<CampInvoiceListItemResponse>
        {
            CreateInvoice(invoiceNumber: "FAK-001"),
            CreateInvoice(invoiceNumber: "FAK-002")
        };
        var cut = Render();

        Assert.That(cut.FindAll("tr[data-invoice-id]"), Has.Count.EqualTo(2));
        Assert.That(cut.FindComponents<Pagination>(), Is.Empty);
    }

    [Test]
    public void Pagination_Shown_ForManyItems()
    {
        _apiClient.InvoicesResult.Items = Enumerable.Range(1, 105)
            .Select(i => CreateInvoice(invoiceNumber: $"FAK-{i:D3}"))
            .ToList();
        var cut = Render();

        var pagination = cut.FindComponent<Pagination>().Instance;
        Assert.That(pagination.TotalPages, Is.EqualTo(2));
        Assert.That(pagination.TotalItems, Is.EqualTo(105));
        Assert.That(pagination.CurrentPage, Is.EqualTo(1));
    }

    [Test]
    public void Pagination_FirstPageItems()
    {
        _apiClient.InvoicesResult.Items = Enumerable.Range(1, 105)
            .Select(i => CreateInvoice(invoiceNumber: $"FAK-{i:D3}"))
            .ToList();
        var cut = Render();

        Assert.That(cut.FindAll("tr[data-invoice-id]"), Has.Count.EqualTo(100));
        Assert.That(cut.Markup, Does.Contain("FAK-001"));
        Assert.That(cut.Markup, Does.Not.Contain("FAK-101"));
    }

    // The invoice table renders the current page (at most 100 invoices) through Virtualize.
    [Test]
    public void InvoiceTable_VirtualizesTheCurrentPage()
    {
        _apiClient.InvoicesResult.Items = Enumerable.Range(1, 105)
            .Select(i => CreateInvoice(invoiceNumber: $"FAK-{i:D3}"))
            .ToList();
        var cut = Render();

        var virtualize = cut.FindComponent<Virtualize<CampInvoiceListItemResponse>>();
        Assert.That(virtualize.Instance.OverscanCount, Is.EqualTo(5));
        Assert.That(virtualize.Instance.Items, Has.Count.EqualTo(100));
        Assert.That(virtualize.Instance.Items!.First().InvoiceNumber, Is.EqualTo("FAK-001"));
    }

    // ============================================================
    // COMBINED FILTERS
    // ============================================================

    [Test]
    public void CombinedFilters_SearchAndStatus()
    {
        _apiClient.InvoicesResult.Items = new List<CampInvoiceListItemResponse>
        {
            CreateInvoice(firstName: "Jan", status: InvoiceStatus.Paid, invoiceNumber: "FAK-001"),
            CreateInvoice(firstName: "Jan", status: InvoiceStatus.Draft, invoiceNumber: "FAK-002"),
            CreateInvoice(firstName: "Petr", status: InvoiceStatus.Paid, invoiceNumber: "FAK-003")
        };
        var cut = Render();

        // Search for Jan
        var searchInput = cut.Find("input[type='text']");
        searchInput.Input("Jan");

        // Filter by Paid
        var selects = cut.FindAll("select");
        selects.First().Change("Paid");

        var rows = cut.FindAll("tr[data-invoice-id]");
        Assert.That(rows, Has.Count.EqualTo(1));
        Assert.That(cut.Markup, Does.Contain("FAK-001"));
    }

    // ============================================================
    // GENERATE INVOICE BUTTON
    // ============================================================

    [Test]
    public void RendersGenerateInvoiceButton()
    {
        var cut = Render();
        var btn = cut.FindAll("button[title='Vygenerovat fakturu']");
        Assert.That(btn, Has.Count.EqualTo(1));
        Assert.That(btn[0].TextContent, Does.Contain("Vygenerovat fakturu"));
    }

    // ============================================================
    // GENERATE INVOICE MODAL
    // ============================================================

    [Test]
    public void GenerateButton_OpensModal_WithParticipantDropdown()
    {
        _apiClient.ParticipantsResult.Items = new List<ParticipantListItemResponse>
        {
            new() { ApplicationId = Guid.NewGuid(), ChildFirstName = "Jan", ChildLastName = "Novák", Status = ApplicationStatus.Approved },
            new() { ApplicationId = Guid.NewGuid(), ChildFirstName = "Petr", ChildLastName = "Dvořák", Status = ApplicationStatus.Approved }
        };
        var cut = Render();

        var btn = cut.Find("button[title='Vygenerovat fakturu']");
        btn.Click();

        Assert.That(cut.Markup, Does.Contain("Vygenerovat fakturu"));
        Assert.That(cut.Markup, Does.Contain("Jan Novák"));
        Assert.That(cut.Markup, Does.Contain("Petr Dvořák"));
    }

    // B-029: only an approved application can be invoiced, so the others are not offered at all (they used to be listed,
    // disabled with their status in brackets).
    [Test]
    public void GenerateModal_NonApprovedParticipants_AreNotOffered()
    {
        var approved = Guid.NewGuid();
        var rejected = Guid.NewGuid();
        var pending = Guid.NewGuid();
        _apiClient.ParticipantsResult.Items = new List<ParticipantListItemResponse>
        {
            new() { ApplicationId = approved, ChildFirstName = "Jan", ChildLastName = "Novák", Status = ApplicationStatus.Approved },
            new() { ApplicationId = rejected, ChildFirstName = "Petr", ChildLastName = "Dvořák", Status = ApplicationStatus.Rejected },
            new() { ApplicationId = pending, ChildFirstName = "Eva", ChildLastName = "Malá", Status = ApplicationStatus.New }
        };
        var cut = Render();

        cut.Find("button[title='Vygenerovat fakturu']").Click();

        var options = cut.FindAll("[data-inv-generate-modal] option").Select(o => o.TextContent.Trim()).ToList();
        Assert.That(options, Is.EqualTo(new[] { "— Vyberte účastníka —", "Jan Novák" }));
        Assert.That(cut.Find("[data-generate-rule]").TextContent.Trim(),
            Is.EqualTo("Nabízí jen schválené přihlášky bez platné faktury. Fakturu, kterou chcete nahradit, nejdřív stornujte."));
    }

    [Test]
    public void GenerateModal_ShowsDefaultSelectOption()
    {
        GivenOneInvoiceableParticipant();
        var cut = Render();

        var btn = cut.Find("button[title='Vygenerovat fakturu']");
        btn.Click();

        Assert.That(cut.Markup, Does.Contain("Vyberte účastníka"));
    }

    [Test]
    public void GenerateModal_ShowsInfoText()
    {
        GivenOneInvoiceableParticipant();
        var cut = Render();

        var btn = cut.Find("button[title='Vygenerovat fakturu']");
        btn.Click();

        Assert.That(cut.Markup, Does.Contain("Faktura bude vystavena s údaji z přihlášky a fakturačními údaji pořadatele."));
    }

    [Test]
    public void GenerateModal_RequiresParticipantSelection()
    {
        GivenOneInvoiceableParticipant();
        var cut = Render();

        var btn = cut.Find("button[title='Vygenerovat fakturu']");
        btn.Click();

        // The Vygenerovat button should be disabled when no participant selected
        var generateBtn = cut.FindAll("[role='dialog'] button").Last(b => b.TextContent.Trim() == "Vygenerovat");
        Assert.That(generateBtn.GetAttribute("disabled"), Is.Not.Null);
    }

    [Test]
    public void GenerateModal_EnablesButton_WhenParticipantSelected()
    {
        var appId = Guid.NewGuid();
        _apiClient.ParticipantsResult.Items = new List<ParticipantListItemResponse>
        {
            new() { ApplicationId = appId, ChildFirstName = "Jan", ChildLastName = "Novák", Status = ApplicationStatus.Approved }
        };
        var cut = Render();

        var btn = cut.Find("button[title='Vygenerovat fakturu']");
        btn.Click();

        // Select participant
        var selects = cut.FindAll("[role='dialog'] select");
        selects.First().Change(appId.ToString());

        // The Vygenerovat button should be enabled
        var generateBtn = cut.FindAll("[role='dialog'] button").Last(b => b.TextContent.Trim() == "Vygenerovat");
        Assert.That(generateBtn.GetAttribute("disabled"), Is.Null);
    }

    [Test]
    public void GenerateInvoice_Success_RefreshesListAndShowsToast()
    {
        var appId = Guid.NewGuid();
        _apiClient.ParticipantsResult.Items = new List<ParticipantListItemResponse>
        {
            new() { ApplicationId = appId, ChildFirstName = "Jan", ChildLastName = "Novák", Status = ApplicationStatus.Approved }
        };
        _apiClient.GenerateResult = new GenerateInvoiceResponse
        {
            InvoiceId = Guid.NewGuid(),
            InvoiceNumber = "FA-2026-001",
            Amount = 2500m,
            Currency = "CZK",
            Status = InvoiceStatus.Issued
        };
        var cut = Render();

        var btn = cut.Find("button[title='Vygenerovat fakturu']");
        btn.Click();

        // Select participant
        var selects = cut.FindAll("[role='dialog'] select");
        selects.First().Change(appId.ToString());

        // Submit
        var generateBtn = cut.FindAll("[role='dialog'] button").Last(b => b.TextContent.Trim() == "Vygenerovat");
        generateBtn.Click();

        Assert.That(_apiClient.LastGenerateApplicationId, Is.EqualTo(appId));
        Assert.That(_notificationService.LastSuccessMessage, Is.EqualTo("Faktura FA-2026-001 byla vystavena."));
        Assert.That(_apiClient.InvoicesCallCount, Is.EqualTo(2), "the list is reloaded after generating");
    }

    [Test]
    public void GenerateInvoice_Success_ClosesModal()
    {
        var appId = Guid.NewGuid();
        _apiClient.ParticipantsResult.Items = new List<ParticipantListItemResponse>
        {
            new() { ApplicationId = appId, ChildFirstName = "Jan", ChildLastName = "Novák", Status = ApplicationStatus.Approved }
        };
        var cut = Render();

        var btn = cut.Find("button[title='Vygenerovat fakturu']");
        btn.Click();

        var selects = cut.FindAll("[role='dialog'] select");
        selects.First().Change(appId.ToString());

        var generateBtn = cut.FindAll("[role='dialog'] button").Last(b => b.TextContent.Trim() == "Vygenerovat");
        generateBtn.Click();

        var dialogs = cut.FindAll("[role='dialog']");
        Assert.That(dialogs, Has.Count.EqualTo(0));
    }

    // The API answers 409 as Conflict(new { Error = ... }); NSwag wraps it in ApiException<ProblemDetails> without Detail.
    private static ApiException<ProblemDetails> ConflictFromApi(string? error) => new(
        "Conflict", 409, error is null ? string.Empty : JsonSerializer.Serialize(new { error }), null!, new ProblemDetails(), null!);

    private string GenerateWithError(Exception error)
    {
        var appId = Guid.NewGuid();
        _apiClient.ParticipantsResult.Items = new List<ParticipantListItemResponse>
        {
            new() { ApplicationId = appId, ChildFirstName = "Jan", ChildLastName = "Novák", Status = ApplicationStatus.Approved }
        };
        _apiClient.GenerateException = error;
        var cut = Render();

        cut.Find("button[title='Vygenerovat fakturu']").Click();
        cut.FindAll("[role='dialog'] select").First().Change(appId.ToString());
        cut.FindAll("[role='dialog'] button").Last(b => b.TextContent.Trim() == "Vygenerovat").Click();

        return cut.Find("[data-generate-error]").TextContent.Trim();
    }

    [Test]
    public void GenerateInvoice_Conflict409_ShowsServerMessage()
    {
        var message = GenerateWithError(ConflictFromApi("Pro tuto přihlášku již faktura existuje."));

        Assert.That(message, Is.EqualTo("Pro tuto přihlášku již faktura existuje."));
    }

    // Regression: replacing a paid invoice is refused with 409 and a reason; the page replaced every 409 with
    // "invoice already exists", so the organizer never learned they have to record a refund first.
    [Test]
    public void GenerateInvoice_Conflict409_PaidInvoice_ShowsServerReasonNotGenericText()
    {
        var message = GenerateWithError(ConflictFromApi(
            "Uhrazenou fakturu nelze nahradit. Pokud ji potřebujete opravit, nejprve vraťte platbu."));

        Assert.That(message, Is.EqualTo("Uhrazenou fakturu nelze nahradit. Pokud ji potřebujete opravit, nejprve vraťte platbu."));
    }

    [Test]
    public void GenerateInvoice_Conflict409_WithoutMessage_ShowsExistingInvoiceText()
    {
        var message = GenerateWithError(ConflictFromApi(null));

        Assert.That(message, Is.EqualTo("Pro tuto přihlášku již faktura existuje."));
    }

    private static IEnumerable<TestCaseData> GenerateErrors()
    {
        yield return new TestCaseData(new ApiException("Error", 500, null!, null!, null!), "Generování faktury se nezdařilo.")
            .SetArgDisplayNames("ApiException without body");
        yield return new TestCaseData(new HttpRequestException("Network error"), "Nepodařilo se připojit k serveru.")
            .SetArgDisplayNames("HttpRequestException");
        yield return new TestCaseData(new InvalidOperationException("Something unexpected"), "Nastala neočekávaná chyba. Zkuste to prosím znovu.")
            .SetArgDisplayNames("unexpected exception");
    }

    [TestCaseSource(nameof(GenerateErrors))]
    public void GenerateInvoice_Failure_ShowsErrorInTheModal(Exception error, string expectedMessage)
    {
        Assert.That(GenerateWithError(error), Is.EqualTo(expectedMessage));
    }

    [Test]
    public void GenerateInvoice_MissingBillingDetails_ShowsErrorWithProfileLink()
    {
        var appId = Guid.NewGuid();
        _apiClient.ParticipantsResult.Items = new List<ParticipantListItemResponse>
        {
            new() { ApplicationId = appId, ChildFirstName = "Jan", ChildLastName = "Novák", Status = ApplicationStatus.Approved }
        };
        _apiClient.GenerateException = new ApiException<ProblemDetails>(
            "Error", 422, null!, null!, new ProblemDetails { Detail = "MISSING_BILLING_DETAILS: Fakturační údaje pořadatele nejsou nakonfigurovány. Vyplňte je v profilu organizátora." }, null!);
        var cut = Render();

        var btn = cut.Find("button[title='Vygenerovat fakturu']");
        btn.Click();

        var selects = cut.FindAll("[role='dialog'] select");
        selects.First().Change(appId.ToString());

        var generateBtn = cut.FindAll("[role='dialog'] button").Last(b => b.TextContent.Trim() == "Vygenerovat");
        generateBtn.Click();

        Assert.That(cut.Markup, Does.Contain("Fakturační údaje pořadatele nejsou nakonfigurovány. Vyplňte je v profilu organizátora."));
        Assert.That(cut.Markup, Does.Contain("data-billing-link"));
        Assert.That(cut.Markup, Does.Contain("/organizer/profile"));
        Assert.That(cut.Markup, Does.Contain("Přejít do profilu pořadatele"));
    }

    [Test]
    public void GenerateInvoice_MissingICO_ShowsErrorWithProfileLink()
    {
        var appId = Guid.NewGuid();
        _apiClient.ParticipantsResult.Items = new List<ParticipantListItemResponse>
        {
            new() { ApplicationId = appId, ChildFirstName = "Jan", ChildLastName = "Novák", Status = ApplicationStatus.Approved }
        };
        _apiClient.GenerateException = new ApiException<ProblemDetails>(
            "Error", 422, null!, null!, new ProblemDetails { Detail = "MISSING_BILLING_DETAILS: Ve fakturačních údajích pořadatele chybí IČO. Doplňte ho v profilu organizátora." }, null!);
        var cut = Render();

        var btn = cut.Find("button[title='Vygenerovat fakturu']");
        btn.Click();

        var selects = cut.FindAll("[role='dialog'] select");
        selects.First().Change(appId.ToString());

        var generateBtn = cut.FindAll("[role='dialog'] button").Last(b => b.TextContent.Trim() == "Vygenerovat");
        generateBtn.Click();

        Assert.That(cut.Markup, Does.Contain("Ve fakturačních údajích pořadatele chybí IČO. Doplňte ho v profilu organizátora."));
        Assert.That(cut.Markup, Does.Contain("data-billing-link"));
        Assert.That(cut.Markup, Does.Contain("Přejít do profilu pořadatele"));
    }

    [Test]
    public void GenerateInvoice_NonBillingApiError_DoesNotShowProfileLink()
    {
        var appId = Guid.NewGuid();
        _apiClient.ParticipantsResult.Items = new List<ParticipantListItemResponse>
        {
            new() { ApplicationId = appId, ChildFirstName = "Jan", ChildLastName = "Novák", Status = ApplicationStatus.Approved }
        };
        _apiClient.GenerateException = new ApiException<ProblemDetails>(
            "Error", 400, null!, null!, new ProblemDetails { Detail = "Jiná chyba při generování." }, null!);
        var cut = Render();

        var btn = cut.Find("button[title='Vygenerovat fakturu']");
        btn.Click();

        var selects = cut.FindAll("[role='dialog'] select");
        selects.First().Change(appId.ToString());

        var generateBtn = cut.FindAll("[role='dialog'] button").Last(b => b.TextContent.Trim() == "Vygenerovat");
        generateBtn.Click();

        Assert.That(cut.Markup, Does.Contain("Jiná chyba při generování."));
        Assert.That(cut.Markup, Does.Not.Contain("data-billing-link"));
    }

    [Test]
    public void GenerateInvoice_BillingError_CloseModalResetsBillingFlag()
    {
        var appId = Guid.NewGuid();
        _apiClient.ParticipantsResult.Items = new List<ParticipantListItemResponse>
        {
            new() { ApplicationId = appId, ChildFirstName = "Jan", ChildLastName = "Novák", Status = ApplicationStatus.Approved }
        };
        _apiClient.GenerateException = new ApiException<ProblemDetails>(
            "Error", 422, null!, null!, new ProblemDetails { Detail = "MISSING_BILLING_DETAILS: Fakturační údaje pořadatele nejsou nakonfigurovány. Vyplňte je v profilu organizátora." }, null!);
        var cut = Render();

        // Open modal and trigger billing error
        cut.Find("button[title='Vygenerovat fakturu']").Click();
        cut.FindAll("[role='dialog'] select").First().Change(appId.ToString());
        cut.FindAll("[role='dialog'] button").Last(b => b.TextContent.Trim() == "Vygenerovat").Click();
        Assert.That(cut.Markup, Does.Contain("data-billing-link"));

        // Close modal
        cut.FindAll("[role='dialog'] button").First(b => b.TextContent.Trim() == "Zrušit").Click();
        Assert.That(cut.Markup, Does.Not.Contain("data-billing-link"));
    }

    [Test]
    public void GenerateModal_Close_ResetsState()
    {
        var appId = Guid.NewGuid();
        _apiClient.ParticipantsResult.Items = new List<ParticipantListItemResponse>
        {
            new() { ApplicationId = appId, ChildFirstName = "Jan", ChildLastName = "Novák", Status = ApplicationStatus.Approved }
        };
        var cut = Render();

        // Open modal
        var btn = cut.Find("button[title='Vygenerovat fakturu']");
        btn.Click();

        // Select participant
        var selects = cut.FindAll("[role='dialog'] select");
        selects.First().Change(appId.ToString());

        // Close modal
        var closeBtn = cut.FindAll("[role='dialog'] button").First(b => b.TextContent.Trim() == "Zrušit");
        closeBtn.Click();
        Assert.That(cut.FindAll("[role='dialog']"), Has.Count.EqualTo(0));

        // Reopened, nobody is selected and the submit is disabled again
        cut.Find("button[title='Vygenerovat fakturu']").Click();
        Assert.That(cut.FindAll("[role='dialog'] select").First().GetAttribute("value") ?? "", Is.Empty);
        var generateBtn = cut.FindAll("[role='dialog'] button").Last(b => b.TextContent.Trim() == "Vygenerovat");
        Assert.That(generateBtn.HasAttribute("disabled"), Is.True);
    }

    [Test]
    public void GenerateModal_LoadsParticipants_FromApi()
    {
        _apiClient.ParticipantsResult.Items = new List<ParticipantListItemResponse>
        {
            new() { ApplicationId = Guid.NewGuid(), ChildFirstName = "Anna", ChildLastName = "Šťastná", Status = ApplicationStatus.Approved }
        };
        var cut = Render();

        var btn = cut.Find("button[title='Vygenerovat fakturu']");
        btn.Click();

        Assert.That(_apiClient.LastParticipantsCampId, Is.EqualTo(TestCampId));
        Assert.That(cut.Markup, Does.Contain("Anna Šťastná"));
    }

    // ============================================================
    // GENERATE MODAL EXTENDED FIELDS (TASK-036)
    // ============================================================

    // D-054, B-134: the number follows the template of the series, so the dialog asks for no prefix; it says which number
    // the invoice gets in the year of the issue date.
    [Test]
    public void GenerateModal_ShowsDatesPrefilledFromTheClockAndTheNextNumber()
    {
        GivenOneInvoiceableParticipant();
        var cut = Render();
        var dialog = OpenModal(cut, "button[title='Vygenerovat fakturu']");

        var labels = dialog.QuerySelectorAll("label").Select(l => l.TextContent.Trim()).ToList();
        Assert.That(labels, Is.SupersetOf(new[] { "Datum vystavení", "Datum splatnosti" }));
        Assert.That(labels, Has.None.Contains("Prefix"));
        var issueDate = cut.Find("[data-generate-issue-date]");
        var dueDate = cut.Find("[data-generate-due-date]");
        Assert.That(issueDate.GetAttribute("type"), Is.EqualTo("date"));
        Assert.That(issueDate.GetAttribute("value"), Is.EqualTo("2026-07-15"));
        Assert.That(dueDate.GetAttribute("type"), Is.EqualTo("date"));
        Assert.That(dueDate.GetAttribute("value"), Is.EqualTo("2026-07-29"));
        Assert.That(cut.FindAll("[data-generate-invoice-prefix]"), Is.Empty);
        cut.WaitForAssertion(() => Assert.That(
            cut.Find("[data-inv-generate-modal] [data-next-invoice-number]").TextContent.Trim(),
            Is.EqualTo("Faktura dostane číslo 20260005.")));
        Assert.That(dialog.TextContent, Does.Not.Contain("INV-ROK-XXXXX"));
    }

    // A template with a year starts again every year: an issue date in another year asks for that year's next number.
    [Test]
    public void GenerateModal_IssueDateInAnotherYear_ShowsTheNumberOfThatYear()
    {
        GivenOneInvoiceableParticipant();
        _apiClient.NumberingByYear[2027] = new CampInvoiceNumberingResponse { Year = 2027, NextInvoiceNumber = "20270001" };
        var cut = Render();
        cut.Find("button[title='Vygenerovat fakturu']").Click();

        cut.Find("[data-generate-issue-date]").Change("2027-01-04");

        cut.WaitForAssertion(() => Assert.That(
            cut.Find("[data-inv-generate-modal] [data-next-invoice-number]").TextContent.Trim(),
            Is.EqualTo("Faktura dostane číslo 20270001.")));
        Assert.That(_apiClient.NumberingYears, Does.Contain(2027));
    }

    [Test]
    public void GenerateModal_Close_ResetsExtendedFields()
    {
        GivenOneInvoiceableParticipant();
        var cut = Render();
        var btn = cut.Find("button[title='Vygenerovat fakturu']");
        btn.Click();

        // Modify a field
        cut.Find("[data-generate-issue-date]").Change("2026-08-01");

        // Close modal
        var cancelBtn = cut.FindAll("button").First(b => b.TextContent.Trim() == "Zrušit" &&
            b.Closest("[role='dialog']") != null &&
            cut.Markup.Contains("Vygenerovat fakturu"));
        cancelBtn.Click();

        // Reopen - field should be reset to today
        btn = cut.Find("button[title='Vygenerovat fakturu']");
        btn.Click();
        Assert.That(cut.Find("[data-generate-issue-date]").GetAttribute("value"), Is.EqualTo("2026-07-15"));
    }

    [Test]
    public void GenerateInvoice_WithExtendedFields_PassesRequestToApi()
    {
        var appId = Guid.NewGuid();
        _apiClient.ParticipantsResult = new PaginatedResponseOfParticipantListItemResponse
        {
            Items = new List<ParticipantListItemResponse>
            {
                new() { ApplicationId = appId, ChildFirstName = "Jan", ChildLastName = "Novák", Status = ApplicationStatus.Approved }
            },
            TotalCount = 1,
            Page = 1,
            PageSize = 1000
        };

        _apiClient.GenerateResult = new GenerateInvoiceResponse
        {
            InvoiceId = Guid.NewGuid(),
            InvoiceNumber = "20260005",
            Amount = 5000m,
            Currency = "CZK",
            Status = InvoiceStatus.Issued
        };

        var cut = Render();
        var btn = cut.Find("button[title='Vygenerovat fakturu']");
        btn.Click();

        // Select participant (scoped to dialog to avoid status filter select)
        var select = cut.FindAll("[role='dialog'] select").First();
        select.Change(appId.ToString());

        cut.Find("[data-generate-issue-date]").Change("2026-08-01");
        cut.Find("[data-generate-due-date]").Change("2026-08-20");

        // Submit
        var submitBtn = cut.FindAll("button").Last(b => b.TextContent.Trim() == "Vygenerovat");
        submitBtn.Click();

        Assert.That(_apiClient.LastGenerateApplicationId, Is.EqualTo(appId));
        Assert.That(_apiClient.LastGenerateRequest, Is.Not.Null);
        Assert.That(_apiClient.LastGenerateRequest!.IssueDate, Is.EqualTo(new DateTime(2026, 8, 1)));
        Assert.That(_apiClient.LastGenerateRequest.DueDate, Is.EqualTo(new DateTime(2026, 8, 20)));
        Assert.That(_notificationService.SuccessMessages, Does.Contain("Faktura 20260005 byla vystavena."));
    }

    [Test]
    public void GenerateInvoice_UntouchedDefaultDates_AreSentAsCalendarDatesWithoutOffset()
    {
        var appId = Guid.NewGuid();
        _apiClient.ParticipantsResult = new PaginatedResponseOfParticipantListItemResponse
        {
            Items = new List<ParticipantListItemResponse>
            {
                new() { ApplicationId = appId, ChildFirstName = "Jan", ChildLastName = "Novák", Status = ApplicationStatus.Approved }
            },
            TotalCount = 1,
            Page = 1,
            PageSize = 1000
        };
        _apiClient.GenerateResult = new GenerateInvoiceResponse { InvoiceId = Guid.NewGuid(), InvoiceNumber = "FV-1", Status = InvoiceStatus.Issued };

        var cut = Render();
        cut.Find("button[title='Vygenerovat fakturu']").Click();
        cut.FindAll("[role='dialog'] select").First().Change(appId.ToString());
        cut.FindAll("button").Last(b => b.TextContent.Trim() == "Vygenerovat").Click();

        // A Local-kind DateTime would be serialized with the browser offset (+02:00) and land on the previous
        // day on the UTC server, printing the wrong issue/taxable-supply/due date on the invoice PDF.
        var request = _apiClient.LastGenerateRequest!;
        Assert.That(request.IssueDate!.Value.Kind, Is.EqualTo(DateTimeKind.Unspecified));
        // TestClock: 15 July in Prague, still 14 July in UTC.
        Assert.That(request.IssueDate.Value, Is.EqualTo(new DateTime(2026, 7, 15)));
        Assert.That(request.DueDate!.Value.Kind, Is.EqualTo(DateTimeKind.Unspecified));
        Assert.That(request.DueDate.Value, Is.EqualTo(new DateTime(2026, 7, 29)));
        Assert.That(System.Text.Json.JsonSerializer.Serialize(request.IssueDate.Value), Does.Not.Contain("+").And.Not.Contain("Z"));
    }

    [Test]
    public void BulkGenerate_UntouchedDefaultDates_AreSentAsCalendarDatesWithoutOffset()
    {
        var appId = Guid.NewGuid();
        _apiClient.ParticipantsResult = new PaginatedResponseOfParticipantListItemResponse
        {
            Items = new List<ParticipantListItemResponse>
            {
                new() { ApplicationId = appId, ChildFirstName = "Jan", ChildLastName = "Novák", Status = ApplicationStatus.Approved }
            },
            TotalCount = 1, Page = 1, PageSize = 1000
        };

        var cut = Render();
        cut.FindAll("button").First(b => b.TextContent.Contains("Hromadné generování")).Click();
        cut.Find("[data-bulk-generate-select-all]").Change(true);
        cut.Find("[data-bulk-generate-submit]").Click();

        var request = _apiClient.LastBulkGenerateRequest!;
        Assert.That(request.IssueDate!.Value.Kind, Is.EqualTo(DateTimeKind.Unspecified));
        Assert.That(request.IssueDate.Value, Is.EqualTo(new DateTime(2026, 7, 15)));
        Assert.That(request.DueDate!.Value.Kind, Is.EqualTo(DateTimeKind.Unspecified));
        Assert.That(request.DueDate.Value, Is.EqualTo(new DateTime(2026, 7, 29)));
    }

    // The page reads today from TimeProvider when the generate dialog opens, so after midnight the default issue and
    // due dates move with the clock.
    [Test]
    public void GenerateInvoice_DefaultDates_FollowTheClockAfterMidnight()
    {
        var appId = Guid.NewGuid();
        _apiClient.ParticipantsResult = new PaginatedResponseOfParticipantListItemResponse
        {
            Items = new List<ParticipantListItemResponse>
            {
                new() { ApplicationId = appId, ChildFirstName = "Jan", ChildLastName = "Novák", Status = ApplicationStatus.Approved }
            },
            TotalCount = 1,
            Page = 1,
            PageSize = 1000
        };
        _apiClient.GenerateResult = new GenerateInvoiceResponse { InvoiceId = Guid.NewGuid(), InvoiceNumber = "FV-1", Status = InvoiceStatus.Issued };
        var cut = Render();

        _clock.Advance(TimeSpan.FromDays(1));
        cut.Find("button[title='Vygenerovat fakturu']").Click();
        cut.FindAll("[role='dialog'] select").First().Change(appId.ToString());
        cut.FindAll("button").Last(b => b.TextContent.Trim() == "Vygenerovat").Click();

        var request = _apiClient.LastGenerateRequest!;
        Assert.That(request.IssueDate, Is.EqualTo(new DateTime(2026, 7, 16)));
        Assert.That(request.DueDate, Is.EqualTo(new DateTime(2026, 7, 30)));
    }

    // ============================================================
    // NUMBERING (D-054)
    // ============================================================

    // Above the list: the number the next invoice gets, of which series, and the way to the camp's numbering.
    [Test]
    public void Numbering_PanelShowsTheNextNumberAndItsSeries()
    {
        var cut = Render();

        cut.WaitForAssertion(() => Assert.That(cut.Find("[data-invoice-numbering] [data-next-invoice-number]").TextContent.Trim(),
            Is.EqualTo("Příští číslo faktury: 20260005 (řada pořadatele)")));
        Assert.That(cut.Find("[data-invoice-numbering-open]").TextContent.Trim(), Does.EndWith("Číslování faktur"));
    }

    [Test]
    public void Numbering_CampWithOwnSeries_SaysSo()
    {
        _apiClient.NumberingResult = new CampInvoiceNumberingResponse { Year = 2026, OwnSeriesEnabled = true, NextInvoiceNumber = "LT-2026-01" };

        var cut = Render();

        cut.WaitForAssertion(() => Assert.That(cut.Find("[data-invoice-numbering] [data-next-invoice-number]").TextContent.Trim(),
            Is.EqualTo("Příští číslo faktury: LT-2026-01 (vlastní řada akce)")));
    }

    // A template with {AKCE} and a camp without a code: the panel says why invoices cannot be numbered, before generating.
    [Test]
    public void Numbering_EventCodeMissing_ShowsTheReason()
    {
        _apiClient.NumberingResult = new CampInvoiceNumberingResponse { Year = 2026, NextInvoiceNumberError = InvoiceNumberTemplate.EventCodeMissingError };

        var cut = Render();

        cut.WaitForAssertion(() => Assert.That(cut.Find("[data-invoice-numbering] [data-next-invoice-number-error]").TextContent.Trim(),
            Is.EqualTo(InvoiceNumberTemplate.EventCodeMissingError)));
    }

    // Only a preview: when it does not load, the panel shows no hint instead of an error and the actions stay.
    [Test]
    public void Numbering_HintFailsToLoad_ShowsNothingInItsPlace()
    {
        _apiClient.NumberingException = new HttpRequestException("offline");

        var cut = Render();

        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[data-invoice-numbering-open]"), Has.Count.EqualTo(1)));
        Assert.That(cut.FindAll("[data-next-invoice-number]"), Is.Empty);
        Assert.That(cut.FindAll("[data-next-invoice-number-error]"), Is.Empty);
    }

    [Test]
    public void Numbering_FreeEvent_HasNoNumbering()
    {
        var cut = RenderFreeEvent();

        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[data-free-event-invoices]"), Has.Count.EqualTo(1)));
        Assert.That(cut.FindAll("[data-invoice-numbering]"), Is.Empty);
    }

    // The camp's own series is set in a dialog; after the save the hint shows the new next number.
    [Test]
    public void Numbering_SaveOwnSeries_SendsItAndRefreshesTheNextNumber()
    {
        _apiClient.NumberingResult = new CampInvoiceNumberingResponse
        {
            Year = 2026, OrganizerTemplate = "{RRRR}{NNNN}", OwnNextNumber = 1, NextInvoiceNumber = "20260005",
        };
        var cut = Render();
        cut.WaitForAssertion(() => cut.Find("[data-invoice-numbering] [data-next-invoice-number]"));

        cut.Find("[data-invoice-numbering-open]").Click();
        cut.WaitForAssertion(() => cut.Find("[data-camp-own-series] input[role='switch']"));
        cut.Find("[data-camp-own-series] input[role='switch']").Change(true);
        cut.Find("[data-invoice-template] input").Input("{AKCE}-{RRRR}-{NN}");
        cut.Find("[data-camp-event-code] input").Input("LT");
        cut.WaitForAssertion(() => Assert.That(cut.Find("[data-invoice-preview-numbers]").TextContent,
            Is.EqualTo("LT-2026-01, LT-2026-02, LT-2026-03")));
        _apiClient.NumberingResult = new CampInvoiceNumberingResponse { Year = 2026, OwnSeriesEnabled = true, NextInvoiceNumber = "LT-2026-01" };
        cut.Find("[data-camp-invoice-numbering-save]").Click();

        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[data-camp-invoice-numbering]"), Is.Empty, "the dialog closes"));
        var saved = _apiClient.LastNumberingUpdate!;
        Assert.Multiple(() =>
        {
            Assert.That(saved.OwnSeriesEnabled, Is.True);
            Assert.That(saved.Template, Is.EqualTo("{AKCE}-{RRRR}-{NN}"));
            Assert.That(saved.NextNumber, Is.EqualTo(1));
            Assert.That(saved.EventCode, Is.EqualTo("LT"));
            Assert.That(_notificationService.SuccessMessages, Does.Contain("Číslování faktur akce bylo uloženo."));
        });
        cut.WaitForAssertion(() => Assert.That(cut.Find("[data-invoice-numbering] [data-next-invoice-number]").TextContent.Trim(),
            Is.EqualTo("Příští číslo faktury: LT-2026-01 (vlastní řada akce)")));
    }

    // A camp without an own template yet: switching the own series on offers the suggested template with the event code
    // and the next number the server gave for it (1), not the organizer's template and its next number.
    [Test]
    public void Numbering_FirstOwnSeries_OffersTheSuggestedTemplateFromOne()
    {
        _apiClient.NumberingResult = new CampInvoiceNumberingResponse
        {
            Year = 2026, OrganizerTemplate = "{RRRR}{NNNN}", OwnTemplate = null, OwnNextNumber = 1, NextInvoiceNumber = "20260008",
        };
        var cut = Render();
        cut.Find("[data-invoice-numbering-open]").Click();
        cut.WaitForAssertion(() => cut.Find("[data-camp-own-series] input[role='switch']"));

        cut.Find("[data-camp-own-series] input[role='switch']").Change(true);
        cut.Find("[data-camp-event-code] input").Input("LT");

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-invoice-template] input").GetAttribute("value"), Is.EqualTo(InvoiceNumberTemplate.DefaultCamp));
            Assert.That(cut.Find("[data-invoice-next-number] input").GetAttribute("value"), Is.EqualTo("1"));
            Assert.That(cut.Find("[data-invoice-preview-numbers]").TextContent, Is.EqualTo("LT-2026-001, LT-2026-002, LT-2026-003"));
        });
    }

    // The suggested own template uses {AKCE}: without a code the server would refuse the save, so the code field says so
    // (above the series, in the dialog's first field) and Uložit waits for it; the preview's sample code says it is one.
    [Test]
    public void Numbering_OwnSeriesWithEventCodeToken_RequiresTheCodeBeforeSaving()
    {
        _apiClient.NumberingResult = new CampInvoiceNumberingResponse
        {
            Year = 2026, OrganizerTemplate = "{RRRR}{NNNN}", OwnTemplate = null, OwnNextNumber = 1, NextInvoiceNumber = "20260008",
        };
        var cut = Render();
        cut.Find("[data-invoice-numbering-open]").Click();
        cut.WaitForAssertion(() => cut.Find("[data-camp-own-series] input[role='switch']"));
        Assert.That(cut.Find("[data-camp-event-code]").TextContent, Does.Not.Contain(InvoiceNumberTemplate.EventCodeRequiredError),
            "the organizer's template has no {AKCE}: the code is optional");

        cut.Find("[data-camp-own-series] input[role='switch']").Change(true);

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-camp-event-code]").TextContent, Does.Contain(InvoiceNumberTemplate.EventCodeRequiredError));
            Assert.That(cut.Find("[data-camp-event-code] input").GetAttribute("aria-invalid"), Is.EqualTo("true"));
            Assert.That(cut.Find("[data-camp-invoice-numbering-save]").HasAttribute("disabled"), Is.True);
            Assert.That(cut.Find("[data-invoice-preview-event-code]").TextContent, Does.Contain("dokud nevyplníte zkratku akce"));
        });

        cut.Find("[data-camp-event-code] input").Input("LT");

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-camp-event-code]").TextContent, Does.Not.Contain(InvoiceNumberTemplate.EventCodeRequiredError));
            Assert.That(cut.Find("[data-camp-invoice-numbering-save]").HasAttribute("disabled"), Is.False);
        });
    }

    // The organizer's template uses {AKCE}: a camp without its own series needs a code too.
    [Test]
    public void Numbering_OrganizerTemplateWithEventCodeToken_RequiresTheCodeWithoutAnOwnSeries()
    {
        _apiClient.NumberingResult = new CampInvoiceNumberingResponse
        {
            Year = 2026, OrganizerTemplate = "{AKCE}{RRRR}{NNN}", OwnNextNumber = 1, NextInvoiceNumberError = InvoiceNumberTemplate.EventCodeMissingError,
        };
        var cut = Render();
        cut.Find("[data-invoice-numbering-open]").Click();

        cut.WaitForAssertion(() => Assert.That(cut.Find("[data-camp-event-code]").TextContent,
            Does.Contain(InvoiceNumberTemplate.EventCodeRequiredError)));
        Assert.That(cut.Find("[data-camp-invoice-numbering-save]").HasAttribute("disabled"), Is.True);
    }

    // The server refuses (a next number another invoice has): the reason stays in the open dialog.
    [Test]
    public void Numbering_SaveRefused_ShowsTheServerReasonInTheDialog()
    {
        _apiClient.NumberingResult = new CampInvoiceNumberingResponse
        {
            Year = 2026, OrganizerTemplate = "{RRRR}{NNNN}", OwnSeriesEnabled = true, OwnTemplate = "{RRRR}{NNNN}", OwnNextNumber = 1,
            NextInvoiceNumber = "20260001",
        };
        _apiClient.NumberingUpdateException = ProblemException(409,
            "Pořadové číslo 1 už v této řadě má faktura 20260001. Nastavte vyšší příští číslo.");
        var cut = Render();
        cut.Find("[data-invoice-numbering-open]").Click();
        cut.WaitForAssertion(() => cut.Find("[data-camp-invoice-numbering-save]"));

        cut.Find("[data-camp-invoice-numbering-save]").Click();

        cut.WaitForAssertion(() => Assert.That(cut.Find("[data-camp-invoice-numbering-error]").TextContent.Trim(),
            Is.EqualTo("Pořadové číslo 1 už v této řadě má faktura 20260001. Nastavte vyšší příští číslo.")));
        Assert.That(cut.FindAll("[data-camp-invoice-numbering]"), Has.Count.EqualTo(1));
    }

    private static ApiException<ProblemDetails> ProblemException(int statusCode, string error) =>
        new("error", statusCode, null!, null!, new ProblemDetails { Detail = error }, null!);

    // ============================================================
    // PARTICIPANTS OF THE DIALOGS FAIL TO LOAD (A21)
    // ============================================================

    // The dialogs used to open with an empty participant list and no word about the failure ("nobody to invoice").
    // The message paragraph of the Alert (its icon is a ligature text).
    private static string LoadErrorIn(IRenderedComponent<InvoiceManagementPanel> cut, string dialogSelector) =>
        cut.Find($"{dialogSelector} [data-participants-load-error] p").TextContent.Trim();

    [Test]
    public void GenerateDialog_ParticipantsFailToLoad_SaysSoInTheDialog()
    {
        var cut = Render();
        _apiClient.ParticipantsException = new HttpRequestException("offline");

        cut.Find("[data-inv-generate-btn]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(LoadErrorIn(cut, "[data-inv-generate-modal]"), Is.EqualTo("Nepodařilo se připojit k serveru."));
            Assert.That(cut.Find("[data-inv-generate-modal] [data-participants-load-error]").GetAttribute("role"), Is.EqualTo("alert"));
        });
    }

    [Test]
    public void UploadDialog_ParticipantsFailToLoad_SaysSo_AlsoAfterAFileIsPicked()
    {
        var cut = Render();
        _apiClient.ParticipantsException = new ApiException("Server Error", 500, string.Empty, null!, null);

        cut.Find("button[title='Nahrát fakturu']").Click();
        Assert.That(LoadErrorIn(cut, "[data-inv-upload-modal]"), Is.EqualTo("Nepodařilo se načíst seznam účastníků."));

        // Picking a valid PDF clears the dialog's own error, not the reason the participant list is empty.
        SelectFiles(cut, "Soubor (PDF)", new FakeBrowserFile("faktura.pdf", "application/pdf", 2048));

        Assert.That(LoadErrorIn(cut, "[data-inv-upload-modal]"), Is.EqualTo("Nepodařilo se načíst seznam účastníků."));
    }

    [Test]
    public void BulkGenerateDialog_ParticipantsFailToLoad_SaysSo_InsteadOfNobodyWithoutAnInvoice()
    {
        var cut = Render();
        _apiClient.ParticipantsException = ApiErrorResponses.ServiceError(403, "K táboru nemáte přístup.");

        cut.Find("[data-bulk-generate-open]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(LoadErrorIn(cut, "[data-bulk-generate-modal]"), Does.Contain("K táboru nemáte přístup."));
            Assert.That(cut.FindAll("[data-bulk-generate-empty]"), Is.Empty);
        });
    }

    [Test]
    public void BulkGenerateDialog_NobodyWithoutAnInvoice_StillSaysSo()
    {
        _apiClient.ParticipantsResult.Items = new List<ParticipantListItemResponse>();
        var cut = Render();

        cut.Find("[data-bulk-generate-open]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-bulk-generate-empty]"), Has.Count.EqualTo(1));
            Assert.That(cut.FindAll("[data-participants-load-error]"), Is.Empty);
        });
    }

    // A dialog opened after a failed one starts without the old load error.
    [Test]
    public void ParticipantsLoadAgain_TheOldErrorIsGone()
    {
        var cut = Render();
        _apiClient.ParticipantsException = new HttpRequestException("offline");
        cut.Find("[data-inv-generate-btn]").Click();
        cut.FindAll("[data-inv-generate-modal] button").First(b => b.TextContent.Trim() == "Zrušit").Click();

        _apiClient.ParticipantsException = null;
        cut.Find("button[title='Nahrát fakturu']").Click();

        Assert.That(cut.FindAll("[data-participants-load-error]"), Is.Empty);
    }

    [Test]
    public void BulkUpload_ParticipantsFailToLoad_SaysWhyNoFileIsMatched()
    {
        var cut = Render();
        cut.Find("button[title='Hromadné nahrání faktur']").Click();
        _apiClient.ParticipantsException = new HttpRequestException("offline");

        SelectFiles(cut, "Soubory (PDF)", new FakeBrowserFile("jan_novak.pdf", "application/pdf", 1024));

        Assert.Multiple(() =>
        {
            Assert.That(LoadErrorIn(cut, "[data-inv-bulk-upload-modal]"), Is.EqualTo("Nepodařilo se připojit k serveru."));
            Assert.That(cut.FindAll("[data-bulk-status-unmatched]"), Has.Count.EqualTo(1));
        });
    }

    // ============================================================
    // UPLOAD INVOICE BUTTON
    // ============================================================

    [Test]
    public void RendersUploadInvoiceButton()
    {
        var cut = Render();
        var btn = cut.FindAll("button[title='Nahrát fakturu']");
        Assert.That(btn, Has.Count.EqualTo(1));
        Assert.That(btn[0].TextContent, Does.Contain("Nahrát fakturu"));
    }

    // ============================================================
    // UPLOAD INVOICE MODAL
    // ============================================================

    [Test]
    public void UploadButton_OpensModal_WithParticipantDropdown()
    {
        _apiClient.ParticipantsResult.Items = new List<ParticipantListItemResponse>
        {
            new() { ApplicationId = Guid.NewGuid(), ChildFirstName = "Jan", ChildLastName = "Novák" },
            new() { ApplicationId = Guid.NewGuid(), ChildFirstName = "Petr", ChildLastName = "Dvořák" }
        };
        var cut = Render();

        var btn = cut.Find("button[title='Nahrát fakturu']");
        btn.Click();

        Assert.That(cut.Markup, Does.Contain("Nahrát fakturu"));
        Assert.That(cut.Markup, Does.Contain("Jan Novák"));
        Assert.That(cut.Markup, Does.Contain("Petr Dvořák"));
    }

    [Test]
    public void UploadModal_ShowsItsFields()
    {
        var cut = Render();
        var dialog = OpenModal(cut, "button[title='Nahrát fakturu']");

        Assert.That(dialog.TextContent, Does.Contain("Nahrajte externí fakturu ve formátu PDF."));
        Assert.That(cut.Find("[data-upload-participant-select] option").TextContent.Trim(), Is.EqualTo("— Vyberte účastníka —"));
        var labels = dialog.QuerySelectorAll("label").Select(l => l.TextContent.Trim()).ToList();
        Assert.That(labels, Is.SupersetOf(new[] { "Soubor (PDF)", "Částka (Kč)", "Splatnost", "Variabilní symbol (nepovinné)" }));
        Assert.That(dialog.QuerySelectorAll("input[type='file']"), Has.Length.EqualTo(1));
        Assert.That(cut.Find("[data-upload-amount]").GetAttribute("type"), Is.EqualTo("number"));
        Assert.That(cut.Find("[data-upload-due-date]").GetAttribute("value"), Is.EqualTo("2026-07-29"));
        Assert.That(cut.Find("[data-upload-variable-symbol]").GetAttribute("maxlength"), Is.EqualTo("20"));
    }

    [Test]
    public void UploadModal_SubmitButtonDisabled_WhenNoParticipant()
    {
        var cut = Render();

        var btn = cut.Find("button[title='Nahrát fakturu']");
        btn.Click();

        var uploadBtn = cut.FindAll("[role='dialog'] button").Last(b => b.TextContent.Trim() == "Nahrát");
        Assert.That(uploadBtn.GetAttribute("disabled"), Is.Not.Null);
    }

    [Test]
    public void UploadModal_Close_ResetsState()
    {
        var appId = Guid.NewGuid();
        _apiClient.ParticipantsResult.Items = new List<ParticipantListItemResponse>
        {
            new() { ApplicationId = appId, ChildFirstName = "Jan", ChildLastName = "Novák" }
        };
        var cut = Render();

        // Open modal
        var btn = cut.Find("button[title='Nahrát fakturu']");
        btn.Click();

        // Select participant and type an amount
        var selects = cut.FindAll("[role='dialog'] select");
        selects.First().Change(appId.ToString());
        cut.Find("[data-upload-amount]").Change("1500");

        // Close modal
        var closeBtn = cut.FindAll("[role='dialog'] button").First(b => b.TextContent.Trim() == "Zrušit");
        closeBtn.Click();
        Assert.That(cut.FindAll("[role='dialog']"), Has.Count.EqualTo(0));

        // Reopened, the form is empty again
        cut.Find("button[title='Nahrát fakturu']").Click();
        Assert.That(cut.Find("[data-upload-participant-select]").GetAttribute("value") ?? "", Is.Empty);
        Assert.That(cut.Find("[data-upload-amount]").GetAttribute("value"), Is.EqualTo("0"));
    }

    [Test]
    public void UploadModal_LoadsParticipants_FromApi()
    {
        _apiClient.ParticipantsResult.Items = new List<ParticipantListItemResponse>
        {
            new() { ApplicationId = Guid.NewGuid(), ChildFirstName = "Anna", ChildLastName = "Šťastná" }
        };
        var cut = Render();

        var btn = cut.Find("button[title='Nahrát fakturu']");
        btn.Click();

        Assert.That(_apiClient.LastParticipantsCampId, Is.EqualTo(TestCampId));
        Assert.That(cut.Markup, Does.Contain("Anna Šťastná"));
    }

    // ============================================================
    // UPLOAD INVOICE - SUBMIT
    // ============================================================

    private IRenderedComponent<InvoiceManagementPanel> RenderUploadModalFor(Guid applicationId)
    {
        _apiClient.ParticipantsResult.Items = new List<ParticipantListItemResponse>
        {
            new() { ApplicationId = applicationId, ChildFirstName = "Anna", ChildLastName = "Šťastná", Status = ApplicationStatus.Approved }
        };
        var cut = Render();
        cut.Find("button[title='Nahrát fakturu']").Click();
        cut.Find("[data-upload-participant-select]").Change(applicationId.ToString());
        return cut;
    }

    private static void SelectFiles(IRenderedComponent<InvoiceManagementPanel> cut, string dropZoneLabel, params IBrowserFile[] files)
    {
        var input = cut.FindComponents<TmFileDropZone>().Single(z => z.Instance.Label == dropZoneLabel).FindComponent<InputFile>();
        cut.InvokeAsync(() => input.Instance.OnChange.InvokeAsync(new InputFileChangeEventArgs(files))).GetAwaiter().GetResult();
    }

    private static IElement UploadSubmit(IRenderedComponent<InvoiceManagementPanel> cut) =>
        cut.FindAll("[role='dialog'] button").Last(b => b.TextContent.Trim() is "Nahrát" or "Nahradit a nahrát");

    [Test]
    public void UploadInvoice_SendsFileAmountDueDateAndVariableSymbol()
    {
        var appId = Guid.NewGuid();
        var cut = RenderUploadModalFor(appId);

        SelectFiles(cut, "Soubor (PDF)", new FakeBrowserFile("faktura.pdf", "application/pdf", 2048));
        cut.Find("[data-upload-amount]").Change("1490.50");
        cut.Find("[data-upload-due-date]").Change("2026-08-31");
        cut.Find("[data-upload-variable-symbol]").Change("2026001");
        UploadSubmit(cut).Click();

        Assert.Multiple(() =>
        {
            Assert.That(_apiClient.LastUploadApplicationId, Is.EqualTo(appId));
            Assert.That(_apiClient.LastUploadFileName, Is.EqualTo("faktura.pdf"));
            Assert.That(_apiClient.LastUploadAmount, Is.EqualTo(1490.50m));
            Assert.That(_apiClient.LastUploadDueDate, Is.EqualTo(new DateTime(2026, 8, 31)));
            Assert.That(_apiClient.LastUploadDueDate.Kind, Is.Not.EqualTo(DateTimeKind.Utc));
            Assert.That(_apiClient.LastUploadVariableSymbol, Is.EqualTo("2026001"));
            Assert.That(_apiClient.LastUploadReplace, Is.False);
            Assert.That(_notificationService.LastSuccessMessage, Is.EqualTo("Faktura FA-EXT-001 byla vystavena."));
            Assert.That(cut.FindAll("[role='dialog']"), Is.Empty);
            Assert.That(_apiClient.InvoicesCallCount, Is.EqualTo(2), "the list is reloaded after the upload");
        });
    }

    [Test]
    public void UploadInvoice_EmptyVariableSymbol_IsSentAsNull()
    {
        var cut = RenderUploadModalFor(Guid.NewGuid());

        SelectFiles(cut, "Soubor (PDF)", new FakeBrowserFile("faktura.pdf", "application/pdf", 2048));
        cut.Find("[data-upload-amount]").Change("1000");
        UploadSubmit(cut).Click();

        Assert.That(_apiClient.UploadInvoiceCallCount, Is.EqualTo(1));
        Assert.That(_apiClient.LastUploadVariableSymbol, Is.Null);
    }

    [Test]
    public void UploadInvoice_ForParticipantWithInvoice_RequiresConfirmationAndSendsReplace()
    {
        var appId = Guid.NewGuid();
        _apiClient.InvoicesResult.Items = new List<CampInvoiceListItemResponse>
        {
            CreateInvoice(applicationId: appId, status: InvoiceStatus.Sent)
        };
        var cut = RenderUploadModalFor(appId);
        SelectFiles(cut, "Soubor (PDF)", new FakeBrowserFile("faktura.pdf", "application/pdf", 2048));
        cut.Find("[data-upload-amount]").Change("1000");
        Assert.That(UploadSubmit(cut).HasAttribute("disabled"), Is.True, "replacing needs the confirmation");

        cut.Find("[data-upload-replace-confirm]").Change(true);
        Assert.That(UploadSubmit(cut).TextContent.Trim(), Is.EqualTo("Nahradit a nahrát"));
        UploadSubmit(cut).Click();

        Assert.That(_apiClient.LastUploadReplace, Is.True);
    }

    [TestCase("faktura.docx", 2048, "Povolený formát je pouze PDF.")]
    [TestCase("faktura.pdf", 11L * 1024 * 1024, "Maximální velikost souboru je 10 MB.")]
    public void UploadInvoice_RejectsInvalidFile(string fileName, long size, string expectedError)
    {
        var cut = RenderUploadModalFor(Guid.NewGuid());

        SelectFiles(cut, "Soubor (PDF)", new FakeBrowserFile(fileName, "application/octet-stream", size));
        cut.Find("[data-upload-amount]").Change("1000");

        Assert.That(cut.Find("[data-upload-error]").TextContent.Trim(), Is.EqualTo(expectedError));
        Assert.That(UploadSubmit(cut).HasAttribute("disabled"), Is.True);
        Assert.That(_apiClient.UploadInvoiceCallCount, Is.Zero);
    }

    private static IEnumerable<TestCaseData> UploadErrors()
    {
        yield return new TestCaseData(ApiErrorResponses.ServiceError(409, "Uhrazenou fakturu nelze nahradit."), "Uhrazenou fakturu nelze nahradit.")
            .SetArgDisplayNames("service error");
        yield return new TestCaseData(new ApiException("Error", 500, null!, null!, null!), "Nahrání faktury se nezdařilo.")
            .SetArgDisplayNames("ApiException without body");
        yield return new TestCaseData(new HttpRequestException("down"), "Nepodařilo se připojit k serveru.")
            .SetArgDisplayNames("HttpRequestException");
        yield return new TestCaseData(new InvalidOperationException("boom"), "Nastala neočekávaná chyba. Zkuste to prosím znovu.")
            .SetArgDisplayNames("unexpected exception");
    }

    [TestCaseSource(nameof(UploadErrors))]
    public void UploadInvoice_Failure_ShowsErrorAndKeepsTheModalOpen(Exception error, string expectedError)
    {
        _apiClient.UploadInvoiceException = error;
        var cut = RenderUploadModalFor(Guid.NewGuid());

        SelectFiles(cut, "Soubor (PDF)", new FakeBrowserFile("faktura.pdf", "application/pdf", 2048));
        cut.Find("[data-upload-amount]").Change("1000");
        UploadSubmit(cut).Click();

        Assert.That(cut.Find("[data-upload-error]").TextContent.Trim(), Is.EqualTo(expectedError));
        Assert.That(cut.FindAll("[role='dialog']"), Has.Count.EqualTo(1));
        Assert.That(_apiClient.InvoicesCallCount, Is.EqualTo(1));
    }

    // ============================================================
    // BULK UPLOAD BUTTON
    // ============================================================

    [Test]
    public void RendersBulkUploadButton()
    {
        var cut = Render();
        var btn = cut.FindAll("button[title='Hromadné nahrání faktur']");
        Assert.That(btn, Has.Count.EqualTo(1));
        Assert.That(btn[0].TextContent, Does.Contain("Hromadné nahrání"));
    }

    [Test]
    public void BulkUploadButton_OpensModal()
    {
        var cut = Render();
        var btn = cut.Find("button[title='Hromadné nahrání faktur']");
        btn.Click();

        Assert.That(cut.Markup, Does.Contain("Hromadné nahrání faktur"));
        var dialogs = cut.FindAll("[role='dialog']");
        Assert.That(dialogs, Has.Count.EqualTo(1));
    }

    [Test]
    public void BulkUploadModal_ShowsItsFields()
    {
        var cut = Render();
        var dialog = OpenModal(cut, "button[title='Hromadné nahrání faktur']");

        Assert.That(dialog.QuerySelector("h3")!.TextContent.Trim(), Is.EqualTo("Hromadné nahrání faktur"));
        Assert.That(dialog.TextContent, Does.Contain("Soubory budou přiřazeny účastníkům podle názvu souboru (jméno_příjmení.pdf)."));
        var labels = dialog.QuerySelectorAll("label").Select(l => l.TextContent.Trim()).ToList();
        Assert.That(labels, Is.SupersetOf(new[] { "Soubory (PDF)", "Částka (Kč)", "Splatnost" }));
        Assert.That(dialog.QuerySelector("input[type='file']")!.HasAttribute("multiple"), Is.True);
        Assert.That(cut.Find("[data-bulk-amount]").GetAttribute("type"), Is.EqualTo("number"));
        Assert.That(cut.Find("[data-bulk-due-date]").GetAttribute("value"), Is.EqualTo("2026-07-29"));
    }

    [Test]
    public void BulkUploadModal_CanClose()
    {
        var cut = Render();
        var btn = cut.Find("button[title='Hromadné nahrání faktur']");
        btn.Click();

        Assert.That(cut.FindAll("[role='dialog']"), Has.Count.EqualTo(1));

        var closeBtn = cut.FindAll("[role='dialog'] button").First(b => b.TextContent.Trim() == "Zrušit");
        closeBtn.Click();

        Assert.That(cut.FindAll("[role='dialog']"), Has.Count.EqualTo(0));
    }

    [Test]
    public void BulkUploadModal_UploadButtonDisabled_WhenNoFiles()
    {
        var cut = Render();
        var btn = cut.Find("button[title='Hromadné nahrání faktur']");
        btn.Click();

        var uploadBtn = cut.Find("[data-bulk-upload-submit]");
        Assert.That(uploadBtn.GetAttribute("disabled"), Is.Not.Null);
    }

    // ============================================================
    // BULK UPLOAD - FILE SELECTION AND MATCHING
    // ============================================================

    private IRenderedComponent<InvoiceManagementPanel> RenderBulkUpload(params ParticipantListItemResponse[] participants)
    {
        _apiClient.ParticipantsResult.Items = participants.ToList();
        var cut = Render();
        cut.Find("button[title='Hromadné nahrání faktur']").Click();
        return cut;
    }

    private static ParticipantListItemResponse Participant(Guid id, string firstName, string lastName) =>
        new() { ApplicationId = id, ChildFirstName = firstName, ChildLastName = lastName, Status = ApplicationStatus.Approved };

    private static FakeBrowserFile Pdf(string name, long size = 1024) => new(name, "application/pdf", size);

    private static void SelectBulkFiles(IRenderedComponent<InvoiceManagementPanel> cut, params IBrowserFile[] files) =>
        SelectFiles(cut, "Soubory (PDF)", files);

    private static List<string> MappingRows(IRenderedComponent<InvoiceManagementPanel> cut) =>
        cut.FindAll("[data-bulk-mapping-row]").Select(r => r.QuerySelector("td")!.TextContent.Trim()).ToList();

    [TestCase("jan_novák.pdf")]
    [TestCase("novák_jan.pdf")]
    [TestCase("JAN_NOVÁK.pdf")]
    [TestCase("jan-novák.pdf")]
    [TestCase("jan novák.pdf")]
    public void BulkUpload_MatchesFileNameToParticipant(string fileName)
    {
        var cut = RenderBulkUpload(Participant(Guid.NewGuid(), "Jan", "Novák"));

        SelectBulkFiles(cut, Pdf(fileName));

        Assert.That(MappingRows(cut), Is.EqualTo(new[] { fileName }));
        Assert.That(cut.FindAll("[data-bulk-status-matched]"), Has.Count.EqualTo(1));
        Assert.That(cut.FindAll("[data-bulk-status-unmatched]"), Is.Empty);
    }

    [Test]
    public void BulkUpload_ShowsPreviewTable_WithMatchedAndUnmatchedFiles()
    {
        var cut = RenderBulkUpload(
            Participant(Guid.NewGuid(), "Jan", "Novák"),
            Participant(Guid.NewGuid(), "Petr", "Dvořák"));

        SelectBulkFiles(cut, Pdf("jan_novák.pdf"), Pdf("petr_dvořák.pdf"), Pdf("neznamy_clovek.pdf"));

        Assert.That(MappingRows(cut), Is.EqualTo(new[] { "jan_novák.pdf", "petr_dvořák.pdf", "neznamy_clovek.pdf" }));
        Assert.That(cut.FindAll("[data-bulk-status-matched]"), Has.Count.EqualTo(2));
        Assert.That(cut.FindAll("[data-bulk-status-unmatched]").Single().TextContent, Does.Contain("Nepřiřazeno"));
        Assert.That(cut.Find("[role='dialog']").TextContent, Does.Contain("Přiřazeno: 2 z 3 souborů"));
    }

    [Test]
    public void BulkUpload_ManualParticipantSelection_MatchesTheFile()
    {
        var appId = Guid.NewGuid();
        var cut = RenderBulkUpload(Participant(appId, "Jan", "Novák"), Participant(Guid.NewGuid(), "Anna", "Šťastná"));
        SelectBulkFiles(cut, Pdf("unknown.pdf"));
        Assert.That(cut.FindAll("[data-bulk-status-unmatched]"), Has.Count.EqualTo(1));

        var select = cut.Find("[data-bulk-mapping-select]");
        Assert.That(select.QuerySelectorAll("option").Select(o => o.TextContent.Trim()),
            Is.EqualTo(new[] { "— Nepřiřazeno —", "Jan Novák", "Anna Šťastná" }));
        select.Change(appId.ToString());

        Assert.That(cut.FindAll("[data-bulk-status-matched]"), Has.Count.EqualTo(1));
        Assert.That(cut.FindAll("[data-bulk-status-unmatched]"), Is.Empty);
    }

    // The page itself drops files that are not PDFs or exceed 10 MB (the drop zone only hints at the limits).
    [Test]
    public void BulkUpload_SkipsNonPdfAndOversizedFiles()
    {
        var cut = RenderBulkUpload(Participant(Guid.NewGuid(), "Jan", "Novák"));

        SelectBulkFiles(cut,
            Pdf("jan_novák.pdf"),
            new FakeBrowserFile("photo.jpg", "image/jpeg", 1024),
            new FakeBrowserFile("smlouva.docx", "application/vnd.openxmlformats-officedocument.wordprocessingml.document", 1024),
            Pdf("toolarge.pdf", 11L * 1024 * 1024));

        Assert.That(MappingRows(cut), Is.EqualTo(new[] { "jan_novák.pdf" }));
        Assert.That(cut.FindAll("[data-bulk-upload-error]"), Is.Empty);
    }

    [Test]
    public void BulkUpload_OnlyInvalidFiles_ShowsErrorAndNoPreview()
    {
        var cut = RenderBulkUpload(Participant(Guid.NewGuid(), "Jan", "Novák"));

        SelectBulkFiles(cut, new FakeBrowserFile("photo.jpg", "image/jpeg", 1024), Pdf("toolarge.pdf", 11L * 1024 * 1024));

        Assert.That(cut.Find("[data-bulk-upload-error]").TextContent.Trim(), Is.EqualTo("Nebyly vybrány žádné platné PDF soubory."));
        Assert.That(cut.FindAll("[data-bulk-mapping-row]"), Is.Empty);
        Assert.That(cut.Find("[data-bulk-upload-submit]").HasAttribute("disabled"), Is.True);
    }

    [Test]
    public void BulkUpload_NoMatchedFile_DisablesUpload()
    {
        var cut = RenderBulkUpload(Participant(Guid.NewGuid(), "Jan", "Novák"));

        SelectBulkFiles(cut, Pdf("unknown.pdf"));

        Assert.That(cut.Find("[data-bulk-upload-submit]").HasAttribute("disabled"), Is.True);
    }

    // ============================================================
    // BULK UPLOAD - UPLOAD
    // ============================================================

    [Test]
    public void BulkUpload_UploadsEveryMatchedFileWithTheAmountAndDueDate()
    {
        var appId1 = Guid.NewGuid();
        var appId2 = Guid.NewGuid();
        var cut = RenderBulkUpload(Participant(appId1, "Jan", "Novák"), Participant(appId2, "Petr", "Dvořák"));
        SelectBulkFiles(cut, Pdf("jan_novák.pdf"), Pdf("petr_dvořák.pdf"), Pdf("unknown.pdf"));

        cut.Find("[data-bulk-amount]").Change("2500");
        cut.Find("[data-bulk-due-date]").Change("2026-08-15");
        cut.Find("[data-bulk-upload-submit]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(_apiClient.AllUploadApplicationIds, Is.EqualTo(new[] { appId1, appId2 }), "the unmatched file is not uploaded");
            Assert.That(_apiClient.LastUploadAmount, Is.EqualTo(2500m));
            Assert.That(_apiClient.LastUploadDueDate, Is.EqualTo(new DateTime(2026, 8, 15)));
            Assert.That(_notificationService.LastSuccessMessage, Is.EqualTo("Úspěšně nahrány 2 faktury."));
            Assert.That(cut.FindAll("[role='dialog']"), Is.Empty);
            Assert.That(_apiClient.InvoicesCallCount, Is.EqualTo(2), "the invoice list is reloaded after the upload");
        });
    }

    [Test]
    public void BulkUpload_PartialFailure_ShowsWarning()
    {
        var cut = RenderBulkUpload(Participant(Guid.NewGuid(), "Jan", "Novák"));
        _apiClient.UploadInvoiceException = new HttpRequestException("down");
        SelectBulkFiles(cut, Pdf("jan_novák.pdf"));

        cut.Find("[data-bulk-amount]").Change("1500");
        cut.Find("[data-bulk-upload-submit]").Click();

        Assert.That(_notificationService.LastWarningMessage, Is.EqualTo("Nahráno 0 faktur, 1 selhala."));
    }

    [Test]
    public void BulkUpload_ZeroAmount_ShowsErrorAndUploadsNothing()
    {
        var cut = RenderBulkUpload(Participant(Guid.NewGuid(), "Jan", "Novák"));
        SelectBulkFiles(cut, Pdf("jan_novák.pdf"));

        cut.Find("[data-bulk-upload-submit]").Click();

        Assert.That(cut.Find("[data-bulk-upload-error]").TextContent.Trim(), Is.EqualTo("Částka musí být větší než 0."));
        Assert.That(_apiClient.UploadInvoiceCallCount, Is.Zero);
        Assert.That(cut.FindAll("[role='dialog']"), Has.Count.EqualTo(1));
    }

    // ============================================================
    // MODAL ARIA ATTRIBUTES
    // ============================================================

    [TestCase("button[title='Zaznamenat platbu']", "payment-modal-title")]
    [TestCase("button[title='Stornovat']", "cancel-modal-title")]
    [TestCase("button[title='Vygenerovat fakturu']", "generate-modal-title")]
    [TestCase("button[title='Nahrát fakturu']", "upload-modal-title")]
    [TestCase("button[title='Hromadné nahrání faktur']", "bulk-upload-modal-title")]
    public void Modal_IsAnAriaModalDialogLabelledByItsHeading(string openButtonSelector, string titleId)
    {
        _apiClient.InvoicesResult.Items = new List<CampInvoiceListItemResponse> { CreateInvoice(status: InvoiceStatus.Issued) };
        var cut = Render();

        var dialog = OpenModal(cut, openButtonSelector);

        Assert.That(dialog.GetAttribute("aria-modal"), Is.EqualTo("true"));
        Assert.That(dialog.GetAttribute("aria-labelledby"), Is.EqualTo(titleId));
        Assert.That(dialog.QuerySelector($"#{titleId}"), Is.Not.Null);
    }

    // B-184: the invoice dialogs had two looks of footer buttons (h-10 font-medium from the page, py-2.5 font-semibold
    // from the tab); one look now, 44 px high like Modal's footer.
    [TestCase("button[title='Zaznamenat platbu']")]
    [TestCase("button[title='Stornovat']")]
    [TestCase("button[title='Vygenerovat fakturu']")]
    [TestCase("button[title='Nahrát fakturu']")]
    [TestCase("button[title='Hromadné nahrání faktur']")]
    [TestCase("[data-bulk-generate-open]")]
    [TestCase("[data-bulk-send-open]")]
    [TestCase("button[title='Náhled PDF']")]
    public void DialogFooterButtons_HaveOneLook(string openSelector)
    {
        GivenOneInvoiceableParticipant();
        _apiClient.InvoicesResult.Items = new List<CampInvoiceListItemResponse> { CreateInvoice(status: InvoiceStatus.Issued) };
        var cut = Render();

        var dialog = OpenModal(cut, openSelector);
        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[role='dialog'] [data-preview-loading]"), Is.Empty));

        var buttons = cut.Find("[role='dialog']").QuerySelectorAll("div.border-t").Last().QuerySelectorAll("button");
        Assert.That(buttons, Is.Not.Empty);
        Assert.That(buttons.Select(b => b.ClassList.Contains("h-11") && b.ClassList.Contains("px-5") && b.ClassList.Contains("font-semibold")),
            Is.All.True, string.Join(" | ", buttons.Select(b => b.ClassName)));
    }

    // O15: the labels of the invoice dialogs ("Částka (Kč)", "Prefix čísla faktury", "Důvod storna", "Variabilní symbol" …)
    // were not bound to their inputs: a screen reader read the placeholder example ("Zadejte částku", "Např. FV-2026")
    // as the name and a click on the label did not focus the field. (Moved from the camp detail tab tests.)
    private IRenderedComponent<InvoiceManagementPanel> RenderWithASentInvoice()
    {
        _apiClient.InvoicesResult.Items = new List<CampInvoiceListItemResponse> { CreateInvoice(status: InvoiceStatus.Sent) };
        var cut = Render();
        cut.Find("[data-invoices-table]");
        return cut;
    }

    private static void AssertDialogFieldsAreLabelled(IRenderedComponent<InvoiceManagementPanel> cut, string dialogSelector)
    {
        var dialog = cut.Find(dialogSelector);
        Assert.Multiple(() =>
        {
            // The label of the file drop zone ("Soubor (PDF)") belongs to the shared TmFileDropZone component, whose
            // hidden input has its own aria-label; it is not one of the fields of these dialogs.
            Assert.That(LabelBinding.UnboundLabels(dialog).Where(label => !label.StartsWith("Soubor", StringComparison.Ordinal)),
                Is.Empty, "labels without a control");
            Assert.That(LabelBinding.UnnamedControls(dialog), Is.Empty, "controls named only by a placeholder or not at all");
        });
    }

    [Test]
    public void InvoiceDialog_RecordPayment_LabelsItsAmount()
    {
        var cut = RenderWithASentInvoice();

        cut.Find("button[title='Zaznamenat platbu']").Click();

        AssertDialogFieldsAreLabelled(cut, "[data-inv-payment-modal]");
    }

    [Test]
    public void InvoiceDialog_Cancel_LabelsItsReason()
    {
        var cut = RenderWithASentInvoice();

        OpenRowMenus(cut);
        cut.Find("button[title='Stornovat']").Click();

        AssertDialogFieldsAreLabelled(cut, "[data-inv-cancel-modal]");
    }

    [Test]
    public void InvoiceDialog_Generate_LabelsItsFields()
    {
        var cut = RenderWithASentInvoice();

        cut.Find("[data-inv-generate-btn]").Click();

        AssertDialogFieldsAreLabelled(cut, "[data-inv-generate-modal]");
    }

    [Test]
    public void InvoiceDialog_Upload_LabelsItsFields()
    {
        var cut = RenderWithASentInvoice();

        cut.Find("[data-inv-upload-btn]").Click();

        AssertDialogFieldsAreLabelled(cut, "[data-inv-upload-modal]");
    }

    [Test]
    public void InvoiceDialog_BulkUpload_LabelsItsFields()
    {
        var cut = RenderWithASentInvoice();

        cut.Find("[data-inv-bulk-upload-btn]").Click();

        AssertDialogFieldsAreLabelled(cut, "[data-inv-bulk-upload-modal]");
    }

    // ============================================================
    // HELPERS
    // ============================================================

    private static CampInvoiceListItemResponse CreateInvoice(
        Guid? id = null,
        string invoiceNumber = "FAK-2024-001",
        string? firstName = "Test",
        string? lastName = "Účastník",
        decimal amount = 1500m,
        string currency = "CZK",
        InvoiceStatus status = InvoiceStatus.Issued,
        DateTime? dueDate = null,
        DateTime? paidAt = null,
        Guid? applicationId = null,
        bool isGenerated = true,
        DateTime? sentAt = null)
    {
        return new CampInvoiceListItemResponse
        {
            Id = id ?? Guid.NewGuid(),
            InvoiceNumber = invoiceNumber,
            ChildFirstName = firstName,
            ChildLastName = lastName,
            Amount = amount,
            Currency = currency,
            Status = status,
            DueDate = dueDate ?? new DateTime(2024, 7, 1),
            PaidAt = paidAt,
            ApplicationId = applicationId ?? Guid.NewGuid(),
            IsGenerated = isGenerated,
            SentAt = sentAt
        };
    }

    // ============================================================
    // BULK GENERATE TESTS
    // ============================================================

    [Test]
    public void RendersBulkGenerateButton()
    {
        var cut = Render();
        var btn = cut.FindAll("button").FirstOrDefault(b => b.TextContent.Contains("Hromadné generování"));
        Assert.That(btn, Is.Not.Null);
    }

    [Test]
    public void BulkGenerateButton_OpensModal()
    {
        _apiClient.ParticipantsResult = new PaginatedResponseOfParticipantListItemResponse
        {
            Items = new List<ParticipantListItemResponse>
            {
                new() { ApplicationId = Guid.NewGuid(), ChildFirstName = "Jan", ChildLastName = "Novák", Status = ApplicationStatus.Approved }
            },
            TotalCount = 1, Page = 1, PageSize = 1000
        };

        var cut = Render();
        cut.FindAll("button").First(b => b.TextContent.Contains("Hromadné generování")).Click();

        Assert.That(cut.Markup, Does.Contain("data-bulk-generate-modal"));
        Assert.That(cut.Markup, Does.Contain("Hromadné generování faktur"));
    }

    // Only approved applications are invoiced; new, rejected and cancelled ones are not offered.
    [Test]
    public void BulkGenerateModal_OffersOnlyApprovedApplications()
    {
        var approved = Guid.NewGuid();
        _apiClient.ParticipantsResult = new PaginatedResponseOfParticipantListItemResponse
        {
            Items = new List<ParticipantListItemResponse>
            {
                new() { ApplicationId = approved, ChildFirstName = "Jan", ChildLastName = "Schválený", Status = ApplicationStatus.Approved },
                new() { ApplicationId = Guid.NewGuid(), ChildFirstName = "Eva", ChildLastName = "Nová", Status = ApplicationStatus.New },
                new() { ApplicationId = Guid.NewGuid(), ChildFirstName = "Petr", ChildLastName = "Doplňující", Status = ApplicationStatus.PendingCompletion },
                new() { ApplicationId = Guid.NewGuid(), ChildFirstName = "Ola", ChildLastName = "Zamítnutá", Status = ApplicationStatus.Rejected },
                new() { ApplicationId = Guid.NewGuid(), ChildFirstName = "Ivo", ChildLastName = "Zrušený", Status = ApplicationStatus.Cancelled }
            },
            TotalCount = 5, Page = 1, PageSize = 1000
        };
        var cut = Render();
        cut.Find("[data-bulk-generate-open]").Click();

        var offered = cut.Find("[data-bulk-generate-list]").TextContent;
        Assert.That(offered, Does.Contain("Jan Schválený"));
        Assert.That(offered, Does.Not.Contain("Nová").And.Not.Contain("Doplňující").And.Not.Contain("Zamítnutá").And.Not.Contain("Zrušený"));

        cut.Find("[data-bulk-generate-select-all]").Change(true);
        cut.Find("[data-bulk-generate-submit]").Click();

        Assert.That(_apiClient.LastBulkGenerateRequest!.ApplicationIds, Is.EqualTo(new[] { approved }));
    }

    [Test]
    public void BulkGenerateModal_ShowsParticipantsWithoutInvoice()
    {
        var appId1 = Guid.NewGuid();
        var appId2 = Guid.NewGuid();
        _apiClient.ParticipantsResult = new PaginatedResponseOfParticipantListItemResponse
        {
            Items = new List<ParticipantListItemResponse>
            {
                new() { ApplicationId = appId1, ChildFirstName = "Jan", ChildLastName = "Novák", Status = ApplicationStatus.Approved },
                new() { ApplicationId = appId2, ChildFirstName = "Petra", ChildLastName = "Svobodová", Status = ApplicationStatus.Approved }
            },
            TotalCount = 2, Page = 1, PageSize = 1000
        };

        // No invoices - both participants should be available
        var cut = Render();
        cut.FindAll("button").First(b => b.TextContent.Contains("Hromadné generování")).Click();

        Assert.That(cut.Markup, Does.Contain("Jan Novák"));
        Assert.That(cut.Markup, Does.Contain("Petra Svobodová"));
    }

    [Test]
    public void BulkGenerateModal_FiltersOutParticipantsWithInvoice()
    {
        var appId1 = Guid.NewGuid();
        var appId2 = Guid.NewGuid();
        _apiClient.ParticipantsResult = new PaginatedResponseOfParticipantListItemResponse
        {
            Items = new List<ParticipantListItemResponse>
            {
                new() { ApplicationId = appId1, ChildFirstName = "Jan", ChildLastName = "Novák", Status = ApplicationStatus.Approved },
                new() { ApplicationId = appId2, ChildFirstName = "Petra", ChildLastName = "Svobodová", Status = ApplicationStatus.Approved }
            },
            TotalCount = 2, Page = 1, PageSize = 1000
        };

        // appId1 already has an invoice
        _apiClient.InvoicesResult = new PaginatedResponseOfCampInvoiceListItemResponse
        {
            Items = new List<CampInvoiceListItemResponse>
            {
                CreateInvoice(applicationId: appId1)
            },
            TotalCount = 1, Page = 1, PageSize = 1000
        };

        var cut = Render();
        cut.FindAll("button").First(b => b.TextContent.Contains("Hromadné generování")).Click();

        Assert.That(cut.Markup, Does.Not.Contain("Jan Novák"));
        Assert.That(cut.Markup, Does.Contain("Petra Svobodová"));
    }

    [Test]
    public void BulkGenerateModal_OffersParticipantWhoseInvoiceWasCancelled()
    {
        var cancelledAppId = Guid.NewGuid();
        var activeAppId = Guid.NewGuid();
        _apiClient.ParticipantsResult = new PaginatedResponseOfParticipantListItemResponse
        {
            Items = new List<ParticipantListItemResponse>
            {
                new() { ApplicationId = cancelledAppId, ChildFirstName = "Jan", ChildLastName = "Stornovaný", Status = ApplicationStatus.Approved },
                new() { ApplicationId = activeAppId, ChildFirstName = "Petra", ChildLastName = "Fakturovaná", Status = ApplicationStatus.Approved }
            },
            TotalCount = 2, Page = 1, PageSize = 1000
        };
        _apiClient.InvoicesResult = new PaginatedResponseOfCampInvoiceListItemResponse
        {
            Items = new List<CampInvoiceListItemResponse>
            {
                CreateInvoice(applicationId: cancelledAppId, status: InvoiceStatus.Cancelled, invoiceNumber: "FAK-2024-010"),
                CreateInvoice(applicationId: activeAppId, status: InvoiceStatus.Issued, invoiceNumber: "FAK-2024-011")
            },
            TotalCount = 2, Page = 1, PageSize = 1000
        };

        var cut = Render();
        cut.FindAll("button").First(b => b.TextContent.Contains("Hromadné generování")).Click();

        Assert.That(cut.Markup, Does.Contain("Jan Stornovaný"), "a cancelled invoice must not block re-issuing");
        Assert.That(cut.Markup, Does.Not.Contain("Petra Fakturovaná"));
    }

    [Test]
    public void BulkGenerateModal_ShowsEmptyMessageWhenNoParticipants()
    {
        _apiClient.ParticipantsResult = new PaginatedResponseOfParticipantListItemResponse
        {
            Items = new List<ParticipantListItemResponse>(),
            TotalCount = 0, Page = 1, PageSize = 1000
        };

        var cut = Render();
        cut.FindAll("button").First(b => b.TextContent.Contains("Hromadné generování")).Click();

        Assert.That(cut.Markup, Does.Contain("Žádní účastníci bez faktury"));
    }

    // B-130: the usual intent is "everyone without an invoice": the dialog opens with all of them selected, and the
    // select-all box clears and selects again.
    [Test]
    public void BulkGenerateModal_OpensWithEveryoneSelected_SelectAllClearsAndSelects()
    {
        var appId1 = Guid.NewGuid();
        var appId2 = Guid.NewGuid();
        _apiClient.ParticipantsResult = new PaginatedResponseOfParticipantListItemResponse
        {
            Items = new List<ParticipantListItemResponse>
            {
                new() { ApplicationId = appId1, ChildFirstName = "Jan", ChildLastName = "Novák", Status = ApplicationStatus.Approved },
                new() { ApplicationId = appId2, ChildFirstName = "Petra", ChildLastName = "Svobodová", Status = ApplicationStatus.Approved }
            },
            TotalCount = 2, Page = 1, PageSize = 1000
        };

        var cut = Render();
        cut.FindAll("button").First(b => b.TextContent.Contains("Hromadné generování")).Click();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-bulk-generate-select-all]").HasAttribute("checked"), Is.True);
            Assert.That(cut.FindAll("[data-bulk-generate-list] input[type='checkbox']").All(c => c.HasAttribute("checked")), Is.True);
            Assert.That(cut.Find("[data-bulk-generate-submit]").TextContent, Does.Contain("Vygenerovat (2)"));
        });

        cut.Find("[data-bulk-generate-select-all]").Change(false);
        Assert.That(cut.Find("[data-bulk-generate-submit]").TextContent, Does.Contain("Vygenerovat (0)"));
        Assert.That(cut.Find("[data-bulk-generate-submit]").HasAttribute("disabled"), Is.True);

        cut.Find("[data-bulk-generate-select-all]").Change(true);
        Assert.That(cut.Find("[data-bulk-generate-submit]").TextContent, Does.Contain("Vygenerovat (2)"));
    }

    // B-130: one participant unticked is left out of the batch.
    [Test]
    public void BulkGenerateModal_UntickedParticipant_IsLeftOut()
    {
        var appId1 = Guid.NewGuid();
        var appId2 = Guid.NewGuid();
        _apiClient.ParticipantsResult = new PaginatedResponseOfParticipantListItemResponse
        {
            Items = new List<ParticipantListItemResponse>
            {
                new() { ApplicationId = appId1, ChildFirstName = "Jan", ChildLastName = "Novák", Status = ApplicationStatus.Approved },
                new() { ApplicationId = appId2, ChildFirstName = "Petra", ChildLastName = "Svobodová", Status = ApplicationStatus.Approved }
            },
            TotalCount = 2, Page = 1, PageSize = 1000
        };
        var cut = Render();
        cut.FindAll("button").First(b => b.TextContent.Contains("Hromadné generování")).Click();

        cut.FindAll("[data-bulk-generate-list] label").Single(l => l.TextContent.Contains("Svobodová")).QuerySelector("input")!.Change(false);
        Assert.That(cut.Find("[data-bulk-generate-select-all]").HasAttribute("checked"), Is.False);
        cut.Find("[data-bulk-generate-submit]").Click();

        Assert.That(_apiClient.LastBulkGenerateRequest!.ApplicationIds, Is.EqualTo(new[] { appId1 }));
    }

    [Test]
    public void BulkGenerateModal_SubmitCallsBulkEndpoint()
    {
        var appId1 = Guid.NewGuid();
        _apiClient.ParticipantsResult = new PaginatedResponseOfParticipantListItemResponse
        {
            Items = new List<ParticipantListItemResponse>
            {
                new() { ApplicationId = appId1, ChildFirstName = "Jan", ChildLastName = "Novák", Status = ApplicationStatus.Approved }
            },
            TotalCount = 1, Page = 1, PageSize = 1000
        };

        var cut = Render();
        cut.FindAll("button").First(b => b.TextContent.Contains("Hromadné generování")).Click();

        // Select participant
        cut.Find("[data-bulk-generate-select-all]").Change(true);

        // Submit
        cut.Find("[data-bulk-generate-submit]").Click();

        Assert.That(_apiClient.LastBulkGenerateCampId, Is.EqualTo(TestCampId));
        Assert.That(_apiClient.LastBulkGenerateRequest, Is.Not.Null);
        Assert.That(_apiClient.LastBulkGenerateRequest!.ApplicationIds, Does.Contain(appId1));
    }

    [Test]
    public void BulkGenerateModal_SuccessShowsToast()
    {
        var appId1 = Guid.NewGuid();
        _apiClient.ParticipantsResult = new PaginatedResponseOfParticipantListItemResponse
        {
            Items = new List<ParticipantListItemResponse>
            {
                new() { ApplicationId = appId1, ChildFirstName = "Jan", ChildLastName = "Novák", Status = ApplicationStatus.Approved }
            },
            TotalCount = 1, Page = 1, PageSize = 1000
        };

        var cut = Render();
        cut.FindAll("button").First(b => b.TextContent.Contains("Hromadné generování")).Click();
        cut.Find("[data-bulk-generate-select-all]").Change(true);
        cut.Find("[data-bulk-generate-submit]").Click();

        Assert.That(_notificationService.LastSuccessMessage, Is.EqualTo("Úspěšně vystavena 1 faktura."));
        Assert.That(_apiClient.InvoicesCallCount, Is.EqualTo(2), "the list is reloaded after generating");
    }

    [Test]
    public void BulkGenerateModal_PartialFailureShowsWarning()
    {
        var appId1 = Guid.NewGuid();
        var appId2 = Guid.NewGuid();
        _apiClient.ParticipantsResult = new PaginatedResponseOfParticipantListItemResponse
        {
            Items = new List<ParticipantListItemResponse>
            {
                new() { ApplicationId = appId1, ChildFirstName = "Jan", ChildLastName = "Novák", Status = ApplicationStatus.Approved },
                new() { ApplicationId = appId2, ChildFirstName = "Petra", ChildLastName = "Svobodová", Status = ApplicationStatus.Approved }
            },
            TotalCount = 2, Page = 1, PageSize = 1000
        };
        _apiClient.BulkGenerateInvoiceResult = new BulkGenerateInvoiceResponse
        {
            TotalRequested = 2, SuccessCount = 1, FailureCount = 1,
            Results = new List<BulkGenerateInvoiceItemResult>
            {
                new() { ApplicationId = appId1, Success = true, InvoiceId = Guid.NewGuid(), InvoiceNumber = "FA-001" },
                new() { ApplicationId = appId2, Success = false, Error = "Missing billing" }
            }
        };

        var cut = Render();
        cut.FindAll("button").First(b => b.TextContent.Contains("Hromadné generování")).Click();
        cut.Find("[data-bulk-generate-select-all]").Change(true);
        cut.Find("[data-bulk-generate-submit]").Click();

        Assert.That(_notificationService.LastWarningMessage, Is.EqualTo("Vystavena 1 faktura, 1 selhala."));
    }

    [Test]
    public void BulkGenerateModal_CancelClosesModal()
    {
        _apiClient.ParticipantsResult = new PaginatedResponseOfParticipantListItemResponse
        {
            Items = new List<ParticipantListItemResponse>
            {
                new() { ApplicationId = Guid.NewGuid(), ChildFirstName = "Jan", ChildLastName = "Novák", Status = ApplicationStatus.Approved }
            },
            TotalCount = 1, Page = 1, PageSize = 1000
        };

        var cut = Render();
        cut.FindAll("button").First(b => b.TextContent.Contains("Hromadné generování")).Click();
        Assert.That(cut.Markup, Does.Contain("data-bulk-generate-modal"));

        cut.Find("[data-bulk-generate-cancel]").Click();
        Assert.That(cut.Markup, Does.Not.Contain("data-bulk-generate-modal"));
    }

    [Test]
    public void BulkGenerateModal_CloseButtonClosesModal()
    {
        _apiClient.ParticipantsResult = new PaginatedResponseOfParticipantListItemResponse
        {
            Items = new List<ParticipantListItemResponse>
            {
                new() { ApplicationId = Guid.NewGuid(), ChildFirstName = "Jan", ChildLastName = "Novák", Status = ApplicationStatus.Approved }
            },
            TotalCount = 1, Page = 1, PageSize = 1000
        };

        var cut = Render();
        cut.FindAll("button").First(b => b.TextContent.Contains("Hromadné generování")).Click();
        Assert.That(cut.Markup, Does.Contain("data-bulk-generate-modal"));

        cut.Find("[data-bulk-generate-close]").Click();
        Assert.That(cut.Markup, Does.Not.Contain("data-bulk-generate-modal"));
    }

    // D-054, B-134: no prefix to type; the dialog says from which number the invoices are numbered.
    [Test]
    public void BulkGenerateModal_ShowsDatesAndTheFirstNumber()
    {
        _apiClient.ParticipantsResult = new PaginatedResponseOfParticipantListItemResponse
        {
            Items = new List<ParticipantListItemResponse>
            {
                new() { ApplicationId = Guid.NewGuid(), ChildFirstName = "Jan", ChildLastName = "Novák", Status = ApplicationStatus.Approved }
            },
            TotalCount = 1, Page = 1, PageSize = 1000
        };

        var cut = Render();
        cut.Find("[data-bulk-generate-open]").Click();

        var modal = cut.Find("[data-bulk-generate-modal]");
        Assert.That(modal.TextContent, Does.Contain("Účastníci bez faktury"));
        Assert.That(modal.TextContent, Does.Contain("Rodičům je pošlete až v seznamu faktur"));
        var labels = modal.QuerySelectorAll("label").Select(l => l.TextContent.Trim()).ToList();
        Assert.That(labels, Is.SupersetOf(new[] { "Datum vystavení", "Datum splatnosti" }));
        Assert.That(cut.Find("[data-bulk-generate-issue-date]").GetAttribute("value"), Is.EqualTo("2026-07-15"));
        Assert.That(cut.Find("[data-bulk-generate-due-date]").GetAttribute("value"), Is.EqualTo("2026-07-29"));
        Assert.That(cut.FindAll("[data-bulk-generate-prefix]"), Is.Empty);
        cut.WaitForAssertion(() => Assert.That(modal.QuerySelector("[data-next-invoice-number]")?.TextContent.Trim(),
            Is.EqualTo("Faktury dostanou čísla od 20260005 (v pořadí vystavení).")));
    }

    // ============================================================
    // BULK SEND TESTS
    // ============================================================

    [Test]
    public void RendersBulkSendButton()
    {
        var cut = Render();
        var btn = cut.Find("[data-bulk-send-open]");
        Assert.That(btn.TextContent.Trim(), Does.Contain("Hromadné odeslání"));
    }

    [Test]
    public async Task BulkSendButton_OpensModal_WithSendableInvoices()
    {
        _apiClient.InvoicesResult = new PaginatedResponseOfCampInvoiceListItemResponse
        {
            Items = new List<CampInvoiceListItemResponse>
            {
                new() { Id = Guid.NewGuid(), InvoiceNumber = "INV-001", Status = InvoiceStatus.Issued, Amount = 1000, Currency = "CZK", DueDate = TestClock.TodayMidnight.AddDays(14) },
                new() { Id = Guid.NewGuid(), InvoiceNumber = "INV-002", Status = InvoiceStatus.Sent, Amount = 2000, Currency = "CZK", DueDate = TestClock.TodayMidnight.AddDays(14) },
                new() { Id = Guid.NewGuid(), InvoiceNumber = "INV-003", Status = InvoiceStatus.Paid, Amount = 3000, Currency = "CZK", DueDate = TestClock.TodayMidnight.AddDays(14) },
            },
            TotalCount = 3, Page = 1, PageSize = 1000
        };

        var cut = Render();
        await cut.Find("[data-bulk-send-open]").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());

        var modal = cut.Find("[data-bulk-send-modal]");
        Assert.That(modal, Is.Not.Null);

        // Should only show Issued and Sent invoices (not Paid)
        var list = cut.Find("[data-bulk-send-list]");
        Assert.That(list.TextContent, Does.Contain("INV-001"));
        Assert.That(list.TextContent, Does.Contain("INV-002"));
        Assert.That(list.TextContent, Does.Not.Contain("INV-003"));
    }

    // B-130: the dialog opened with nothing selected and "Odeslat (0)"; the invoices not sent yet are selected now.
    [Test]
    public async Task BulkSendModal_OpensWithTheInvoicesNotSentYetSelected_ResendOnlyWhenTicked()
    {
        var issued = Guid.NewGuid();
        var draft = Guid.NewGuid();
        var sent = Guid.NewGuid();
        _apiClient.InvoicesResult = new PaginatedResponseOfCampInvoiceListItemResponse
        {
            Items = new List<CampInvoiceListItemResponse>
            {
                new() { Id = sent, InvoiceNumber = "INV-001", Status = InvoiceStatus.Sent, Amount = 1000, Currency = "CZK", DueDate = TestClock.TodayMidnight.AddDays(14) },
                new() { Id = issued, InvoiceNumber = "INV-002", Status = InvoiceStatus.Issued, Amount = 2000, Currency = "CZK", DueDate = TestClock.TodayMidnight.AddDays(14) },
                new() { Id = draft, InvoiceNumber = "INV-003", Status = InvoiceStatus.Draft, Amount = 3000, Currency = "CZK", DueDate = TestClock.TodayMidnight.AddDays(14) },
            },
            TotalCount = 3, Page = 1, PageSize = 1000
        };
        var cut = Render();

        await cut.Find("[data-bulk-send-open]").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());

        var rows = cut.FindAll("[data-bulk-send-list] label");
        Assert.Multiple(() =>
        {
            // Not sent yet first and selected; the one sent before last and not selected.
            Assert.That(rows.Select(r => r.TextContent.Contains("INV-001")), Is.EqualTo(new[] { false, false, true }));
            Assert.That(rows.Select(r => r.QuerySelector("input")!.HasAttribute("checked")), Is.EqualTo(new[] { true, true, false }));
            Assert.That(cut.Find("[data-bulk-send-select-all]").HasAttribute("checked"), Is.False);
            Assert.That(cut.Find("[data-bulk-send-submit]").TextContent, Does.Contain("Odeslat (2)"));
            Assert.That(cut.Find("[data-bulk-send-hint]").TextContent, Does.Contain("pošlete znovu, jen když ji zaškrtnete"));
        });

        await cut.Find("[data-bulk-send-submit]").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());
        Assert.Multiple(() =>
        {
            Assert.That(_apiClient.LastBulkSendRequest!.InvoiceIds, Is.EquivalentTo(new[] { issued, draft }));
            Assert.That(_apiClient.LastBulkSendRequest.InvoiceIds, Does.Not.Contain(sent));
        });
    }

    [Test]
    public async Task BulkSendModal_SelectAll_SelectsAllInvoices()
    {
        _apiClient.InvoicesResult = new PaginatedResponseOfCampInvoiceListItemResponse
        {
            Items = new List<CampInvoiceListItemResponse>
            {
                new() { Id = Guid.NewGuid(), InvoiceNumber = "INV-001", Status = InvoiceStatus.Issued, Amount = 1000, Currency = "CZK", DueDate = TestClock.TodayMidnight.AddDays(14) },
                new() { Id = Guid.NewGuid(), InvoiceNumber = "INV-002", Status = InvoiceStatus.Issued, Amount = 2000, Currency = "CZK", DueDate = TestClock.TodayMidnight.AddDays(14) },
            },
            TotalCount = 2, Page = 1, PageSize = 1000
        };

        var cut = Render();
        await cut.Find("[data-bulk-send-open]").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());
        await cut.Find("[data-bulk-send-select-all]").ChangeAsync(new Microsoft.AspNetCore.Components.ChangeEventArgs { Value = false });
        Assert.That(cut.Find("[data-bulk-send-submit]").TextContent, Does.Contain("Odeslat (0)"));

        var selectAll = cut.Find("[data-bulk-send-select-all]");
        await selectAll.ChangeAsync(new Microsoft.AspNetCore.Components.ChangeEventArgs { Value = true });

        // Submit button should show count
        var submitBtn = cut.Find("[data-bulk-send-submit]");
        Assert.That(submitBtn.TextContent, Does.Contain("Odeslat (2)"));
    }

    [Test]
    public async Task BulkSendModal_SubmitDisabled_WhenNoneSelected()
    {
        _apiClient.InvoicesResult = new PaginatedResponseOfCampInvoiceListItemResponse
        {
            Items = new List<CampInvoiceListItemResponse>
            {
                new() { Id = Guid.NewGuid(), InvoiceNumber = "INV-001", Status = InvoiceStatus.Issued, Amount = 1000, Currency = "CZK", DueDate = TestClock.TodayMidnight.AddDays(14) },
            },
            TotalCount = 1, Page = 1, PageSize = 1000
        };

        var cut = Render();
        await cut.Find("[data-bulk-send-open]").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());
        Assert.That(cut.Find("[data-bulk-send-submit]").HasAttribute("disabled"), Is.False, "the invoice not sent yet is selected (B-130)");

        await cut.Find("[data-bulk-send-select-all]").ChangeAsync(new Microsoft.AspNetCore.Components.ChangeEventArgs { Value = false });

        var submitBtn = cut.Find("[data-bulk-send-submit]");
        Assert.That(submitBtn.HasAttribute("disabled"), Is.True);
    }

    [Test]
    public async Task BulkSendModal_EmptyState_WhenNoSendableInvoices()
    {
        _apiClient.InvoicesResult = new PaginatedResponseOfCampInvoiceListItemResponse
        {
            Items = new List<CampInvoiceListItemResponse>
            {
                new() { Id = Guid.NewGuid(), InvoiceNumber = "INV-001", Status = InvoiceStatus.Paid, Amount = 1000, Currency = "CZK", DueDate = TestClock.TodayMidnight.AddDays(14) },
            },
            TotalCount = 1, Page = 1, PageSize = 1000
        };

        var cut = Render();
        await cut.Find("[data-bulk-send-open]").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());

        var empty = cut.Find("[data-bulk-send-empty]");
        Assert.That(empty.TextContent, Does.Contain("Žádné faktury k odeslání"));
    }

    [Test]
    public async Task BulkSendModal_SuccessSend_ShowsNotificationAndReloads()
    {
        var invId = Guid.NewGuid();
        _apiClient.InvoicesResult = new PaginatedResponseOfCampInvoiceListItemResponse
        {
            Items = new List<CampInvoiceListItemResponse>
            {
                new() { Id = invId, InvoiceNumber = "INV-001", Status = InvoiceStatus.Issued, Amount = 1000, Currency = "CZK", DueDate = TestClock.TodayMidnight.AddDays(14) },
            },
            TotalCount = 1, Page = 1, PageSize = 1000
        };
        _apiClient.BulkSendResult = new BulkSendInvoiceResponse
        {
            TotalRequested = 1, SuccessCount = 1, FailureCount = 0,
            Results = new List<BulkSendInvoiceItemResult> { new() { InvoiceId = invId, Success = true, InvoiceNumber = "INV-001" } }
        };

        var cut = Render();
        await cut.Find("[data-bulk-send-open]").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());

        // Select all
        var selectAll = cut.Find("[data-bulk-send-select-all]");
        await selectAll.ChangeAsync(new Microsoft.AspNetCore.Components.ChangeEventArgs { Value = true });

        // Submit
        await cut.Find("[data-bulk-send-submit]").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());

        cut.WaitForAssertion(() =>
        {
            Assert.That(_notificationService.LastSuccessMessage, Is.EqualTo("Úspěšně odeslána 1 faktura."));
            Assert.That(_apiClient.InvoicesCallCount, Is.EqualTo(2), "the list is reloaded after sending");
        });
    }

    [Test]
    public async Task BulkSendModal_PartialSuccess_ShowsWarning()
    {
        var invId1 = Guid.NewGuid();
        var invId2 = Guid.NewGuid();
        _apiClient.InvoicesResult = new PaginatedResponseOfCampInvoiceListItemResponse
        {
            Items = new List<CampInvoiceListItemResponse>
            {
                new() { Id = invId1, InvoiceNumber = "INV-001", Status = InvoiceStatus.Issued, Amount = 1000, Currency = "CZK", DueDate = TestClock.TodayMidnight.AddDays(14) },
                new() { Id = invId2, InvoiceNumber = "INV-002", Status = InvoiceStatus.Issued, Amount = 2000, Currency = "CZK", DueDate = TestClock.TodayMidnight.AddDays(14) },
            },
            TotalCount = 2, Page = 1, PageSize = 1000
        };
        _apiClient.BulkSendResult = new BulkSendInvoiceResponse
        {
            TotalRequested = 2, SuccessCount = 1, FailureCount = 1,
            Results = new List<BulkSendInvoiceItemResult>
            {
                new() { InvoiceId = invId1, Success = true, InvoiceNumber = "INV-001" },
                new() { InvoiceId = invId2, Success = false, Error = "Failed" }
            }
        };

        var cut = Render();
        await cut.Find("[data-bulk-send-open]").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());

        var selectAll = cut.Find("[data-bulk-send-select-all]");
        await selectAll.ChangeAsync(new Microsoft.AspNetCore.Components.ChangeEventArgs { Value = true });

        await cut.Find("[data-bulk-send-submit]").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());

        cut.WaitForAssertion(() =>
        {
            Assert.That(_notificationService.LastWarningMessage, Is.EqualTo("Odeslána 1 faktura, 1 selhala."));
        });
    }

    [Test]
    public async Task BulkSendModal_NetworkError_ShowsError()
    {
        _apiClient.InvoicesResult = new PaginatedResponseOfCampInvoiceListItemResponse
        {
            Items = new List<CampInvoiceListItemResponse>
            {
                new() { Id = Guid.NewGuid(), InvoiceNumber = "INV-001", Status = InvoiceStatus.Issued, Amount = 1000, Currency = "CZK", DueDate = TestClock.TodayMidnight.AddDays(14) },
            },
            TotalCount = 1, Page = 1, PageSize = 1000
        };
        _apiClient.BulkSendFailure = new HttpRequestException("Connection failed");

        var cut = Render();
        await cut.Find("[data-bulk-send-open]").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());

        var selectAll = cut.Find("[data-bulk-send-select-all]");
        await selectAll.ChangeAsync(new Microsoft.AspNetCore.Components.ChangeEventArgs { Value = true });

        await cut.Find("[data-bulk-send-submit]").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());

        cut.WaitForAssertion(() =>
        {
            var error = cut.Find("[data-bulk-send-error]");
            Assert.That(error.TextContent, Does.Contain("server"));
        });
    }

    // A refusal of the server (e.g. an invoice of a free event, D-068) is its reason, not "cannot connect to the server".
    [Test]
    public async Task BulkSendModal_ServerRefusal_ShowsTheServerReason()
    {
        _apiClient.InvoicesResult = new PaginatedResponseOfCampInvoiceListItemResponse
        {
            Items = new List<CampInvoiceListItemResponse>
            {
                new() { Id = Guid.NewGuid(), InvoiceNumber = "INV-001", Status = InvoiceStatus.Issued, Amount = 1000, Currency = "CZK", DueDate = TestClock.TodayMidnight.AddDays(14) },
            },
            TotalCount = 1, Page = 1, PageSize = 1000
        };
        _apiClient.BulkSendFailure = ApiErrorResponses.ServiceError(400, "U akce zdarma se faktury neposílají.");

        var cut = Render();
        await cut.Find("[data-bulk-send-open]").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());
        await cut.Find("[data-bulk-send-select-all]").ChangeAsync(new Microsoft.AspNetCore.Components.ChangeEventArgs { Value = true });
        await cut.Find("[data-bulk-send-submit]").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());

        cut.WaitForAssertion(() =>
        {
            var error = cut.Find("[data-bulk-send-error]");
            Assert.That(error.TextContent, Does.Contain("U akce zdarma se faktury neposílají."));
            Assert.That(error.TextContent, Does.Not.Contain("připojit"));
            Assert.That(cut.FindAll("[data-bulk-send-modal]"), Has.Count.EqualTo(1), "the dialog stays open with the reason");
        });
    }

    [Test]
    public async Task BulkSendModal_CloseButton_ClosesModal()
    {
        _apiClient.InvoicesResult = new PaginatedResponseOfCampInvoiceListItemResponse
        {
            Items = new List<CampInvoiceListItemResponse>
            {
                new() { Id = Guid.NewGuid(), InvoiceNumber = "INV-001", Status = InvoiceStatus.Issued, Amount = 1000, Currency = "CZK", DueDate = TestClock.TodayMidnight.AddDays(14) },
            },
            TotalCount = 1, Page = 1, PageSize = 1000
        };

        var cut = Render();
        await cut.Find("[data-bulk-send-open]").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());

        // Modal should be open
        Assert.That(() => cut.Find("[data-bulk-send-modal]"), Throws.Nothing);

        // Close it
        await cut.Find("[data-bulk-send-close]").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());

        // Modal should be closed
        Assert.Throws<Bunit.ElementNotFoundException>(() => cut.Find("[data-bulk-send-modal]"));
    }

    [Test]
    public async Task BulkSendModal_CancelButton_ClosesModal()
    {
        _apiClient.InvoicesResult = new PaginatedResponseOfCampInvoiceListItemResponse
        {
            Items = new List<CampInvoiceListItemResponse>
            {
                new() { Id = Guid.NewGuid(), InvoiceNumber = "INV-001", Status = InvoiceStatus.Issued, Amount = 1000, Currency = "CZK", DueDate = TestClock.TodayMidnight.AddDays(14) },
            },
            TotalCount = 1, Page = 1, PageSize = 1000
        };

        var cut = Render();
        await cut.Find("[data-bulk-send-open]").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());

        await cut.Find("[data-bulk-send-cancel]").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());

        Assert.Throws<Bunit.ElementNotFoundException>(() => cut.Find("[data-bulk-send-modal]"));
    }

    [Test]
    public async Task BulkSendModal_ShowsDraftInvoices()
    {
        _apiClient.InvoicesResult = new PaginatedResponseOfCampInvoiceListItemResponse
        {
            Items = new List<CampInvoiceListItemResponse>
            {
                new() { Id = Guid.NewGuid(), InvoiceNumber = "INV-DRAFT", Status = InvoiceStatus.Draft, Amount = 1000, Currency = "CZK", DueDate = TestClock.TodayMidnight.AddDays(14) },
            },
            TotalCount = 1, Page = 1, PageSize = 1000
        };

        var cut = Render();
        await cut.Find("[data-bulk-send-open]").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());

        var list = cut.Find("[data-bulk-send-list]");
        Assert.That(list.TextContent, Does.Contain("INV-DRAFT"));
    }

    [Test]
    public async Task BulkSendModal_ExcludesOverdueInvoices()
    {
        _apiClient.InvoicesResult = new PaginatedResponseOfCampInvoiceListItemResponse
        {
            Items = new List<CampInvoiceListItemResponse>
            {
                new() { Id = Guid.NewGuid(), InvoiceNumber = "INV-OVERDUE", Status = InvoiceStatus.Overdue, Amount = 1000, Currency = "CZK", DueDate = TestClock.TodayMidnight.AddDays(-1) },
                new() { Id = Guid.NewGuid(), InvoiceNumber = "INV-OK", Status = InvoiceStatus.Issued, Amount = 2000, Currency = "CZK", DueDate = TestClock.TodayMidnight.AddDays(14) },
            },
            TotalCount = 2, Page = 1, PageSize = 1000
        };

        var cut = Render();
        await cut.Find("[data-bulk-send-open]").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());

        var list = cut.Find("[data-bulk-send-list]");
        Assert.That(list.TextContent, Does.Contain("INV-OK"));
        Assert.That(list.TextContent, Does.Not.Contain("INV-OVERDUE"));
    }

    [Test]
    public async Task BulkSendModal_ApiCallContainsSelectedInvoiceIds()
    {
        var invId = Guid.NewGuid();
        _apiClient.InvoicesResult = new PaginatedResponseOfCampInvoiceListItemResponse
        {
            Items = new List<CampInvoiceListItemResponse>
            {
                new() { Id = invId, InvoiceNumber = "INV-001", Status = InvoiceStatus.Issued, Amount = 1000, Currency = "CZK", DueDate = TestClock.TodayMidnight.AddDays(14) },
            },
            TotalCount = 1, Page = 1, PageSize = 1000
        };
        _apiClient.BulkSendResult = new BulkSendInvoiceResponse
        {
            TotalRequested = 1, SuccessCount = 1, FailureCount = 0,
            Results = new List<BulkSendInvoiceItemResult> { new() { InvoiceId = invId, Success = true } }
        };

        var cut = Render();
        await cut.Find("[data-bulk-send-open]").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());

        var selectAll = cut.Find("[data-bulk-send-select-all]");
        await selectAll.ChangeAsync(new Microsoft.AspNetCore.Components.ChangeEventArgs { Value = true });

        await cut.Find("[data-bulk-send-submit]").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());

        cut.WaitForAssertion(() =>
        {
            Assert.That(_apiClient.LastBulkSendRequest!.InvoiceIds, Is.EqualTo(new[] { invId }));
        });
    }

    // ============================================================
    // WHO THE GENERATE DIALOG OFFERS (B-029) / REPLACE BY UPLOAD
    // ============================================================

    // B-029: the single generation offers only who can get an invoice, the rule of the bulk generation. A participant
    // whose invoice is valid is not offered (it used to be offered with a "replace" confirmation); replacing is a
    // cancellation (storno) and a new invoice, or an upload.
    [Test]
    public void GenerateModal_ParticipantWithAValidInvoice_IsNotOffered()
    {
        var invoiced = Guid.NewGuid();
        var waiting = Guid.NewGuid();
        _apiClient.InvoicesResult.Items = new List<CampInvoiceListItemResponse>
        {
            new() { Id = Guid.NewGuid(), ApplicationId = invoiced, InvoiceNumber = "INV-001", Amount = 1500, Currency = "CZK", Status = InvoiceStatus.Issued, DueDate = TestClock.TodayMidnight.AddDays(14) }
        };
        _apiClient.ParticipantsResult.Items = new List<ParticipantListItemResponse>
        {
            new() { ApplicationId = invoiced, ChildFirstName = "Jan", ChildLastName = "Novák", Status = ApplicationStatus.Approved },
            new() { ApplicationId = waiting, ChildFirstName = "Eva", ChildLastName = "Malá", Status = ApplicationStatus.Approved }
        };
        var cut = Render();

        cut.Find("button[title='Vygenerovat fakturu']").Click();

        cut.WaitForAssertion(() =>
        {
            Assert.That(cut.FindAll($"[data-inv-generate-modal] option[value='{invoiced}']"), Is.Empty);
            Assert.That(cut.FindAll($"[data-inv-generate-modal] option[value='{waiting}']"), Has.Count.EqualTo(1));
            Assert.That(cut.Find("[data-inv-generate-modal]").TextContent, Does.Not.Contain("Pro tohoto účastníka již faktura existuje"));
        });
    }

    [Test]
    public void GenerateModal_ParticipantWithoutAnInvoice_IsOfferedWithoutAReplaceWarning()
    {
        var appId = Guid.NewGuid();
        _apiClient.ParticipantsResult.Items = new List<ParticipantListItemResponse>
        {
            new() { ApplicationId = appId, ChildFirstName = "Jan", ChildLastName = "Novák", Status = ApplicationStatus.Approved }
        };
        var cut = Render();

        cut.Find("button[title='Vygenerovat fakturu']").Click();
        cut.FindAll("[role='dialog'] select").First().Change(appId.ToString());

        Assert.That(cut.Markup, Does.Not.Contain("data-generate-replace-warning"));
        Assert.That(cut.FindAll("[data-generate-replace-confirm]"), Is.Empty);
    }

    // Nobody left to invoice: the dialog says so and why (not an empty select) and offers no form to fill in and no
    // submit (it used to show the dates, the prefix and a disabled "Vygenerovat"); "Zrušit" closes it.
    [Test]
    public void GenerateModal_EveryApprovedParticipantHasAValidInvoice_SaysNobodyWaitsForAnInvoice()
    {
        var appId = Guid.NewGuid();
        _apiClient.InvoicesResult.Items = new List<CampInvoiceListItemResponse>
        {
            new() { Id = Guid.NewGuid(), ApplicationId = appId, InvoiceNumber = "INV-001", Amount = 1500, Currency = "CZK", Status = InvoiceStatus.Issued, DueDate = TestClock.TodayMidnight.AddDays(14) }
        };
        _apiClient.ParticipantsResult.Items = new List<ParticipantListItemResponse>
        {
            new() { ApplicationId = appId, ChildFirstName = "Jan", ChildLastName = "Novák", Status = ApplicationStatus.Approved },
            new() { ApplicationId = Guid.NewGuid(), ChildFirstName = "Petr", ChildLastName = "Dvořák", Status = ApplicationStatus.New }
        };
        var cut = Render();

        cut.Find("button[title='Vygenerovat fakturu']").Click();

        cut.WaitForAssertion(() =>
        {
            Assert.That(cut.Find("[data-generate-none]").TextContent.Trim(),
                Is.EqualTo("Žádná schválená přihláška nečeká na fakturu. Fakturu lze vystavit jen schválené přihlášce, která ještě nemá platnou fakturu."));
            Assert.That(cut.FindAll("[data-inv-generate-modal] select"), Is.Empty);
            Assert.That(cut.FindAll("[data-inv-generate-modal] button").Where(b => b.TextContent.Trim() == "Vygenerovat"), Is.Empty);
            Assert.That(cut.FindAll("[data-inv-generate-modal] [data-generate-issue-date]"), Is.Empty);
            Assert.That(cut.FindAll("[data-inv-generate-modal] [data-generate-invoice-prefix]"), Is.Empty);
            Assert.That(cut.Find("[data-inv-generate-modal]").TextContent, Does.Not.Contain("Vyberte účastníka"));
            Assert.That(cut.FindAll("[data-inv-generate-modal] button").Any(b => b.TextContent.Trim() == "Zrušit"), Is.True);
        });
    }

    // The dialog never asks the server to replace an invoice: Replace stays false (it used to be sent after the "replace"
    // confirmation).
    [Test]
    public void GenerateModal_NeverAsksTheServerToReplace()
    {
        var appId = Guid.NewGuid();
        _apiClient.InvoicesResult.Items = new List<CampInvoiceListItemResponse>
        {
            new() { Id = Guid.NewGuid(), ApplicationId = Guid.NewGuid(), InvoiceNumber = "INV-001", Amount = 1500, Currency = "CZK", Status = InvoiceStatus.Issued, DueDate = TestClock.TodayMidnight.AddDays(14) }
        };
        _apiClient.ParticipantsResult.Items = new List<ParticipantListItemResponse>
        {
            new() { ApplicationId = appId, ChildFirstName = "Jan", ChildLastName = "Novák", Status = ApplicationStatus.Approved }
        };
        _apiClient.GenerateResult = new GenerateInvoiceResponse
        {
            InvoiceId = Guid.NewGuid(), InvoiceNumber = "INV-002", Amount = 1500, Currency = "CZK", Status = InvoiceStatus.Issued
        };
        var cut = Render();

        cut.Find("button[title='Vygenerovat fakturu']").Click();
        cut.FindAll("[role='dialog'] select").First().Change(appId.ToString());
        cut.FindAll("[role='dialog'] button").Last(b => b.TextContent.Trim() == "Vygenerovat").Click();

        cut.WaitForAssertion(() =>
        {
            Assert.That(_apiClient.LastGenerateRequest, Is.Not.Null);
            Assert.That(_apiClient.LastGenerateRequest!.Replace, Is.False);
        });
    }

    [Test]
    public void GenerateModal_PassesReplaceFalse_WhenNoExistingInvoice()
    {
        var appId = Guid.NewGuid();
        _apiClient.ParticipantsResult.Items = new List<ParticipantListItemResponse>
        {
            new() { ApplicationId = appId, ChildFirstName = "Jan", ChildLastName = "Novák", Status = ApplicationStatus.Approved }
        };
        _apiClient.GenerateResult = new GenerateInvoiceResponse
        {
            InvoiceId = Guid.NewGuid(), InvoiceNumber = "INV-001", Amount = 1500, Currency = "CZK", Status = InvoiceStatus.Issued
        };
        var cut = Render();

        cut.Find("button[title='Vygenerovat fakturu']").Click();
        cut.FindAll("[role='dialog'] select").First().Change(appId.ToString());

        var submitBtn = cut.FindAll("[role='dialog'] button").Last(b => b.TextContent.Trim() == "Vygenerovat");
        submitBtn.Click();

        cut.WaitForAssertion(() =>
        {
            Assert.That(_apiClient.LastGenerateRequest, Is.Not.Null);
            Assert.That(_apiClient.LastGenerateRequest!.Replace, Is.False);
        });
    }

    // A cancelled invoice does not block a new one (the server checks only valid invoices): the participant is offered.
    [Test]
    public void GenerateModal_ParticipantWithACancelledInvoice_IsOffered()
    {
        var appId = Guid.NewGuid();
        _apiClient.InvoicesResult.Items = new List<CampInvoiceListItemResponse>
        {
            new() { Id = Guid.NewGuid(), ApplicationId = appId, InvoiceNumber = "INV-001", Amount = 1500, Currency = "CZK", Status = InvoiceStatus.Cancelled, DueDate = TestClock.TodayMidnight.AddDays(14) }
        };
        _apiClient.ParticipantsResult.Items = new List<ParticipantListItemResponse>
        {
            new() { ApplicationId = appId, ChildFirstName = "Jan", ChildLastName = "Novák", Status = ApplicationStatus.Approved }
        };
        var cut = Render();

        cut.Find("button[title='Vygenerovat fakturu']").Click();

        cut.WaitForAssertion(() => Assert.That(cut.FindAll($"[data-inv-generate-modal] option[value='{appId}']"), Has.Count.EqualTo(1)));
        Assert.That(cut.Markup, Does.Not.Contain("data-generate-replace-warning"));
    }

    [Test]
    public void UploadModal_ShowsReplaceWarning_WhenParticipantHasExistingInvoice()
    {
        var appId = Guid.NewGuid();
        _apiClient.InvoicesResult.Items = new List<CampInvoiceListItemResponse>
        {
            new() { Id = Guid.NewGuid(), ApplicationId = appId, InvoiceNumber = "INV-001", Amount = 1500, Currency = "CZK", Status = InvoiceStatus.Sent, DueDate = TestClock.TodayMidnight.AddDays(14) }
        };
        _apiClient.ParticipantsResult.Items = new List<ParticipantListItemResponse>
        {
            new() { ApplicationId = appId, ChildFirstName = "Anna", ChildLastName = "Šťastná", Status = ApplicationStatus.Approved }
        };
        var cut = Render();

        cut.Find("button[title='Nahrát fakturu']").Click();
        cut.FindAll("[role='dialog'] select").First().Change(appId.ToString());

        cut.WaitForAssertion(() =>
        {
            Assert.That(cut.Markup, Does.Contain("data-upload-replace-warning"));
            Assert.That(cut.Markup, Does.Contain("Pro tohoto účastníka již faktura existuje"));
        });
    }

    [Test]
    public void UploadModal_NoReplaceWarning_WhenParticipantHasNoInvoice()
    {
        var appId = Guid.NewGuid();
        _apiClient.ParticipantsResult.Items = new List<ParticipantListItemResponse>
        {
            new() { ApplicationId = appId, ChildFirstName = "Anna", ChildLastName = "Šťastná", Status = ApplicationStatus.Approved }
        };
        var cut = Render();

        cut.Find("button[title='Nahrát fakturu']").Click();
        cut.FindAll("[role='dialog'] select").First().Change(appId.ToString());

        Assert.That(cut.Markup, Does.Not.Contain("data-upload-replace-warning"));
    }

    // ============================================================
    // DIALOG HEIGHT
    // ============================================================

    // Regression: "Nahrát fakturu" with the replace warning is taller than a 1366 × 768 or phone viewport; the centered
    // fixed overlay cut off its title and its "Nahrát" button. The dialog is capped at 90vh and its body scrolls, so the
    // header and the buttons always stay on screen.
    [TestCase("[data-inv-generate-btn]")]
    [TestCase("[data-inv-upload-btn]")]
    [TestCase("[data-inv-bulk-upload-btn]")]
    public void InvoiceDialog_IsCappedToTheViewport_WithAScrollingBody(string openButton)
    {
        var cut = Render();
        cut.WaitForAssertion(() => Assert.That(cut.FindAll(openButton), Has.Count.EqualTo(1)));

        OpenModal(cut, openButton);

        cut.WaitForAssertion(() =>
        {
            var card = cut.Find("[role='dialog']").FirstElementChild!;
            Assert.That(card.ClassList, Does.Contain("max-h-[90vh]").And.Contain("flex-col"));
            Assert.That(card.Children.Count(c => c.ClassList.Contains("overflow-y-auto")), Is.EqualTo(1),
                "the body between the header and the buttons scrolls");
        });
    }

    // ============================================================
    // FAKE IMPLEMENTATIONS
    // ============================================================

    private class FakeApiClient : FakeTabormatApiClientBase
    {
        // Bulk send of invoices
        public BulkSendInvoiceResponse BulkSendResult { get; set; } = new()
        {
            TotalRequested = 0, SuccessCount = 0, FailureCount = 0, Results = new()
        };
        public Exception? BulkSendFailure { get; set; }
        public BulkSendInvoiceRequest? LastBulkSendRequest { get; private set; }

        public override Task<BulkSendInvoiceResponse> BulkSendInvoicesAsync(BulkSendInvoiceRequest body, CancellationToken cancellationToken = default)
        {
            LastBulkSendRequest = body;
            return BulkSendFailure is null ? Task.FromResult(BulkSendResult) : Task.FromException<BulkSendInvoiceResponse>(BulkSendFailure);
        }

        // Numbering of the camp (D-054)
        public CampInvoiceNumberingResponse NumberingResult { get; set; } = new() { Year = 2026, OrganizerTemplate = "{RRRR}{NNNN}", NextInvoiceNumber = "20260005" };
        public Dictionary<int, CampInvoiceNumberingResponse> NumberingByYear { get; } = new();
        public List<int?> NumberingYears { get; } = new();
        public Exception? NumberingException { get; set; }
        public UpdateCampInvoiceNumberingRequest? LastNumberingUpdate { get; private set; }
        public Exception? NumberingUpdateException { get; set; }

        public override Task<CampInvoiceNumberingResponse> GetCampInvoiceNumberingAsync(Guid campId, int? year = null, CancellationToken cancellationToken = default)
        {
            NumberingYears.Add(year);
            if (NumberingException is not null)
                return Task.FromException<CampInvoiceNumberingResponse>(NumberingException);
            return Task.FromResult(year is { } y && NumberingByYear.TryGetValue(y, out var byYear) ? byYear : NumberingResult);
        }

        public override Task<CampInvoiceNumberingResponse> UpdateCampInvoiceNumberingAsync(Guid campId, UpdateCampInvoiceNumberingRequest body, CancellationToken cancellationToken = default)
        {
            LastNumberingUpdate = body;
            return NumberingUpdateException is not null
                ? Task.FromException<CampInvoiceNumberingResponse>(NumberingUpdateException)
                : Task.FromResult(NumberingResult);
        }

        public PaginatedResponseOfCampInvoiceListItemResponse InvoicesResult { get; set; } = new()
        {
            Items = new List<CampInvoiceListItemResponse>(),
            TotalCount = 0,
            Page = 1,
            PageSize = 1000
        };
        public Exception? InvoicesException { get; set; }

        /// <summary>When set, GetInvoicesAsync completes only together with this task (the page keeps loading).</summary>
        public TaskCompletionSource? InvoicesGate { get; set; }
        public Guid? LastInvoicesCampId { get; private set; }
        public int? LastInvoicesPageSize { get; private set; }
        public int InvoicesCallCount { get; private set; }

        // Refund
        public Guid? LastRefundInvoiceId { get; private set; }
        public RefundPaymentRequest? LastRefundRequest { get; private set; }
        /// <summary>Status the refunded invoice has in the next list load (the API sets it back to Sent).</summary>
        public InvoiceStatus? RefundInvoiceStatusAfter { get; set; }

        // FileGET2 (PDF download)

        // Send
        public Guid? LastSendInvoiceId { get; private set; }
        public SendInvoiceResponse SendResult { get; set; } = new() { Status = InvoiceStatus.Sent };
        public Exception? SendException { get; set; }

        // SendReminder
        public Guid? LastSendReminderInvoiceId { get; private set; }
        public SendInvoiceResponse SendReminderResult { get; set; } = new() { Status = InvoiceStatus.Overdue };
        public Exception? SendReminderException { get; set; }

        // Payments
        public Guid? LastPaymentsInvoiceId { get; private set; }
        public RecordPaymentRequest? LastPaymentsRequest { get; private set; }
        public RecordPaymentResponse PaymentsResult { get; set; } = new() { Status = PaymentStatus.Paid, PaidAt = TestClock.PragueJustAfterMidnight.UtcDateTime, InvoiceStatus = InvoiceStatus.Paid, InvoicePaidAt = TestClock.PragueJustAfterMidnight.UtcDateTime };
        public Exception? PaymentsException { get; set; }

        // Cancel
        public Guid? LastCancel2InvoiceId { get; private set; }
        public CancelInvoiceRequest? LastCancel2Request { get; private set; }
        public CancelInvoiceResponse Cancel2Result { get; set; } = new() { Status = InvoiceStatus.Cancelled };
        public Exception? Cancel2Exception { get; set; }

        // Generate
        public Guid? LastGenerateApplicationId { get; private set; }
        public GenerateInvoiceRequest? LastGenerateRequest { get; private set; }
        public GenerateInvoiceResponse? GenerateResult { get; set; }
        public Exception? GenerateException { get; set; }
        public int GenerateCallCount { get; private set; }

        // Participants
        public PaginatedResponseOfParticipantListItemResponse ParticipantsResult { get; set; } = new()
        {
            Items = new List<ParticipantListItemResponse>(),
            TotalCount = 0,
            Page = 1,
            PageSize = 1000
        };
        public Exception? ParticipantsException { get; set; }
        public Guid? LastParticipantsCampId { get; private set; }

        // Upload invoice
        public Guid? LastUploadApplicationId { get; private set; }
        public string? LastUploadFileName { get; private set; }
        public decimal LastUploadAmount { get; private set; }
        public DateTime LastUploadDueDate { get; private set; }
        public string? LastUploadVariableSymbol { get; private set; }
        public bool LastUploadReplace { get; private set; }
        public UploadExternalInvoiceResponse? UploadInvoiceResult { get; set; }
        public Exception? UploadInvoiceException { get; set; }
        public int UploadInvoiceCallCount { get; private set; }
        public List<Guid> AllUploadApplicationIds { get; } = new();

        public override async Task<PaginatedResponseOfCampInvoiceListItemResponse> GetInvoicesAsync(Guid campId, string? status = null, bool? isPaid = null, bool? overdueOnly = null, int? page = null, int? pageSize = null, string? sortBy = null, CancellationToken ct = default)
        {
            LastInvoicesCampId = campId;
            LastInvoicesPageSize = pageSize;
            InvoicesCallCount++;
            if (InvoicesGate != null)
                await InvoicesGate.Task.WaitAsync(ct);
            if (InvoicesException != null) throw InvoicesException;
            return InvoicesResult;
        }

        public override Task<SendInvoiceResponse> SendInvoiceAsync(Guid invoiceId, CancellationToken ct = default)
        {
            LastSendInvoiceId = invoiceId;
            if (SendException != null) throw SendException;
            return Task.FromResult(SendResult);
        }

        public override Task<RecordPaymentResponse> RecordPaymentAsync(Guid invoiceId, RecordPaymentRequest body, CancellationToken ct = default)
        {
            LastPaymentsInvoiceId = invoiceId;
            LastPaymentsRequest = body;
            if (PaymentsException != null) throw PaymentsException;
            return Task.FromResult(PaymentsResult);
        }

        public override Task<CancelInvoiceResponse> CancelInvoiceAsync(Guid invoiceId, CancelInvoiceRequest body = null!, CancellationToken ct = default)
        {
            LastCancel2InvoiceId = invoiceId;
            LastCancel2Request = body;
            if (Cancel2Exception != null) throw Cancel2Exception;
            return Task.FromResult(Cancel2Result);
        }

        public override Task<PaginatedResponseOfParticipantListItemResponse> GetParticipantsAsync(Guid campId, string? status = null, DateTimeOffset? submittedFrom = null, DateTimeOffset? submittedTo = null, int? minAge = null, int? maxAge = null, bool? isPaid = null, int? page = null, int? pageSize = null, string? sortBy = null, CancellationToken ct = default)
        {
            LastParticipantsCampId = campId;
            if (ParticipantsException != null) throw ParticipantsException;
            return Task.FromResult(ParticipantsResult);
        }
        public override Task<UploadExternalInvoiceResponse> UploadInvoiceWithFileAsync(Guid applicationId, FileParameter file, decimal amount, DateTime dueDate, string? variableSymbol = null, bool replace = false, CancellationToken ct = default)
        {
            LastUploadApplicationId = applicationId;
            LastUploadFileName = file.FileName;
            LastUploadAmount = amount;
            LastUploadDueDate = dueDate;
            LastUploadVariableSymbol = variableSymbol;
            LastUploadReplace = replace;
            UploadInvoiceCallCount++;
            AllUploadApplicationIds.Add(applicationId);
            if (UploadInvoiceException != null) throw UploadInvoiceException;
            return Task.FromResult(UploadInvoiceResult ?? new UploadExternalInvoiceResponse { InvoiceId = Guid.NewGuid(), InvoiceNumber = "FA-EXT-001", Amount = amount, Currency = "CZK", Status = InvoiceStatus.Issued, DueDate = dueDate });
        }
        public override Task<GenerateInvoiceResponse> GenerateInvoiceAsync(Guid applicationId, GenerateInvoiceRequest body = null!, CancellationToken ct = default)
        {
            LastGenerateApplicationId = applicationId;
            LastGenerateRequest = body;
            GenerateCallCount++;
            if (GenerateException != null) throw GenerateException;
            return Task.FromResult(GenerateResult ?? new GenerateInvoiceResponse { InvoiceId = Guid.NewGuid(), InvoiceNumber = "FA-001", Amount = 1500m, Currency = "CZK", Status = InvoiceStatus.Issued });
        }
        public override Task<RefundPaymentResponse> RefundPaymentAsync(Guid invoiceId, RefundPaymentRequest body = null!, CancellationToken ct = default)
        {
            LastRefundInvoiceId = invoiceId;
            LastRefundRequest = body;
            if (RefundInvoiceStatusAfter is { } statusAfter)
            {
                foreach (var invoice in InvoicesResult.Items.Where(i => i.Id == invoiceId))
                    invoice.Status = statusAfter;
            }
            return Task.FromResult(new RefundPaymentResponse { InvoiceId = invoiceId, Status = PaymentStatus.Refunded });
        }

        // BulkGenerateInvoices
        public BulkGenerateInvoiceResponse? BulkGenerateInvoiceResult { get; set; }
        public Exception? BulkGenerateInvoiceException { get; set; }
        public Guid? LastBulkGenerateCampId { get; private set; }
        public BulkGenerateInvoiceRequest? LastBulkGenerateRequest { get; private set; }

        public override Task<BulkGenerateInvoiceResponse> BulkGenerateInvoicesAsync(Guid campId, BulkGenerateInvoiceRequest body, CancellationToken ct = default)
        {
            LastBulkGenerateCampId = campId;
            LastBulkGenerateRequest = body;
            if (BulkGenerateInvoiceException != null) throw BulkGenerateInvoiceException;
            return Task.FromResult(BulkGenerateInvoiceResult ?? new BulkGenerateInvoiceResponse
            {
                TotalRequested = body.ApplicationIds.Count,
                SuccessCount = body.ApplicationIds.Count,
                FailureCount = 0,
                Results = body.ApplicationIds.Select(id => new BulkGenerateInvoiceItemResult
                {
                    ApplicationId = id,
                    Success = true,
                    InvoiceId = Guid.NewGuid(),
                    InvoiceNumber = $"FA-{id.ToString()[..5]}"
                }).ToList()
            });
        }
        public override Task<SendInvoiceResponse> SendReminderAsync(Guid invoiceId, CancellationToken ct = default)
        {
            LastSendReminderInvoiceId = invoiceId;
            if (SendReminderException != null) throw SendReminderException;
            return Task.FromResult(SendReminderResult);
        }
    }
}
