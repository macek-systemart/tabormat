using Bunit;
using NUnit.Framework;
using Tabormat.Frontend.Pages.Organizer;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.Pages.Organizer.Overview;

/// <summary>/organizer/invoices (B-032): unpaid invoices across camps, opening the application's Faktura tab.</summary>
[TestFixture]
public class UnpaidInvoiceListTests : OverviewListTestBase
{
    private static readonly Guid ApplicationId = Guid.NewGuid();
    private static readonly Guid InvoiceId = Guid.NewGuid();

    private IRenderedComponent<UnpaidInvoiceList> Render(string query = "") => RenderAt<UnpaidInvoiceList>("/organizer/invoices" + query);

    private static OrganizerUnpaidInvoiceListItemResponse Overdue() => new()
    {
        InvoiceId = InvoiceId, InvoiceNumber = "20260007", ApplicationId = ApplicationId, CampId = AutumnCampId,
        CampName = "Podzimní soustředění", ChildFirstName = "Bára", ChildLastName = "Testová", Amount = 4500.50m,
        Currency = "CZK", DueDate = new DateTime(2026, 6, 15, 0, 0, 0, DateTimeKind.Utc), Status = InvoiceStatus.Overdue,
    };

    [Test]
    public void Default_AsksForAllCamps_EarliestDueFirst()
    {
        Render();

        Assert.That(_api.InvoiceRequests.Single(), Is.EqualTo(new ListRequest(OrganizerId, null, null, 1, 50, null)));
    }

    [Test]
    public void QueryString_IsTheFilter()
    {
        Render($"?campId={AutumnCampId}&sort=dueDate_desc");

        Assert.That(_api.InvoiceRequests.Single(), Is.EqualTo(new ListRequest(OrganizerId, null, AutumnCampId, 1, 50, "dueDate_desc")));
    }

    [Test]
    public void Rows_ShowInvoiceAmountDueDateAndStatus_AndLinkToTheApplicationAndTheCampsInvoices()
    {
        _api.Invoices = [Overdue()];

        var cut = Render();

        var row = cut.Find($"tr[data-invoice-id='{InvoiceId}']");
        Assert.Multiple(() =>
        {
            Assert.That(row.QuerySelector("[data-row-link]")!.GetAttribute("href"),
                Is.EqualTo($"/organizer/camps/{AutumnCampId}/participants/{ApplicationId}?tab=invoice"));
            Assert.That(row.QuerySelector("[data-row-link]")!.TextContent, Is.EqualTo("Bára Testová"));
            Assert.That(row.QuerySelector("[data-row-invoice-number]")!.TextContent, Is.EqualTo("20260007"));
            Assert.That(row.QuerySelector("[data-row-amount]")!.TextContent, Is.EqualTo(Tabormat.Frontend.Services.Money.FormatExact(4500.50m, "CZK")));
            Assert.That(row.QuerySelectorAll("[data-row-remaining]"), Is.Empty, "nothing paid yet");
            Assert.That(row.TextContent, Does.Contain("15.06.2026"));
            Assert.That(row.TextContent, Does.Contain("Po splatnosti"));
            Assert.That(row.QuerySelector("[data-row-camp-invoices]")!.GetAttribute("href"), Is.EqualTo($"/organizer/camps/{AutumnCampId}?tab=invoices"));
        });
    }

    // A phone hides the Stav column: the status (overdue above all) goes under the child's name, with the camp's invoices.
    [Test]
    public void Rows_OnNarrowScreens_KeepTheStatusAndTheCampsInvoicesInTheFirstCell()
    {
        _api.Invoices = [Overdue()];

        var cut = Render();

        var firstCell = cut.Find($"tr[data-invoice-id='{InvoiceId}'] td");
        Assert.Multiple(() =>
        {
            Assert.That(firstCell.QuerySelector("[data-row-status-narrow]")!.TextContent, Does.Contain("Po splatnosti"));
            Assert.That(firstCell.QuerySelector("[data-row-camp-invoices]")!.GetAttribute("href"), Is.EqualTo($"/organizer/camps/{AutumnCampId}?tab=invoices"));
            Assert.That(firstCell.TextContent, Does.Contain("splatnost 15.06.2026"));
        });
    }

    // D-053: a partially paid invoice stays in the list and says what is still due.
    [Test]
    public void PartiallyPaid_ShowsWhatIsStillDue()
    {
        var invoice = Overdue();
        invoice.Status = InvoiceStatus.PartiallyPaid;
        invoice.PaidAmount = 1500m;
        invoice.AmountDue = 3000.50m;
        _api.Invoices = [invoice];

        var cut = Render();

        var row = cut.Find($"tr[data-invoice-id='{InvoiceId}']");
        Assert.That(row.QuerySelector("[data-row-remaining]")!.TextContent.Trim(),
            Is.EqualTo($"zbývá {Tabormat.Frontend.Services.Money.FormatExact(3000.50m, "CZK")}"));
        Assert.That(row.TextContent, Does.Contain("Částečně uhrazeno"));
    }

    [Test]
    public void Heading_AndEmptyState()
    {
        var cut = Render($"?campId={SummerCampId}");

        Assert.That(cut.Find("h1").TextContent, Is.EqualTo("Neuhrazené faktury"));
        Assert.That(cut.FindAll("nav"), Is.Empty, "the trail is in the shell's header");
        Assert.That(cut.Find("[data-overview-empty]").TextContent, Does.Contain("U tohoto tábora rodiče nic nedluží."));
    }
}
