using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Bunit;
using Fluxor;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.Web.Virtualization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Components.Data;
using Tabormat.Frontend.Components.Organizer.CampDetail;
using Tabormat.Frontend.Components.Special;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Store.Auth;
using Tabormat.Frontend.Store.CampDetail;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.Components.Organizer.CampDetail;

/// <summary>The Účastníci tab of the camp detail, rendered on its own: list, payment and invoice, filters, selection, export.</summary>
[TestFixture]
public class CampParticipantsTabTests : CampDetailTestBase
{
    // ============================================================
    // LIST, FILTERS, SELECTION AND EXPORT
    // ============================================================

    // B-032: the detail's Previous / Next follow the participants as the filters show them; the link back opens the tab.
    [Test]
    public void OpeningAParticipant_HandsTheFilteredOrderToTheDetail()
    {
        var jan = CreateParticipant(firstName: "Jan", lastName: "Novák", status: ApplicationStatus.New);
        var eva = CreateParticipant(firstName: "Eva", lastName: "Malá", status: ApplicationStatus.Approved);
        var petr = CreateParticipant(firstName: "Petr", lastName: "Dvořák", status: ApplicationStatus.New);
        var cut = RenderParticipantsTab(CreateParticipantsResponse(jan, eva, petr));
        cut.Find("[data-part-status-filter]").Change("New");

        cut.Find($"tr[data-application-id='{petr.ApplicationId}']").Click();

        var action = _dispatcher.OfType<Tabormat.Frontend.Store.ApplicationNavigation.SetApplicationNavigationAction>().Single();
        Assert.Multiple(() =>
        {
            Assert.That(action.Items.Select(i => i.ApplicationId), Is.EqualTo(new[] { jan.ApplicationId, petr.ApplicationId }));
            Assert.That(action.Items.Select(i => i.CampId), Has.All.EqualTo(TestCampId));
            Assert.That(action.SourceLabel, Is.EqualTo("Účastníci"));
            Assert.That(action.SourceUrl, Is.EqualTo($"/organizer/camps/{TestCampId}?tab=participants"));
        });
    }

    // B-233, D-092: the empty state names the event by its type in the genitive after "do" ("do tohoto tábora").
    [TestCase(EventType.Camp, "do tohoto tábora")]
    [TestCase(EventType.Training, "do tohoto soustředění")]
    [TestCase(EventType.Other, "do této akce")]
    public void EmptyState_NamesTheEventByItsType(EventType eventType, string expectedPhrase)
    {
        var cut = RenderParticipantsTab(CreateParticipantsResponse(), eventType: eventType);

        cut.WaitForAssertion(() =>
            Assert.That(cut.Markup, Does.Contain($"Zatím nejsou žádné přihlášky {expectedPhrase}.")));
    }

    // ============================================================
    // SORTING (B-101)
    // ============================================================

    private NavigationManager Nav => _ctx.Services.GetRequiredService<NavigationManager>();

    private static IEnumerable<string?> Names(IRenderedComponent<CampParticipantsTab> cut) =>
        cut.FindAll("tr[data-application-id] [data-row-link]").Select(a => a.TextContent.Trim());

    // Jméno sorts by surname in Czech order (Č after C, Ch after H), a second click turns round; the order is in the address.
    [Test]
    public void SortByName_CzechOrderBySurname_TogglesAndIsInTheAddress()
    {
        Nav.NavigateTo($"/organizer/camps/{TestCampId}?tab=participants");
        var cut = RenderParticipantsTab(CreateParticipantsResponse(
            CreateParticipant("Eva", "Hrubá"), CreateParticipant("Jan", "Čermák"), CreateParticipant("Ota", "Chalupa"), CreateParticipant("Ivo", "Cibulka")));

        cut.Find("th[data-sort-key='name'] button").Click();

        Assert.Multiple(() =>
        {
            Assert.That(Names(cut), Is.EqualTo(new[] { "Ivo Cibulka", "Jan Čermák", "Eva Hrubá", "Ota Chalupa" }));
            Assert.That(cut.Find("th[data-sort-key='name']").GetAttribute("aria-sort"), Is.EqualTo("ascending"));
            Assert.That(new Uri(Nav.Uri).Query, Is.EqualTo("?tab=participants&sort=name"));
        });

        cut.Find("th[data-sort-key='name'] button").Click();

        Assert.Multiple(() =>
        {
            Assert.That(Names(cut), Is.EqualTo(new[] { "Ota Chalupa", "Eva Hrubá", "Jan Čermák", "Ivo Cibulka" }));
            Assert.That(cut.Find("th[data-sort-key='name']").GetAttribute("aria-sort"), Is.EqualTo("descending"));
            Assert.That(new Uri(Nav.Uri).Query, Is.EqualTo("?tab=participants&sort=-name"));
        });
    }

    // A reload or a shared link keeps the order; an unknown age goes last; the detail's Previous / Next and its link back
    // follow the sorted list.
    [Test]
    public void SortFromTheAddress_IsApplied_AndHandedToTheDetail()
    {
        Nav.NavigateTo($"/organizer/camps/{TestCampId}?tab=participants&sort=-age");
        var young = CreateParticipant("Ema", "Malá", age: 7);
        var unknown = CreateParticipant("Iva", "Bez", age: null);
        var old = CreateParticipant("Petr", "Starý", age: 14);
        var cut = RenderParticipantsTab(CreateParticipantsResponse(young, unknown, old));

        Assert.That(Names(cut), Is.EqualTo(new[] { "Petr Starý", "Ema Malá", "Iva Bez" }));
        Assert.That(cut.Find("th[data-sort-key='age']").GetAttribute("aria-sort"), Is.EqualTo("descending"));

        cut.Find($"tr[data-application-id='{young.ApplicationId}']").Click();

        var action = _dispatcher.OfType<Tabormat.Frontend.Store.ApplicationNavigation.SetApplicationNavigationAction>().Single();
        Assert.That(action.Items.Select(i => i.ApplicationId), Is.EqualTo(new[] { old.ApplicationId, young.ApplicationId, unknown.ApplicationId }));
        Assert.That(action.SourceUrl, Is.EqualTo($"/organizer/camps/{TestCampId}?tab=participants&sort=-age"));
    }

    // Stav in the order of an application's life; Datum přihlášení by the submission time.
    [Test]
    public void SortByStatusAndSubmission()
    {
        Nav.NavigateTo($"/organizer/camps/{TestCampId}?tab=participants");
        var cut = RenderParticipantsTab(CreateParticipantsResponse(
            CreateParticipant("A", "Zamítnutý", status: ApplicationStatus.Rejected, submittedAt: new DateTime(2024, 6, 3)),
            CreateParticipant("B", "Nový", status: ApplicationStatus.New, submittedAt: new DateTime(2024, 6, 1)),
            CreateParticipant("C", "Schválený", status: ApplicationStatus.Approved, submittedAt: new DateTime(2024, 6, 2))));

        cut.Find("th[data-sort-key='status'] button").Click();
        Assert.That(Names(cut), Is.EqualTo(new[] { "B Nový", "C Schválený", "A Zamítnutý" }));

        cut.Find("th[data-sort-key='submitted'] button").Click();
        Assert.That(Names(cut), Is.EqualTo(new[] { "B Nový", "C Schválený", "A Zamítnutý" }));
        cut.Find("th[data-sort-key='submitted'] button").Click();
        Assert.That(Names(cut), Is.EqualTo(new[] { "A Zamítnutý", "C Schválený", "B Nový" }));
        Assert.That(cut.FindAll("th[aria-sort]").Select(th => th.GetAttribute("data-sort-key")), Is.EqualTo(new[] { "submitted" }));
    }

    // ============================================================
    // FREE EVENT (D-052)
    // ============================================================

    // Nobody pays for a free event: every row says "Zdarma", never "Nezaplaceno" or "Faktura nevystavena", even next
    // to an unpaid invoice issued before the event became free.
    [Test]
    public void FreeEvent_PaymentColumnSaysZdarma()
    {
        var withoutInvoice = CreateParticipant(firstName: "Jan", status: ApplicationStatus.Approved);
        var withUnpaidInvoice = CreateParticipant(firstName: "Eva", status: ApplicationStatus.Approved);
        var cut = RenderParticipantsTab(
            CreateParticipantsResponse(withoutInvoice, withUnpaidInvoice),
            CreateInvoicesResponse(CreateInvoice(withUnpaidInvoice.ApplicationId, status: InvoiceStatus.Sent,
                sentAt: new DateTime(2025, 6, 1), dueDate: new DateTime(2099, 1, 1))),
            isFreeEvent: true);

        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[data-payment-status]"), Has.Count.EqualTo(2)));
        Assert.That(cut.FindAll("[data-payment-status]").Select(c => c.TextContent.Trim()), Is.All.EqualTo("Zdarma"));
        Assert.That(cut.Find("[data-participants-table]").TextContent, Does.Not.Contain("Nezaplaceno").And.Not.Contain("Faktura nevystavena"));
    }

    [Test]
    public void FreeEvent_HasNoPaymentFilter()
    {
        var cut = RenderParticipantsTab(CreateParticipantsResponse(CreateParticipant()), isFreeEvent: true);

        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[data-part-status-filter]"), Has.Count.EqualTo(1)));
        Assert.That(cut.FindAll("[data-part-payment-filter]"), Is.Empty);
    }

    [Test]
    public void FreeEvent_FloatingBarOffersNoBulkInvoices()
    {
        var cut = RenderParticipantsTab(CreateParticipantsResponse(CreateParticipant(firstName: "Jan", lastName: "Novák")), isFreeEvent: true);
        cut.WaitForElement("input[aria-label='Vybrat Jan Novák']").Change(true);

        var buttons = cut.FindAll("button").Select(b => b.TextContent.Trim()).ToList();
        Assert.That(buttons, Has.Some.Contains("Změnit stav"));
        Assert.That(buttons, Has.None.Contains("Vygenerovat faktury"));
    }

    // Regression: at 1440 px the participants table was 1286 px wide in a 1096 px card ("Datum přihlášení" cut off).
    [Test]
    public void ParticipantsTab_ParentEmailOnlyOnVeryWideScreens()
    {
        var cut = RenderParticipantsTab(CreateParticipantsResponse(CreateParticipant(parentEmail: "rodic@test.cz")));

        var email = cut.WaitForElement("[data-parent-email]");
        Assert.That(email.ClassList, Does.Contain("hidden"));
        Assert.That(email.ClassList, Does.Contain("2xl:block"));
        Assert.That(cut.FindAll("[data-participants-table] th").All(th => !th.ClassList.Contains("px-6")), Is.True);
    }

    // Regression: with rows selected the floating bulk bar covered the last rows of the table.
    [Test]
    public void ParticipantsTab_SelectionLeavesRoomForTheFloatingBar()
    {
        var cut = RenderParticipantsTab(CreateParticipantsResponse(CreateParticipant(firstName: "Jan", lastName: "Novák")));

        var wrapper = cut.WaitForElement("[data-participants-wrapper]");
        Assert.That(wrapper.ClassList, Does.Not.Contain("pb-24"));
        cut.Find("input[aria-label='Vybrat Jan Novák']").Change(true);

        Assert.That(cut.Find("[data-participants-wrapper]").ClassList, Does.Contain("pb-24"));
    }

    // Regression (axe color-contrast, dark theme): a selected row with a yellow status pill ("Čeká na doplnění") fell to
    // 4.4:1 under the 10 % primary tint; the dark theme tints selected rows 5 %.
    [Test]
    public void ParticipantsTab_SelectedRow_UsesALighterTintInTheDarkTheme()
    {
        var participant = CreateParticipant(firstName: "Jan", lastName: "Novák", status: ApplicationStatus.PendingCompletion);
        var cut = RenderParticipantsTab(CreateParticipantsResponse(participant));

        cut.WaitForElement("input[aria-label='Vybrat Jan Novák']").Change(true);

        var row = cut.Find($"tr[data-application-id='{participant.ApplicationId}']");
        Assert.That(row.ClassList, Does.Contain("bg-primary/10").And.Contain("dark:bg-primary/5"));
    }

    // A camp can have hundreds of participants: the table renders its rows through Virtualize.
    [Test]
    public void ParticipantsTab_RendersRowsThroughVirtualize()
    {
        var cut = RenderParticipantsTab(CreateParticipantsResponse(
            CreateParticipant(firstName: "Jan", lastName: "Novák"),
            CreateParticipant(firstName: "Eva", lastName: "Malá")));

        cut.WaitForAssertion(() =>
        {
            var virtualize = cut.FindComponent<Virtualize<ParticipantListItemResponse>>();
            Assert.That(virtualize.Instance.OverscanCount, Is.EqualTo(5));
            Assert.That(virtualize.Instance.Items!.Select(p => p.ChildFirstName), Is.EquivalentTo(new[] { "Jan", "Eva" }));
        });
    }

    [Test]
    public void ParticipantsTab_LoadsParticipantsFromApi()
    {
        RenderParticipantsTab();

        Assert.That(_apiClient.LastParticipantsCampId, Is.EqualTo(TestCampId));
    }

    [Test]
    public void ParticipantsTab_ShowsHeading()
    {
        RenderParticipantsTab();
        var cut = RenderParticipantsTab();

        Assert.That(cut.Markup, Does.Contain("Účastníci"));
    }

    [Test]
    public void ParticipantsTab_ShowsExportDropdownToggle()
    {
        var cut = RenderParticipantsTab();

        var toggle = cut.Find("[data-export-dropdown-toggle]");
        Assert.That(toggle, Is.Not.Null);
        Assert.That(toggle.TextContent, Does.Contain("Export"));
        Assert.That(toggle.InnerHtml, Does.Contain("expand_more"));
    }

    [Test]
    public void ParticipantsTab_ExportDropdown_InitiallyClosed()
    {
        var cut = RenderParticipantsTab();
        var menus = cut.FindAll("[data-export-dropdown-menu]");
        Assert.That(menus.Count, Is.EqualTo(0));
    }

    [Test]
    public void ParticipantsTab_ExportDropdown_OpensOnClick()
    {
        var cut = RenderParticipantsTab();
        cut.Find("[data-export-dropdown-toggle]").Click();
        var menu = cut.Find("[data-export-dropdown-menu]");
        Assert.That(menu.TextContent, Does.Contain("Export CSV"));
        Assert.That(menu.TextContent, Does.Contain("Export Excel"));
    }

    [Test]
    public void ParticipantsTab_ShowsFilterBar()
    {
        var cut = RenderParticipantsTab();

        var filters = cut.Find("[data-participants-filters]");
        Assert.That(filters, Is.Not.Null);
    }

    [Test]
    public void ParticipantsTab_ShowsSearchInput()
    {
        var cut = RenderParticipantsTab();

        Assert.That(cut.Markup, Does.Contain("Hledat podle jména nebo e-mailu"));
    }

    [Test]
    public void ParticipantsTab_ShowsStatusFilter()
    {
        var cut = RenderParticipantsTab();

        Assert.That(cut.Markup, Does.Contain("Stav: Vše"));
        Assert.That(cut.Markup, Does.Contain("Nová"));
        Assert.That(cut.Markup, Does.Contain("Čeká na doplnění"));
        Assert.That(cut.Markup, Does.Contain("Schváleno"));
        Assert.That(cut.Markup, Does.Contain("Zamítnuto"));
        Assert.That(cut.Markup, Does.Contain("Zrušeno"));
    }

    [Test]
    public void ParticipantsTab_ShowsPaymentFilter()
    {
        var cut = RenderParticipantsTab();

        Assert.That(cut.Markup, Does.Contain("Platba: Vše"));
    }

    [Test]
    public void ParticipantsTab_ShowsTable_WithParticipants()
    {
        var response = CreateParticipantsResponse(
            CreateParticipant("Jan", "Novák", status: ApplicationStatus.Approved, isPaid: true),
            CreateParticipant("Petra", "Svobodová", status: ApplicationStatus.New, isPaid: false)
        );
        var cut = RenderParticipantsTab(response);

        var table = cut.Find("[data-participants-table]");
        Assert.That(table, Is.Not.Null);
        Assert.That(cut.Markup, Does.Contain("Jan Novák"));
        Assert.That(cut.Markup, Does.Contain("Petra Svobodová"));
    }

    [Test]
    public void ParticipantsTab_ShowsTableHeaders()
    {
        var response = CreateParticipantsResponse(CreateParticipant());
        var cut = RenderParticipantsTab(response);

        var headers = cut.FindAll("th");
        var headerTexts = headers.Select(h => h.TextContent.Trim()).ToList();

        Assert.That(headerTexts, Has.Some.Contains("Jméno"));
        Assert.That(headerTexts, Has.Some.Contains("Věk"));
        Assert.That(headerTexts, Has.Some.Contains("Stav"));
        Assert.That(headerTexts, Has.Some.Contains("Platba"));
        Assert.That(headerTexts, Has.Some.Contains("Faktura"));
        Assert.That(headerTexts, Has.Some.Contains("Datum přihlášení"));
    }

    [Test]
    public void ParticipantsTab_ShowsSelectAllCheckbox()
    {
        var response = CreateParticipantsResponse(CreateParticipant());
        var cut = RenderParticipantsTab(response);

        var selectAllCheckbox = cut.Find("thead input[type='checkbox']");
        Assert.That(selectAllCheckbox, Is.Not.Null);
        Assert.That(selectAllCheckbox.GetAttribute("aria-label"), Is.EqualTo("Vybrat vše"));
    }

    [Test]
    public void ParticipantsTab_ShowsParticipantInitials()
    {
        var response = CreateParticipantsResponse(CreateParticipant("Jan", "Novák"));
        var cut = RenderParticipantsTab(response);

        Assert.That(cut.Markup, Does.Contain("JN"));
    }

    [Test]
    public void ParticipantsTab_ShowsParentEmail()
    {
        var response = CreateParticipantsResponse(CreateParticipant(parentEmail: "parent@test.cz"));
        var cut = RenderParticipantsTab(response);

        Assert.That(cut.Markup, Does.Contain("parent@test.cz"));
    }

    [Test]
    public void ParticipantsTab_ShowsNoInvoiceBadge_WhenNoInvoiceExists()
    {
        var appId = Guid.NewGuid();
        var response = CreateParticipantsResponse(CreateParticipant(status: ApplicationStatus.Approved, applicationId: appId));
        var invoices = CreateInvoicesResponse(); // empty
        var cut = RenderParticipantsTab(response, invoices);

        var paymentCell = cut.Find("[data-payment-status]");
        Assert.That(paymentCell.InnerHtml, Does.Contain("Faktura nevystavena"));
    }

    // Only an approved application gets an invoice: on a new, waiting, rejected or cancelled one without an invoice
    // "Faktura nevystavena" read as a to-do, so the payment cell is just "—".
    [TestCase(ApplicationStatus.New)]
    [TestCase(ApplicationStatus.PendingCompletion)]
    [TestCase(ApplicationStatus.Rejected)]
    [TestCase(ApplicationStatus.Cancelled)]
    public void ParticipantsTab_NotApprovedWithoutInvoice_ShowsNoPaymentState(ApplicationStatus status)
    {
        var response = CreateParticipantsResponse(CreateParticipant(status: status));
        var cut = RenderParticipantsTab(response, CreateInvoicesResponse());

        var paymentCell = cut.Find("[data-payment-status]");
        Assert.Multiple(() =>
        {
            Assert.That(paymentCell.TextContent.Trim(), Is.EqualTo("—"));
            Assert.That(paymentCell.InnerHtml, Does.Not.Contain("Faktura nevystavena"));
        });
    }

    [Test]
    public void ParticipantsTab_ShowsNotSentBadge_WhenInvoiceNotSent()
    {
        var appId = Guid.NewGuid();
        var response = CreateParticipantsResponse(CreateParticipant(applicationId: appId));
        var invoices = CreateInvoicesResponse(CreateInvoice(appId, status: InvoiceStatus.Issued, sentAt: null));
        var cut = RenderParticipantsTab(response, invoices);

        var paymentCell = cut.Find("[data-payment-status]");
        Assert.That(paymentCell.InnerHtml, Does.Contain("Faktura neodeslána"));
    }

    // D-053: an advance is recorded and the rest is still due - also on an invoice that was not e-mailed; after the due
    // date "Po splatnosti" wins. The payment filter has the state too.
    [TestCase(10, "Částečně zaplaceno", "partially_paid")]
    [TestCase(-1, "Po splatnosti", "overdue")]
    public void ParticipantsTab_PartialPayment_ShowsPartiallyPaidUntilTheDueDate(int dueInDays, string expected, string filter)
    {
        var appId = Guid.NewGuid();
        var other = Guid.NewGuid();
        var response = CreateParticipantsResponse(
            CreateParticipant(applicationId: appId), CreateParticipant("Jan", "Bez", applicationId: other));
        var partial = CreateInvoice(appId, status: dueInDays > 0 ? InvoiceStatus.PartiallyPaid : InvoiceStatus.Overdue,
            sentAt: null, dueDate: TestClock.TodayMidnight.AddDays(dueInDays));
        partial.PaidAmount = 1000m;
        var unpaid = CreateInvoice(other, status: InvoiceStatus.Sent, invoiceNumber: "INV-002",
            sentAt: TestClock.TodayMidnight.AddDays(-5), dueDate: TestClock.TodayMidnight.AddDays(10));
        var cut = RenderParticipantsTab(response, CreateInvoicesResponse(partial, unpaid));

        string PaymentOf(Guid id) => cut.Find($"tr[data-application-id='{id}'] [data-payment-status]").TextContent.Trim();
        Assert.That(PaymentOf(appId), Is.EqualTo(expected));
        Assert.That(PaymentOf(other), Is.EqualTo("Nezaplaceno"));
        // B-196: paid in part has its own colour (teal), not the blue of an issued invoice.
        Assert.That(cut.Find($"tr[data-application-id='{appId}'] [data-payment-status] > span").ClassList,
            dueInDays > 0 ? Does.Contain("bg-status-partial-bg") : Does.Contain("bg-status-error-bg"));

        cut.Find("select[data-part-payment-filter]").Change(filter);

        Assert.That(cut.FindAll("tr[data-application-id]").Select(r => r.GetAttribute("data-application-id")), Is.EqualTo(new[] { appId.ToString() }));
    }

    [Test]
    public void ParticipantsTab_ShowsUnpaidBadge_WhenSentAndBeforeDueDate()
    {
        var appId = Guid.NewGuid();
        var response = CreateParticipantsResponse(CreateParticipant(applicationId: appId));
        var invoices = CreateInvoicesResponse(CreateInvoice(appId, status: InvoiceStatus.Sent,
            sentAt: TestClock.TodayMidnight.AddDays(-5), dueDate: TestClock.TodayMidnight.AddDays(10)));
        var cut = RenderParticipantsTab(response, invoices);

        var paymentCell = cut.Find("[data-payment-status]");
        Assert.That(paymentCell.InnerHtml, Does.Contain("Nezaplaceno"));
    }

    [Test]
    public void ParticipantsTab_ShowsOverdueBadge_WhenSentAndPastDueDate()
    {
        var appId = Guid.NewGuid();
        var response = CreateParticipantsResponse(CreateParticipant(applicationId: appId));
        var invoices = CreateInvoicesResponse(CreateInvoice(appId, status: InvoiceStatus.Sent,
            sentAt: TestClock.TodayMidnight.AddDays(-30), dueDate: TestClock.TodayMidnight.AddDays(-5)));
        var cut = RenderParticipantsTab(response, invoices);

        var paymentCell = cut.Find("[data-payment-status]");
        Assert.That(paymentCell.InnerHtml, Does.Contain("Po splatnosti"));
    }

    // Today is 15 July in Prague (TestClock: 00:30 CEST, still 14 July in UTC). An invoice due today is not overdue;
    // one due yesterday in Prague is, although the UTC date would still be the due date.
    [TestCase(15, "Nezaplaceno")]
    [TestCase(14, "Po splatnosti")]
    public void ParticipantsTab_PaymentLabel_ComparesDueDateWithThePragueCalendarDay(int dueDay, string expected)
    {
        var appId = Guid.NewGuid();
        var response = CreateParticipantsResponse(CreateParticipant(applicationId: appId));
        var invoices = CreateInvoicesResponse(CreateInvoice(appId, status: InvoiceStatus.Sent,
            sentAt: new DateTime(2026, 7, 1), dueDate: new DateTime(2026, 7, dueDay)));
        var cut = RenderParticipantsTab(response, invoices);

        Assert.That(cut.Find("[data-payment-status]").TextContent.Trim(), Is.EqualTo(expected));
    }

    // The page reads today from TimeProvider on every render, so an invoice due today turns overdue once the clock
    // passes midnight.
    [Test]
    public void ParticipantsTab_InvoiceDueToday_BecomesOverdueAfterMidnight()
    {
        var appId = Guid.NewGuid();
        var response = CreateParticipantsResponse(CreateParticipant(applicationId: appId));
        var invoices = CreateInvoicesResponse(CreateInvoice(appId, status: InvoiceStatus.Sent,
            sentAt: new DateTime(2026, 7, 1), dueDate: new DateTime(2026, 7, 15)));
        var cut = RenderParticipantsTab(response, invoices);
        Assert.That(cut.Find("[data-payment-status]").TextContent.Trim(), Is.EqualTo("Nezaplaceno"));

        _clock.Advance(TimeSpan.FromDays(1));
        cut.Render();

        Assert.That(cut.Find("[data-payment-status]").TextContent.Trim(), Is.EqualTo("Po splatnosti"));
    }

    [Test]
    public void ParticipantsTab_ShowsPaidBadge_WhenInvoicePaid()
    {
        var appId = Guid.NewGuid();
        var response = CreateParticipantsResponse(CreateParticipant(applicationId: appId, isPaid: true));
        var invoices = CreateInvoicesResponse(CreateInvoice(appId, status: InvoiceStatus.Paid,
            sentAt: TestClock.TodayMidnight.AddDays(-10), paidAt: TestClock.TodayMidnight));
        var cut = RenderParticipantsTab(response, invoices);

        var paymentCell = cut.Find("[data-payment-status]");
        Assert.That(paymentCell.InnerHtml, Does.Contain("Zaplaceno"));
    }

    [Test]
    public void ParticipantsTab_CancelledInvoice_TreatedAsNoInvoice()
    {
        var appId = Guid.NewGuid();
        var response = CreateParticipantsResponse(CreateParticipant(status: ApplicationStatus.Approved, applicationId: appId));
        var invoices = CreateInvoicesResponse(CreateInvoice(appId, status: InvoiceStatus.Cancelled));
        var cut = RenderParticipantsTab(response, invoices);

        var paymentCell = cut.Find("[data-payment-status]");
        Assert.That(paymentCell.InnerHtml, Does.Contain("Faktura nevystavena"));
    }

    [Test]
    public void ParticipantsTab_ShowsSubmittedDate()
    {
        var response = CreateParticipantsResponse(CreateParticipant(submittedAt: new DateTime(2024, 6, 15)));
        var cut = RenderParticipantsTab(response);

        Assert.That(cut.Markup, Does.Contain("15.06.2024"));
    }

    [Test]
    public void ParticipantsTab_StatusFilter_FiltersParticipants()
    {
        var response = CreateParticipantsResponse(
            CreateParticipant("Jan", "Novák", status: ApplicationStatus.Approved),
            CreateParticipant("Petra", "Svobodová", status: ApplicationStatus.New)
        );
        var cut = RenderParticipantsTab(response);

        var statusSelect = cut.Find("[data-part-status-filter]");
        statusSelect.Change("Approved");

        Assert.That(cut.Markup, Does.Contain("Jan Novák"));
        Assert.That(cut.Markup, Does.Not.Contain("Petra Svobodová"));
    }

    // O12: the search ignores case, diacritics and surrounding spaces, as people type on a phone without háčky.
    [TestCase("cermak", "Tomáš Čermák")]
    [TestCase("CERMAK ", "Tomáš Čermák")]
    [TestCase("zacek", "Jakub Žáček")]
    [TestCase("tomas", "Tomáš Čermák")]
    [TestCase("  novakova@rodic.cz", "Jakub Žáček")]
    [TestCase("Čermák", "Tomáš Čermák")]
    public void ParticipantsTab_Search_IgnoresCaseDiacriticsAndSurroundingSpaces(string typed, string expectedChild)
    {
        var response = CreateParticipantsResponse(
            CreateParticipant("Tomáš", "Čermák", parentEmail: "cermak.otec@rodic.cz"),
            CreateParticipant("Jakub", "Žáček", parentEmail: "novakova@rodic.cz"),
            CreateParticipant("Petra", "Svobodová", parentEmail: "svoboda@rodic.cz"));
        var cut = RenderParticipantsTab(response);

        cut.Find("[data-participants-filters] input[type=text]").Input(typed);
        _clock.Advance(Tabormat.Frontend.Components.Forms.SearchInput.DebounceDelay);

        cut.WaitForAssertion(() =>
        {
            Assert.That(cut.Markup, Does.Contain(expectedChild));
            Assert.That(cut.Markup, Does.Not.Contain("Petra Svobodová"));
        });
    }

    [Test]
    public void ParticipantsTab_PaymentFilter_FiltersPaid()
    {
        var appIdPaid = Guid.NewGuid();
        var appIdUnpaid = Guid.NewGuid();
        var response = CreateParticipantsResponse(
            CreateParticipant("Jan", "Novák", isPaid: true, applicationId: appIdPaid),
            CreateParticipant("Petra", "Svobodová", isPaid: false, applicationId: appIdUnpaid)
        );
        var invoices = CreateInvoicesResponse(
            CreateInvoice(appIdPaid, status: InvoiceStatus.Paid, sentAt: TestClock.TodayMidnight, paidAt: TestClock.TodayMidnight),
            CreateInvoice(appIdUnpaid, status: InvoiceStatus.Sent, sentAt: TestClock.TodayMidnight, dueDate: TestClock.TodayMidnight.AddDays(10))
        );
        var cut = RenderParticipantsTab(response, invoices);

        var paymentSelect = cut.Find("[data-part-payment-filter]");
        paymentSelect.Change("paid");

        Assert.That(cut.Markup, Does.Contain("Jan Novák"));
        Assert.That(cut.Markup, Does.Not.Contain("Petra Svobodová"));
    }

    [Test]
    public void ParticipantsTab_MoreThan100Applications_LoadsEveryApiPage()
    {
        var participants = Enumerable.Range(1, 130)
            .Select(i => CreateParticipant($"Dítě{i:000}", "Novák", status: ApplicationStatus.Approved))
            .ToList();
        _apiClient.PagedParticipants = participants;
        // Every participant has an issued invoice – including those on the second API page.
        _apiClient.PagedInvoices = participants
            .Select((p, i) => CreateInvoice(p.ApplicationId, status: InvoiceStatus.Issued, invoiceNumber: $"INV-{i:000}"))
            .ToList();

        var cut = RenderParticipantsTab();

        var pagination = cut.FindComponent<Tabormat.Frontend.Components.Data.Pagination>();
        Assert.That(pagination.Instance.TotalItems, Is.EqualTo(130));

        cut.Find("[data-part-payment-filter]").Change("no_invoice");
        Assert.That(cut.FindAll("[data-invoice-status]"), Is.Empty,
            "participants 101+ must not show 'Faktura nevystavena' because their invoices were on page 2");
    }

    [Test]
    public void ParticipantsTab_PaymentFilter_FiltersNoInvoice()
    {
        var appIdNoInvoice = Guid.NewGuid();
        var appIdWithInvoice = Guid.NewGuid();
        var response = CreateParticipantsResponse(
            CreateParticipant("Jan", "Novák", status: ApplicationStatus.Approved, applicationId: appIdNoInvoice),
            CreateParticipant("Petra", "Svobodová", status: ApplicationStatus.Approved, applicationId: appIdWithInvoice),
            CreateParticipant("Eva", "Nová", status: ApplicationStatus.New)
        );
        var invoices = CreateInvoicesResponse(
            CreateInvoice(appIdWithInvoice, status: InvoiceStatus.Issued)
        );
        var cut = RenderParticipantsTab(response, invoices);

        var paymentSelect = cut.Find("[data-part-payment-filter]");
        paymentSelect.Change("no_invoice");

        // Who still needs an invoice: the approved application without one, not the new one (it cannot be invoiced).
        Assert.That(cut.Markup, Does.Contain("Jan Novák"));
        Assert.That(cut.Markup, Does.Not.Contain("Petra Svobodová"));
        Assert.That(cut.Markup, Does.Not.Contain("Eva Nová"));
    }

    [Test]
    public void ParticipantsTab_PaymentFilter_FiltersOverdue()
    {
        var appIdOverdue = Guid.NewGuid();
        var appIdNotOverdue = Guid.NewGuid();
        var response = CreateParticipantsResponse(
            CreateParticipant("Jan", "Novák", applicationId: appIdOverdue),
            CreateParticipant("Petra", "Svobodová", applicationId: appIdNotOverdue)
        );
        var invoices = CreateInvoicesResponse(
            CreateInvoice(appIdOverdue, status: InvoiceStatus.Sent, sentAt: TestClock.TodayMidnight.AddDays(-30), dueDate: TestClock.TodayMidnight.AddDays(-5)),
            CreateInvoice(appIdNotOverdue, status: InvoiceStatus.Sent, sentAt: TestClock.TodayMidnight, dueDate: TestClock.TodayMidnight.AddDays(10))
        );
        var cut = RenderParticipantsTab(response, invoices);

        var paymentSelect = cut.Find("[data-part-payment-filter]");
        paymentSelect.Change("overdue");

        Assert.That(cut.Markup, Does.Contain("Jan Novák"));
        Assert.That(cut.Markup, Does.Not.Contain("Petra Svobodová"));
    }

    [Test]
    public void ParticipantsTab_SearchFilter_FiltersByName()
    {
        var response = CreateParticipantsResponse(
            CreateParticipant("Jan", "Novák"),
            CreateParticipant("Petra", "Svobodová")
        );
        var cut = RenderParticipantsTab(response);

        var input = cut.Find("input[type='text']");
        input.Input("Jan");

        Assert.That(cut.Markup, Does.Contain("Jan Novák"));
        Assert.That(cut.Markup, Does.Not.Contain("Petra Svobodová"));
    }

    [Test]
    public void ParticipantsTab_FilterEmptyState_ShowsMessage()
    {
        var response = CreateParticipantsResponse(
            CreateParticipant("Jan", "Novák", status: ApplicationStatus.Approved)
        );
        var cut = RenderParticipantsTab(response);

        var statusSelect = cut.Find("[data-part-status-filter]");
        statusSelect.Change("Rejected");

        Assert.That(cut.Markup, Does.Contain("Žádní účastníci neodpovídají zadaným filtrům"));
    }

    [Test]
    public void ParticipantsTab_SelectSingle_ShowsFloatingBar()
    {
        var response = CreateParticipantsResponse(
            CreateParticipant("Jan", "Novák"),
            CreateParticipant("Petra", "Svobodová")
        );
        var cut = RenderParticipantsTab(response);

        var checkboxes = cut.FindAll("tbody input[type='checkbox']");
        checkboxes[0].Change(true);

        Assert.That(cut.Markup, Does.Contain("položka vybrána"));
    }

    [Test]
    public void ParticipantsTab_SelectAll_ShowsFloatingBar()
    {
        var response = CreateParticipantsResponse(
            CreateParticipant("Jan", "Novák"),
            CreateParticipant("Petra", "Svobodová")
        );
        var cut = RenderParticipantsTab(response);

        var selectAll = cut.Find("thead input[type='checkbox']");
        selectAll.Change(true);

        Assert.That(cut.Markup, Does.Contain("položky vybrány"));
    }

    [Test]
    public void ParticipantsTab_FloatingBar_ShowsBulkActions()
    {
        var response = CreateParticipantsResponse(CreateParticipant("Jan", "Novák"));
        var cut = RenderParticipantsTab(response);

        var checkbox = cut.Find("tbody input[type='checkbox']");
        checkbox.Change(true);

        Assert.That(cut.Markup, Does.Contain("Změnit stav"));
        Assert.That(cut.Markup, Does.Contain("Odeslat e-mail"));
        Assert.That(cut.Markup, Does.Contain("Export"));
    }

    [Test]
    public void ParticipantsTab_FloatingBar_DeselectAll()
    {
        var response = CreateParticipantsResponse(CreateParticipant("Jan", "Novák"));
        var cut = RenderParticipantsTab(response);

        var checkbox = cut.Find("tbody input[type='checkbox']");
        checkbox.Change(true);
        Assert.That(cut.FindAll("[role='toolbar']").Count, Is.EqualTo(1));

        var deselectBtn = cut.FindAll("button").FirstOrDefault(b => b.TextContent.Contains("Zrušit výběr"));
        Assert.That(deselectBtn, Is.Not.Null);
        deselectBtn!.Click();

        Assert.That(cut.FindAll("[role='toolbar']").Count, Is.EqualTo(0));
    }

    [Test]
    public void ParticipantsTab_SelectAll_SelectsAllFilteredNotJustPaged()
    {
        // Create 105 participants (more than PartPageSize=100)
        var participants = Enumerable.Range(1, 105)
            .Select(i => CreateParticipant($"Účastník{i}", $"Příjmení{i}"))
            .ToArray();
        var response = CreateParticipantsResponse(participants);
        var cut = RenderParticipantsTab(response);

        // Select all
        var selectAll = cut.Find("thead input[type='checkbox']");
        selectAll.Change(true);

        // FloatingActionBar should show count of ALL 105 participants, not just 100
        Assert.That(cut.Markup, Does.Contain("105"));
    }

    [Test]
    public void ParticipantsTab_SelectAll_CrossPageBanner_ShownWhenMultiplePages()
    {
        // Create 105 participants (more than PartPageSize=100)
        var participants = Enumerable.Range(1, 105)
            .Select(i => CreateParticipant($"Účastník{i}", $"Příjmení{i}"))
            .ToArray();
        var response = CreateParticipantsResponse(participants);
        var cut = RenderParticipantsTab(response);

        // Select all
        var selectAll = cut.Find("thead input[type='checkbox']");
        selectAll.Change(true);

        // Cross-page banner should appear
        var banner = cut.Find("[data-cross-page-banner]");
        Assert.That(banner, Is.Not.Null);
        Assert.That(banner.TextContent, Does.Contain("105"));
        Assert.That(banner.TextContent, Does.Contain("včetně ostatních stránek"));
    }

    [Test]
    public void ParticipantsTab_CrossPageBanner_HiddenWhenSinglePage()
    {
        var response = CreateParticipantsResponse(
            CreateParticipant("Jan", "Novák"),
            CreateParticipant("Petra", "Svobodová")
        );
        var cut = RenderParticipantsTab(response);

        // Select all (only 2 participants, fits in one page)
        var selectAll = cut.Find("thead input[type='checkbox']");
        selectAll.Change(true);

        // Cross-page banner should NOT appear
        var banners = cut.FindAll("[data-cross-page-banner]");
        Assert.That(banners.Count, Is.EqualTo(0));
    }

    [Test]
    public void ParticipantsTab_CrossPageBanner_HiddenAfterDeselectAll()
    {
        // Create 105 participants
        var participants = Enumerable.Range(1, 105)
            .Select(i => CreateParticipant($"Účastník{i}", $"Příjmení{i}"))
            .ToArray();
        var response = CreateParticipantsResponse(participants);
        var cut = RenderParticipantsTab(response);

        // Select all
        var selectAll = cut.Find("thead input[type='checkbox']");
        selectAll.Change(true);
        Assert.That(cut.FindAll("[data-cross-page-banner]").Count, Is.EqualTo(1));

        // Deselect all via FloatingActionBar
        var deselectBtn = cut.FindAll("button").FirstOrDefault(b => b.TextContent.Contains("Zrušit výběr"));
        Assert.That(deselectBtn, Is.Not.Null);
        deselectBtn!.Click();

        // Banner should disappear
        Assert.That(cut.FindAll("[data-cross-page-banner]").Count, Is.EqualTo(0));
    }

    [Test]
    public void ParticipantsTab_SelectAll_DeselectAll_ClearsAllFilteredParticipants()
    {
        // Create 105 participants
        var participants = Enumerable.Range(1, 105)
            .Select(i => CreateParticipant($"Účastník{i}", $"Příjmení{i}"))
            .ToArray();
        var response = CreateParticipantsResponse(participants);
        var cut = RenderParticipantsTab(response);

        // Select all
        var selectAll = cut.Find("thead input[type='checkbox']");
        selectAll.Change(true);

        // Uncheck select all
        selectAll.Change(false);

        // FloatingActionBar should be hidden (no items selected)
        Assert.That(cut.FindAll("[role='toolbar']").Count, Is.EqualTo(0));
    }

    [Test]
    public void ParticipantsTab_RowClick_NavigatesToDetail()
    {
        var appId = Guid.NewGuid();
        var response = CreateParticipantsResponse(CreateParticipant("Jan", "Novák", applicationId: appId));
        var cut = RenderParticipantsTab(response);

        var nav = _ctx.Services.GetRequiredService<NavigationManager>();
        var row = cut.Find("tbody tr");
        row.Click();

        Assert.That(nav.Uri, Does.Contain($"/organizer/camps/{TestCampId}/participants/{appId}"));
    }

    // Regression: the row was clickable only with the mouse (tr @onclick, no link): the detail was unreachable
    // from the keyboard. The primary cell is a link; the row click remains.
    [Test]
    public void ParticipantsTab_PrimaryCell_IsALinkToTheApplication()
    {
        var appId = Guid.NewGuid();
        var cut = RenderParticipantsTab(CreateParticipantsResponse(CreateParticipant("Jan", "Novák", applicationId: appId)));

        var link = cut.Find("tbody tr a[data-row-link]");
        Assert.That(link.GetAttribute("href"), Is.EqualTo($"/organizer/camps/{TestCampId}/participants/{appId}"));
    }

    [Test]
    public async Task ParticipantsTab_ExportCsv_CallsFileDownloadService()
    {
        var cut = RenderParticipantsTab();
        cut.Find("[data-export-dropdown-toggle]").Click();
        await cut.Find("[data-export-csv-button]").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());

        Assert.That(_fileDownloadService.LastUrl, Does.Contain($"api/camps/{TestCampId}/participants/export"));
        Assert.That(_fileDownloadService.LastFallbackFileName, Is.EqualTo("participants.csv"));
    }

    [Test]
    public async Task ParticipantsTab_ExportItem_SlowMouseClick_StillDownloads()
    {
        var cut = RenderParticipantsTab();
        cut.Find("[data-export-dropdown-toggle]").Click(new Microsoft.AspNetCore.Components.Web.MouseEventArgs { Detail = 1 });

        // Pressing the mouse on the item blurs the toggle first; a press longer than the old 200 ms focusout delay
        // closed the menu before the click arrived.
        try
        {
            await cut.Find("[data-export-dropdown-toggle]").TriggerEventAsync("onfocusout", new Microsoft.AspNetCore.Components.Web.FocusEventArgs());
        }
        catch (MissingEventHandlerException)
        {
            // Nothing listens to focusout – exactly what the browser event would do then.
        }

        await cut.Find("[data-export-csv-button]").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs { Detail = 1 });

        Assert.That(_fileDownloadService.LastUrl, Does.Contain($"api/camps/{TestCampId}/participants/export"));
        Assert.That(_fileDownloadService.LastFallbackFileName, Is.EqualTo("participants.csv"));
        Assert.That(cut.FindAll("[data-export-dropdown-menu]"), Is.Empty);
    }

    [Test]
    public async Task ParticipantsTab_ExportInProgress_DisablesToggleUntilDownloadFinishes()
    {
        _fileDownloadService.PendingDownload = new TaskCompletionSource<bool>();
        var cut = RenderParticipantsTab();
        cut.Find("[data-export-dropdown-toggle]").Click(new Microsoft.AspNetCore.Components.Web.MouseEventArgs { Detail = 1 });

        var click = cut.Find("[data-export-csv-button]").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs { Detail = 1 });

        // docs/TESTING.md §6.6 (review checklist): no second export while the first request runs.
        cut.WaitForAssertion(() =>
        {
            var toggle = cut.Find("[data-export-dropdown-toggle]");
            Assert.That(toggle.HasAttribute("disabled"), Is.True);
            Assert.That(toggle.TextContent, Does.Contain("Exportování..."));
        });

        _fileDownloadService.PendingDownload.SetResult(true);
        await click;

        cut.WaitForAssertion(() => Assert.That(cut.Find("[data-export-dropdown-toggle]").HasAttribute("disabled"), Is.False));
    }

    [Test]
    public void ParticipantsTab_ExportToggle_IsAMenuButton()
    {
        var cut = RenderParticipantsTab();

        var toggle = cut.Find("[data-export-dropdown-toggle]");
        Assert.That(toggle.GetAttribute("aria-haspopup"), Is.EqualTo("menu"));
        toggle.Click(new Microsoft.AspNetCore.Components.Web.MouseEventArgs { Detail = 1 });
        Assert.That(cut.Find("[data-export-dropdown-menu]").GetAttribute("role"), Is.EqualTo("menu"));
        Assert.That(cut.FindAll("[data-export-dropdown-menu] [role='menuitem']"), Has.Count.EqualTo(3));
    }

    [Test]
    public async Task ParticipantsTab_ExportCsv_ShowsSuccessNotification()
    {
        var cut = RenderParticipantsTab();
        cut.Find("[data-export-dropdown-toggle]").Click();
        await cut.Find("[data-export-csv-button]").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());

        Assert.That(_notificationService.LastSuccessMessage, Does.Contain("CSV export"));
    }

    [Test]
    public async Task ParticipantsTab_ExportCsv_ShowsErrorOnFailure()
    {
        _fileDownloadService.ShouldThrow = new Exception("fail");
        var cut = RenderParticipantsTab();
        cut.Find("[data-export-dropdown-toggle]").Click();
        await cut.Find("[data-export-csv-button]").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());

        Assert.That(_notificationService.LastErrorMessage, Does.Contain("Nastala neočekávaná chyba. Zkuste to prosím znovu."));
    }

    [Test]
    public async Task ParticipantsTab_ExportExcel_CallsFileDownloadService()
    {
        var cut = RenderParticipantsTab();
        cut.Find("[data-export-dropdown-toggle]").Click();
        await cut.Find("[data-export-excel-button]").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());

        Assert.That(_fileDownloadService.LastUrl, Does.Contain($"api/camps/{TestCampId}/participants/export-excel"));
        Assert.That(_fileDownloadService.LastFallbackFileName, Is.EqualTo("participants.xlsx"));
    }

    [Test]
    public async Task ParticipantsTab_ExportExcel_ShowsSuccessNotification()
    {
        var cut = RenderParticipantsTab();
        cut.Find("[data-export-dropdown-toggle]").Click();
        await cut.Find("[data-export-excel-button]").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());

        Assert.That(_notificationService.LastSuccessMessage, Does.Contain("Excel export"));
    }

    [Test]
    public async Task ParticipantsTab_ExportExcel_ShowsErrorOnFailure()
    {
        _fileDownloadService.ShouldThrow = new Exception("fail");
        var cut = RenderParticipantsTab();
        cut.Find("[data-export-dropdown-toggle]").Click();
        await cut.Find("[data-export-excel-button]").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());

        Assert.That(_notificationService.LastErrorMessage, Does.Contain("Nastala neočekávaná chyba. Zkuste to prosím znovu."));
    }

    [Test]
    public void ParticipantsTab_ApiError_ShowsErrorState()
    {
        _apiClient.ParticipantsException = new ApiException("error", 500, null!, null!, null!);
        var cut = RenderParticipantsTab();

        Assert.That(cut.Markup, Does.Contain("Nepodařilo se načíst seznam účastníků."));
    }

    [Test]
    public void ParticipantsTab_NetworkError_ShowsNetworkError()
    {
        _apiClient.ParticipantsException = new HttpRequestException("network error");
        var cut = RenderParticipantsTab();

        Assert.That(cut.Markup, Does.Contain("Nepodařilo se připojit k serveru."));
    }

    [Test]
    public void ParticipantsTab_ClearFiltersButton_NotShown_WhenNoFilters()
    {
        var cut = RenderParticipantsTab();

        Assert.That(cut.Markup, Does.Not.Contain("filter_alt_off"));
    }

    [Test]
    public void ParticipantsTab_ClearFiltersButton_Shown_WhenStatusSelected()
    {
        var response = CreateParticipantsResponse(CreateParticipant());
        var cut = RenderParticipantsTab(response);

        var statusSelect = cut.Find("[data-part-status-filter]");
        statusSelect.Change("Approved");

        Assert.That(cut.Markup, Does.Contain("filter_alt_off"));
    }

    [Test]
    public void ParticipantsTab_Pagination_Shown_WhenMoreThanPageSize()
    {
        var participants = Enumerable.Range(1, 105)
            .Select(i => CreateParticipant($"Name{i}", $"Last{i}"))
            .ToArray();
        var response = CreateParticipantsResponse(participants);
        var cut = RenderParticipantsTab(response);

        Assert.That(cut.Markup, Does.Contain("Zobrazeno"));
        Assert.That(cut.Markup, Does.Contain("z 105 výsledků"));
    }

    // ============================================================
    // TAB: PARTICIPANTS - Invoice column
    // ============================================================

    [Test]
    public void ParticipantsTab_ShowsInvoiceColumnHeader()
    {
        var response = CreateParticipantsResponse(CreateParticipant());
        var cut = RenderParticipantsTab(response);

        var headers = cut.FindAll("th");
        var headerTexts = headers.Select(h => h.TextContent.Trim()).ToList();
        Assert.That(headerTexts, Has.Some.Contains("Faktura"));
    }

    private static string InvoiceStatusOf(IRenderedComponent<CampParticipantsTab> cut, Guid applicationId) =>
        cut.Find($"tr[data-application-id='{applicationId}'] [data-invoice-status]").TextContent.Trim();

    [TestCase(null, "—")]
    [TestCase(InvoiceStatus.Draft, "Koncept")]
    [TestCase(InvoiceStatus.Issued, "Vystaveno")]
    [TestCase(InvoiceStatus.Sent, "Odesláno")]
    [TestCase(InvoiceStatus.Paid, "Uhrazeno")]
    [TestCase(InvoiceStatus.PartiallyPaid, "Částečně uhrazeno")]
    [TestCase(InvoiceStatus.Overdue, "Po splatnosti")]
    [TestCase(InvoiceStatus.Cancelled, "Stornováno")]
    public void ParticipantsTab_InvoiceColumn_ShowsTheInvoiceStatus(InvoiceStatus? invoiceStatus, string expected)
    {
        var appId = Guid.NewGuid();
        var response = CreateParticipantsResponse(CreateParticipant(applicationId: appId));
        var invoices = invoiceStatus is null
            ? CreateInvoicesResponse()
            : CreateInvoicesResponse(CreateInvoice(appId, invoiceStatus.Value, isGenerated: false));

        var cut = RenderParticipantsTab(response, invoices);

        Assert.That(InvoiceStatusOf(cut, appId), Is.EqualTo(expected));
    }

    [Test]
    public void ParticipantsTab_InvoiceColumn_MapsCorrectlyPerParticipant()
    {
        var appId1 = Guid.NewGuid();
        var appId2 = Guid.NewGuid();
        var appId3 = Guid.NewGuid();
        var response = CreateParticipantsResponse(
            CreateParticipant("Jan", "Novák", applicationId: appId1),
            CreateParticipant("Petra", "Svobodová", applicationId: appId2),
            CreateParticipant("Ota", "Bez", applicationId: appId3)
        );
        var invoices = CreateInvoicesResponse(
            CreateInvoice(appId2, InvoiceStatus.Sent, isGenerated: false),
            CreateInvoice(appId1, InvoiceStatus.Paid, isGenerated: false)
        );

        var cut = RenderParticipantsTab(response, invoices);

        Assert.That(InvoiceStatusOf(cut, appId1), Is.EqualTo("Uhrazeno"));
        Assert.That(InvoiceStatusOf(cut, appId2), Is.EqualTo("Odesláno"));
        Assert.That(InvoiceStatusOf(cut, appId3), Is.EqualTo("—"));
    }

    [Test]
    public void ParticipantsTab_InvoiceColumn_LoadsInvoicesFromApi()
    {
        var response = CreateParticipantsResponse(CreateParticipant());
        RenderParticipantsTab(response);

        Assert.That(_apiClient.LastCampInvoicesCampId, Is.EqualTo(TestCampId));
    }

    // B-133: a failed load of the invoices emptied the map silently: approved rows said "Faktura nevystavena" and the
    // payment filter filtered by data that was not there. The participants still show, their payment is "Nenačteno".
    [Test]
    public void ParticipantsTab_InvoicesFailToLoad_SaysNotLoaded_DisablesThePaymentFilter_AndRetries()
    {
        var appId = Guid.NewGuid();
        var response = CreateParticipantsResponse(CreateParticipant(applicationId: appId, status: ApplicationStatus.Approved));
        _apiClient.CampInvoicesException = new HttpRequestException("network error");

        var cut = RenderParticipantsTab(response);

        Assert.Multiple(() =>
        {
            Assert.That(InvoiceStatusOf(cut, appId), Is.EqualTo("Nenačteno"));
            Assert.That(cut.Find($"tr[data-application-id='{appId}'] [data-payment-status]").TextContent.Trim(), Is.EqualTo("Nenačteno"));
            Assert.That(cut.Find("[data-invoices-load-error]").GetAttribute("role"), Is.EqualTo("alert"));
            // The lead and, when it says more, the reason (here no connection) - not "could not load" twice.
            Assert.That(cut.Find("[data-invoices-load-error] p").TextContent.Trim(),
                Is.EqualTo("Stav faktur se nepodařilo načíst, sloupce Platba a Faktura proto nejsou k dispozici. Nepodařilo se připojit k serveru."));
            Assert.That(cut.Find("select[data-part-payment-filter]").HasAttribute("disabled"), Is.True);
        });

        _apiClient.CampInvoicesException = null;
        _apiClient.CampInvoicesResult = CreateInvoicesResponse(CreateInvoice(appId, status: InvoiceStatus.Issued, sentAt: null));
        cut.Find("[data-invoices-retry]").Click();

        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[data-invoices-load-error]"), Is.Empty));
        Assert.Multiple(() =>
        {
            Assert.That(InvoiceStatusOf(cut, appId), Is.EqualTo("Vystaveno"));
            Assert.That(cut.Find($"tr[data-application-id='{appId}'] [data-payment-status]").TextContent.Trim(), Is.EqualTo("Faktura neodeslána"));
            Assert.That(cut.Find("select[data-part-payment-filter]").HasAttribute("disabled"), Is.False);
        });
    }

    // B-133: the bulk invoice dialog counts who gets an invoice from the invoices; without them it is not offered.
    [Test]
    public void ParticipantsTab_InvoicesFailToLoad_OffersNoBulkInvoice()
    {
        var appId = Guid.NewGuid();
        _apiClient.CampInvoicesException = new HttpRequestException("network error");
        var cut = RenderParticipantsTab(CreateParticipantsResponse(CreateParticipant(applicationId: appId, status: ApplicationStatus.Approved)));

        cut.Find($"tr[data-application-id='{appId}'] input[type='checkbox']").Change(true);

        var actions = cut.FindAll("button").Select(b => b.TextContent.Trim()).ToList();
        Assert.That(actions, Has.Some.Contains("Změnit stav"));
        Assert.That(actions, Has.None.Contains("Vygenerovat faktury"));
    }

    // B-133: a payment filter chosen before a failed reload would hide rows by data that is not there; it is cleared.
    [Test]
    public void ParticipantsTab_InvoicesFailOnReload_ClearsThePaymentFilter()
    {
        var appId = Guid.NewGuid();
        var other = Guid.NewGuid();
        var cut = RenderParticipantsTab(
            CreateParticipantsResponse(CreateParticipant(applicationId: appId, status: ApplicationStatus.Approved), CreateParticipant("Jan", "Bez", applicationId: other, status: ApplicationStatus.Approved)),
            CreateInvoicesResponse(CreateInvoice(appId, status: InvoiceStatus.Paid, paidAt: new DateTime(2025, 6, 1), sentAt: new DateTime(2025, 5, 1))));
        cut.Find("select[data-part-payment-filter]").Change("paid");
        Assert.That(cut.FindAll("tr[data-application-id]"), Has.Count.EqualTo(1));

        Assert.That(cut.FindAll("[data-invoices-load-error]"), Is.Empty);

        // A bulk change reloads the list; this time the invoices fail.
        _apiClient.CampInvoicesException = new HttpRequestException("network error");
        cut.Find($"tr[data-application-id='{appId}'] input[type='checkbox']").Change(true);
        cut.FindAll("button").First(b => b.TextContent.Contains("Změnit stav")).Click();
        cut.Find("[data-bulk-status-select]").Change("Cancelled");
        cut.Find("[data-bulk-status-submit]").Click();

        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[data-invoices-load-error]"), Has.Count.EqualTo(1)));
        Assert.That(cut.FindAll("tr[data-application-id]"), Has.Count.EqualTo(2), "the filter is cleared, every row shows");
    }

    // Regression (UX review 2026-11): a re-invoiced participant kept showing the old cancelled invoice ("Faktura
    // nevystavena" / "Stornováno") when the list returned the new invoice before the cancelled one.
    [TestCase(true)]
    [TestCase(false)]
    public void ParticipantsTab_ReInvoicedParticipant_ShowsTheActiveInvoiceWhateverTheListOrder(bool activeFirst)
    {
        var appId = Guid.NewGuid();
        var active = CreateInvoice(appId, status: InvoiceStatus.Issued, invoiceNumber: "INV-002");
        var cancelled = CreateInvoice(appId, status: InvoiceStatus.Cancelled, invoiceNumber: "INV-001");
        var invoices = new PaginatedResponseOfCampInvoiceListItemResponse
        {
            Items = activeFirst ? new List<CampInvoiceListItemResponse> { active, cancelled } : new List<CampInvoiceListItemResponse> { cancelled, active },
            TotalCount = 2,
            Page = 1,
            PageSize = 100
        };

        var cut = RenderParticipantsTab(CreateParticipantsResponse(CreateParticipant("Eva", "Malá", status: ApplicationStatus.Approved, applicationId: appId)), invoices);

        Assert.That(InvoiceStatusOf(cut, appId), Is.EqualTo("Vystaveno"));
        Assert.That(cut.Find($"tr[data-application-id='{appId}'] [data-payment-status]").TextContent.Trim(), Is.EqualTo("Faktura neodeslána"));
    }
    // ============================================================
    // TRANSPORT (D-145): column, filter and the overview
    // ============================================================

    private static readonly string BusThereKey = Guid.NewGuid().ToString();
    private static readonly string BusBackKey = Guid.NewGuid().ToString();

    private static ParticipantListItemResponse[] TransportParticipants() =>
    [
        CreateParticipant("Jan", "Novák", transportOutbound: "Autobus z Prahy, 07:30", transportOutboundKey: BusThereKey, transportReturn: "Autobus do Prahy, 16:00", transportReturnKey: BusBackKey),
        CreateParticipant("Eva", "Malá", transportOutbound: "Vlastní doprava", transportOutboundKey: "own", transportReturn: "Vlastní doprava", transportReturnKey: "own"),
        CreateParticipant("Petr", "Dvořák", transportMissing: true),
        CreateParticipant("Iva", "Bez", status: ApplicationStatus.Rejected),
    ];

    private static IEnumerable<string?> RowNames(IRenderedComponent<CampParticipantsTab> cut) => cut.FindAll("tr[data-application-id] [data-row-link]").Select(a => a.TextContent.Trim());

    [Test]
    public void AnEventWithoutOptions_HasNoTransportColumnNorFilter()
    {
        var cut = RenderParticipantsTab(CreateParticipantsResponse(TransportParticipants()));

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-part-transport-filter]"), Is.Empty);
            Assert.That(cut.FindAll("[data-transport-cell]"), Is.Empty);
            Assert.That(cut.Find("thead").TextContent, Does.Not.Contain("Doprava"));
        });
    }

    [Test]
    public void TheTransportColumn_SaysBothWays_OrNotChosen_OrNothing()
    {
        var cut = RenderParticipantsTab(CreateParticipantsResponse(TransportParticipants()), hasTransportOptions: true);

        var cells = cut.FindAll("tr[data-application-id]").ToDictionary(r => r.QuerySelector("[data-row-link]")!.TextContent.Trim(), r => r.QuerySelector("[data-transport-cell]")!);
        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("thead").TextContent, Does.Contain("Doprava"));
            Assert.That(cells["Jan Novák"].QuerySelector("[data-transport-outbound]")!.TextContent, Is.EqualTo("Tam: Autobus z Prahy, 07:30"));
            Assert.That(cells["Jan Novák"].QuerySelector("[data-transport-return]")!.TextContent, Is.EqualTo("Zpět: Autobus do Prahy, 16:00"));
            Assert.That(cells["Eva Malá"].TextContent, Does.Contain("Tam: Vlastní doprava").And.Contain("Zpět: Vlastní doprava"));
            Assert.That(cells["Petr Dvořák"].TextContent.Trim(), Is.EqualTo("Nevybráno"));
            Assert.That(cells["Iva Bez"].TextContent.Trim(), Is.EqualTo("—"), "a rejected application asks for nothing");
        });
    }

    [Test]
    public void TheTransportFilter_OffersMissing_Own_AndTheOptionsSomebodyChose()
    {
        var cut = RenderParticipantsTab(CreateParticipantsResponse(TransportParticipants()), hasTransportOptions: true);

        var options = cut.Find("[data-part-transport-filter]").QuerySelectorAll("option").Select(o => (o.GetAttribute("value"), o.TextContent.Trim())).ToList();

        Assert.That(options, Is.EqualTo(new[]
        {
            ("", "Doprava: Vše"),
            ("missing", "Doprava nevybrána"),
            ("own", "Vlastní doprava"),
            (BusThereKey, "Tam: Autobus z Prahy, 07:30"),
            (BusBackKey, "Zpět: Autobus do Prahy, 16:00"),
        }));
    }

    [TestCase("missing", new[] { "Petr Dvořák" })]
    [TestCase("own", new[] { "Eva Malá" })]
    public void TheTransportFilter_KeepsTheChildrenOfTheSegment(string filter, string[] expected)
    {
        var cut = RenderParticipantsTab(CreateParticipantsResponse(TransportParticipants()), hasTransportOptions: true);

        cut.Find("[data-part-transport-filter]").Change(filter);

        Assert.That(RowNames(cut), Is.EqualTo(expected));
    }

    [Test]
    public void AnOption_KeepsTheChildrenWhoChoseItForEitherDirection()
    {
        var cut = RenderParticipantsTab(CreateParticipantsResponse(TransportParticipants()), hasTransportOptions: true);

        cut.Find("[data-part-transport-filter]").Change(BusBackKey);

        Assert.That(RowNames(cut), Is.EqualTo(new[] { "Jan Novák" }));
    }

    [Test]
    public void TheTransportFilter_IsClearedWithTheOthers_AndSelectAllSelectsTheSegment()
    {
        var cut = RenderParticipantsTab(CreateParticipantsResponse(TransportParticipants()), hasTransportOptions: true);
        cut.Find("[data-part-transport-filter]").Change("missing");

        cut.Find("input[aria-label='Vybrat vše']").Change(true);

        Assert.That(cut.Find("input[aria-label='Vybrat Petr Dvořák']").HasAttribute("checked"), Is.True);
        cut.Find("button[aria-label='Vymazat filtry']").Click();
        Assert.Multiple(() =>
        {
            Assert.That(RowNames(cut).Count(), Is.EqualTo(4));
            Assert.That(cut.Find("[data-part-transport-filter]").GetAttribute("value"), Is.Null.Or.Empty);
        });
    }

    [Test]
    public void TheExportMenu_OffersTheOverview_OnlyForAnEventWithOptions()
    {
        var without = RenderParticipantsTab();
        without.Find("[data-export-dropdown-toggle]").Click();
        Assert.That(without.FindAll("[data-export-transport-button]"), Is.Empty);

        var with = RenderParticipantsTab(hasTransportOptions: true);
        with.Find("[data-export-dropdown-toggle]").Click();
        Assert.That(with.Find("[data-export-transport-button]").TextContent, Does.Contain("Kdo jak přijede (PDF)"));
    }

    [Test]
    public async Task TheOverview_IsDownloadedAsAPdf()
    {
        var cut = RenderParticipantsTab(hasTransportOptions: true);
        cut.Find("[data-export-dropdown-toggle]").Click();

        await cut.Find("[data-export-transport-button]").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());

        Assert.Multiple(() =>
        {
            Assert.That(_fileDownloadService.LastUrl, Is.EqualTo($"api/camps/{TestCampId}/transport-overview/pdf"));
            Assert.That(_fileDownloadService.LastFallbackFileName, Is.EqualTo("kdo-jak-prijede.pdf"));
        });
    }

    // ============================================================
    // FIELDS THE EVENT DOES NOT ASK FOR
    // ============================================================

    private static List<string> Headers(IRenderedComponent<CampParticipantsTab> cut) => cut.FindAll("thead th").Select(h => h.TextContent.Trim()).ToList();

    [Test]
    public void ColumnsOfHiddenFields_AreLeftOut_WhenNoParticipantHasAValue()
    {
        var cut = RenderParticipantsTab(CreateParticipantsResponse(CreateParticipant(age: null), CreateParticipant(age: null)), fields: ApplicationWizardTestData.AllFields(ApplicationFieldMode.Hidden));

        Assert.Multiple(() =>
        {
            Assert.That(Headers(cut), Has.None.Contains("Věk").And.None.Contains("Pohlaví"));
            Assert.That(cut.FindAll("tr[data-application-id]").Select(r => r.Children.Length), Has.All.EqualTo(cut.FindAll("thead th").Count), "the cells stay under their headers");
        });
    }

    [Test]
    public void AColumnOfAHiddenField_Stays_WhileAParticipantHasAValue()
    {
        var cut = RenderParticipantsTab(CreateParticipantsResponse(CreateParticipant(age: 10), CreateParticipant(age: null)), fields: ApplicationWizardTestData.AllFields(ApplicationFieldMode.Hidden));

        Assert.That(Headers(cut), Has.Some.Contains("Věk").And.None.Contains("Pohlaví"));
    }
}
