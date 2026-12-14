using System.Net;
using System.Net.Http.Headers;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Pages.Organizer;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Tests.Components.Organizer.ApplicationDetail;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;
using ApplicationDetailPage = Tabormat.Frontend.Pages.Organizer.ApplicationDetail;

namespace Tabormat.Frontend.Tests.Components.Organizer.ApplicationDetail;

/// <summary>Faktura (ApplicationInvoiceTab): invoice, payment, download, preview, refund.</summary>
[TestFixture]
public class ApplicationInvoiceTabTests : ApplicationDetailTestBase
{
    // ============================================================
    // TAB: INVOICE
    // ============================================================

    [Test]
    public void InvoiceTab_ShowsInvoiceInfo()
    {
        _apiClient.ApplicationsResult = CreateApplication(a =>
        {
            a.Invoice = new ApplicationDetailInvoiceSummary
            {
                Id = Guid.NewGuid(),
                InvoiceNumber = "INV-2025-001",
                Amount = 5000m,
                Currency = "CZK",
                Status = InvoiceStatus.Issued,
                DueDate = new DateTime(2025, 7, 1)
            };
        });
        var cut = Render();

        var tabButtons = cut.FindAll("button");
        tabButtons.First(b => b.TextContent.Contains("Faktura")).Click();

        Assert.That(cut.Markup, Does.Contain("INV-2025-001"));
        Assert.That(cut.Markup, Does.Contain("5"));
        Assert.That(cut.Markup, Does.Contain("Kč"));
        Assert.That(cut.Markup, Does.Not.Contain("CZK"));
        Assert.That(cut.Markup, Does.Contain("01.07.2025"));
    }

    // Regression: the invoice tab printed the raw enum ("Issued") as the invoice state.
    [Test]
    public void InvoiceTab_ShowsInvoiceAndPaymentStateInCzech()
    {
        _apiClient.ApplicationsResult = CreateApplication(a =>
        {
            PaidInvoice(a, Guid.NewGuid());
            a.Invoice!.Status = InvoiceStatus.Issued;
        });
        var cut = Render();

        cut.FindAll("button").First(b => b.TextContent.Contains("Faktura")).Click();

        var invoiceState = cut.Find("[data-invoice-status]").TextContent;
        Assert.That(invoiceState, Does.Contain("Vystaveno"));
        Assert.That(invoiceState, Does.Not.Contain("Issued"));
        var paymentState = cut.Find("[data-payment-status]").TextContent;
        Assert.That(paymentState, Does.Contain("Uhrazeno"));
        Assert.That(paymentState, Does.Not.Contain("Paid"));
    }

    [TestCase(InvoiceStatus.Sent)]
    [TestCase(InvoiceStatus.Cancelled)]
    public void InvoiceTab_UnpaidInvoice_HasNoRefundAction(InvoiceStatus status)
    {
        _apiClient.ApplicationsResult = CreateApplication(a =>
        {
            PaidInvoice(a, Guid.NewGuid());
            a.Invoice!.Status = status;
            a.Payment = null;
        });
        var cut = Render();

        cut.FindAll("button").First(b => b.TextContent.Contains("Faktura")).Click();

        Assert.That(cut.FindAll("[data-refund-payment]"), Is.Empty);
    }

    // D-053: a partially paid invoice says what is paid and what is still due, lists its payments and offers the refund
    // of a payment (the dialog asks which one when there are more).
    [Test]
    public void InvoiceTab_PartiallyPaid_ShowsPaidTheRestThePaymentsAndRefund()
    {
        var invoiceId = Guid.NewGuid();
        var advance = Guid.NewGuid();
        var instalment = Guid.NewGuid();
        _apiClient.ApplicationsResult = CreateApplication(a =>
        {
            PaidInvoice(a, invoiceId);
            a.Invoice!.Status = InvoiceStatus.PartiallyPaid;
            a.Invoice.PaidAmount = 3000m;
            a.Invoice.AmountDue = 2000m;
            a.Invoice.Payments =
            [
                new InvoicePaymentResponse
                {
                    Id = advance, Amount = 1000m, Currency = "CZK", Status = PaymentStatus.Paid,
                    PaidAt = new DateTime(2025, 6, 10, 10, 0, 0, DateTimeKind.Utc), CreatedAt = new DateTime(2025, 6, 10, 10, 0, 0, DateTimeKind.Utc)
                },
                new InvoicePaymentResponse
                {
                    Id = instalment, Amount = 2000m, Currency = "CZK", Status = PaymentStatus.Paid,
                    PaidAt = new DateTime(2025, 6, 20, 10, 0, 0, DateTimeKind.Utc), CreatedAt = new DateTime(2025, 6, 20, 10, 0, 0, DateTimeKind.Utc)
                }
            ];
        });
        var cut = Render();
        cut.FindAll("button").First(b => b.TextContent.Contains("Faktura")).Click();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-invoice-status]").TextContent, Does.Contain("Částečně uhrazeno"));
            Assert.That(cut.Find("[data-invoice-paid]").TextContent.Replace('\u00a0', ' '), Does.Contain("Uhrazeno").And.Contain("3 000,00 Kč"));
            Assert.That(cut.Find("[data-invoice-remaining]").TextContent.Replace('\u00a0', ' '), Does.Contain("Zbývá uhradit").And.Contain("2 000,00 Kč"));
            var payments = cut.FindAll("[data-invoice-payment]").Select(p => p.TextContent.Replace('\u00a0', ' ')).ToList();
            Assert.That(payments, Has.Count.EqualTo(2));
            Assert.That(payments[0], Does.Contain("10.06.2025").And.Contain("1 000,00 Kč").And.Contain("Uhrazeno"));
        });

        cut.Find("[data-refund-payment]").Click();
        Assert.That(cut.Find("[data-refund-summary]").TextContent.Trim(), Is.EqualTo("Faktura INV-2025-002: zaznamená se vrácení vybrané platby."));
        Assert.That(cut.Find("[data-refund-notice]").TextContent, Does.Contain("a faktura bude částečně uhrazená."));
        cut.Find($"[data-refund-payment-option='{advance}']").Change(true);
        cut.Find("[data-refund-confirm]").Click();

        cut.WaitForAssertion(() => Assert.That(_apiClient.LastRefundRequest?.PaymentId, Is.EqualTo(advance)));
    }

    // Regression: a refund existed only as POST api/invoices/{id}/refund; the application detail offered no way to
    // record one for a paid invoice.
    [Test]
    public void InvoiceTab_RefundPaidInvoice_RefundsAndReloadsApplication()
    {
        var invoiceId = Guid.NewGuid();
        _apiClient.ApplicationsResult = CreateApplication(a => PaidInvoice(a, invoiceId));
        var cut = Render();
        cut.FindAll("button").First(b => b.TextContent.Contains("Faktura")).Click();

        cut.Find("[data-refund-payment]").Click();
        var amount = 5000m.ToString("N2");
        Assert.That(cut.Find("[data-refund-summary]").TextContent.Trim(),
            Is.EqualTo($"Faktura INV-2025-002: zaznamená se vrácení celé uhrazené částky {amount}\u00A0Kč."));
        // After the refund the API reports the invoice as Sent again and the payment as Refunded.
        _apiClient.ApplicationsResult = CreateApplication(a =>
        {
            PaidInvoice(a, invoiceId);
            a.Invoice!.Status = InvoiceStatus.Sent;
            a.Payment!.Status = PaymentStatus.Refunded;
        });
        cut.Find("[data-refund-dialog] textarea").Input("Storno účasti.");
        cut.Find("[data-refund-confirm]").Click();

        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[data-refund-payment]"), Is.Empty));
        Assert.Multiple(() =>
        {
            Assert.That(_apiClient.LastRefundInvoiceId, Is.EqualTo(invoiceId));
            Assert.That(_apiClient.LastRefundRequest!.RefundReason, Is.EqualTo("Storno účasti."));
            Assert.That(_notificationService.LastSuccessMessage, Is.EqualTo("Vrácení platby bylo zaznamenáno."));
            Assert.That(_apiClient.ApplicationsCallCount, Is.EqualTo(2), "the application is reloaded after the refund");
            Assert.That(cut.Find("[data-payment-status]").TextContent, Does.Contain("Vráceno"));
        });
    }

    [Test]
    public void InvoiceTab_ShowsPaymentInfo()
    {
        _apiClient.ApplicationsResult = CreateApplication(a =>
        {
            a.Invoice = new ApplicationDetailInvoiceSummary
            {
                Id = Guid.NewGuid(),
                InvoiceNumber = "INV-2025-002",
                Amount = 5000m,
                Currency = "CZK",
                Status = InvoiceStatus.Paid,
                DueDate = new DateTime(2025, 7, 1)
            };
            a.Payment = new ApplicationDetailPaymentSummary
            {
                Status = PaymentStatus.Paid,
                PaidAt = new DateTime(2025, 6, 20)
            };
        });
        var cut = Render();

        var tabButtons = cut.FindAll("button");
        tabButtons.First(b => b.TextContent.Contains("Faktura")).Click();

        Assert.That(cut.Markup, Does.Contain("Platba"));
        Assert.That(cut.Markup, Does.Contain("20.06.2025"));
    }

    [Test]
    public void InvoiceTab_ShowsEmptyState_WhenNoInvoice()
    {
        var cut = Render();

        var tabButtons = cut.FindAll("button");
        tabButtons.First(b => b.TextContent.Contains("Faktura")).Click();

        Assert.That(cut.Markup, Does.Contain("Žádná faktura"));
    }

    [TestCase(ApplicationStatus.Approved, true)]
    [TestCase(ApplicationStatus.New, false)]
    public void InvoiceTab_WithoutInvoice_LinksToTheCampInvoicesTabOnlyWhenApproved(ApplicationStatus status, bool linked)
    {
        _apiClient.ApplicationsResult = CreateApplication(a => a.Status = status);
        var cut = Render();

        cut.FindAll("button").First(b => b.TextContent.Contains("Faktura")).Click();

        var links = cut.FindAll($"a[href='/organizer/camps/{TestCampId}?tab=invoices']");
        Assert.That(links, Has.Count.EqualTo(linked ? 1 : 0));
    }

    // The lists across camps open this tab for an unpaid invoice; the payment is recorded in the camp's invoices, so an
    // invoice with something due points there (UX review w2d), a paid or cancelled one does not.
    [TestCase(InvoiceStatus.Issued, 5000, true)]
    [TestCase(InvoiceStatus.PartiallyPaid, 2000, true)]
    [TestCase(InvoiceStatus.Overdue, 5000, true)]
    [TestCase(InvoiceStatus.Paid, 0, false)]
    [TestCase(InvoiceStatus.Cancelled, 5000, false)]
    public void InvoiceTab_InvoiceWithSomethingDue_PointsToTheCampInvoicesToRecordThePayment(InvoiceStatus status, decimal amountDue, bool pointed)
    {
        _apiClient.ApplicationsResult = CreateApplication(a =>
        {
            a.Status = ApplicationStatus.Approved;
            a.Invoice = new ApplicationDetailInvoiceSummary
            {
                Id = Guid.NewGuid(),
                InvoiceNumber = "INV-2025-011",
                Amount = 5000m,
                AmountDue = amountDue,
                PaidAmount = 5000m - amountDue,
                Currency = "CZK",
                Status = status,
                DueDate = new DateTime(2025, 7, 1)
            };
        });
        var cut = Render();

        cut.FindAll("button").First(b => b.TextContent.Contains("Faktura")).Click();

        var links = cut.FindAll("[data-record-payment-link]");
        Assert.That(links, Has.Count.EqualTo(pointed ? 1 : 0));
        if (pointed)
        {
            Assert.That(links[0].GetAttribute("href"), Is.EqualTo($"/organizer/camps/{TestCampId}?tab=invoices"));
        }
    }

    [Test]
    public void InvoiceTab_ShowsDownloadButton_WhenInvoiceExists()
    {
        _apiClient.ApplicationsResult = CreateApplication(a =>
        {
            a.Invoice = new ApplicationDetailInvoiceSummary
            {
                Id = Guid.NewGuid(),
                InvoiceNumber = "INV-2025-010",
                Amount = 5000m,
                Currency = "CZK",
                Status = InvoiceStatus.Issued,
                DueDate = new DateTime(2025, 7, 1)
            };
        });
        var cut = Render();

        var tabButtons = cut.FindAll("button");
        tabButtons.First(b => b.TextContent.Contains("Faktura")).Click();

        var downloadBtn = cut.Find("[data-download-invoice]");
        Assert.That(downloadBtn.TextContent, Does.Contain("Stáhnout fakturu"));
    }

    [Test]
    public void InvoiceTab_ShowsPreviewButton_WhenInvoiceExists()
    {
        _apiClient.ApplicationsResult = CreateApplication(a =>
        {
            a.Invoice = new ApplicationDetailInvoiceSummary
            {
                Id = Guid.NewGuid(),
                InvoiceNumber = "INV-2025-010",
                Amount = 5000m,
                Currency = "CZK",
                Status = InvoiceStatus.Issued,
                DueDate = new DateTime(2025, 7, 1)
            };
        });
        var cut = Render();

        var tabButtons = cut.FindAll("button");
        tabButtons.First(b => b.TextContent.Contains("Faktura")).Click();

        var previewBtn = cut.Find("[data-preview-invoice]");
        Assert.That(previewBtn.TextContent, Does.Contain("Náhled faktury"));
    }

    [Test]
    public void InvoiceTab_NoDownloadButton_WhenNoInvoice()
    {
        var cut = Render();

        var tabButtons = cut.FindAll("button");
        tabButtons.First(b => b.TextContent.Contains("Faktura")).Click();

        var downloadBtns = cut.FindAll("[data-download-invoice]");
        Assert.That(downloadBtns, Has.Count.EqualTo(0));
    }

    [Test]
    public async Task InvoiceTab_DownloadButton_CallsFileDownloadService()
    {
        var invoiceId = Guid.NewGuid();
        _apiClient.ApplicationsResult = CreateApplication(a =>
        {
            a.Invoice = new ApplicationDetailInvoiceSummary
            {
                Id = invoiceId,
                InvoiceNumber = "INV-2025-011",
                Amount = 5000m,
                Currency = "CZK",
                Status = InvoiceStatus.Issued,
                DueDate = new DateTime(2025, 7, 1)
            };
        });
        var cut = Render();

        var tabButtons = cut.FindAll("button");
        tabButtons.First(b => b.TextContent.Contains("Faktura")).Click();

        cut.Find("[data-download-invoice]").Click();

        cut.WaitForAssertion(() =>
        {
            Assert.That(_fileDownloadService.LastUrl, Is.EqualTo($"api/Invoices/{invoiceId}/file"));
            Assert.That(_fileDownloadService.LastFallbackFileName, Is.EqualTo("faktura-INV-2025-011.pdf"));
        });
    }

    [Test]
    public async Task InvoiceTab_DownloadButton_ShowsError_OnFailure()
    {
        _apiClient.ApplicationsResult = CreateApplication(a =>
        {
            a.Invoice = new ApplicationDetailInvoiceSummary
            {
                Id = Guid.NewGuid(),
                InvoiceNumber = "INV-2025-012",
                Amount = 5000m,
                Currency = "CZK",
                Status = InvoiceStatus.Issued,
                DueDate = new DateTime(2025, 7, 1)
            };
        });
        _fileDownloadService.ShouldThrow = new Exception("Network error");
        var cut = Render();

        var tabButtons = cut.FindAll("button");
        tabButtons.First(b => b.TextContent.Contains("Faktura")).Click();

        cut.Find("[data-download-invoice]").Click();

        cut.WaitForAssertion(() =>
        {
            Assert.That(_notificationService.LastErrorMessage, Does.Contain("Nastala neočekávaná chyba. Zkuste to prosím znovu."));
        });
    }

    [Test]
    public async Task InvoiceTab_PreviewButton_ShowsIframe()
    {
        var invoiceId = Guid.NewGuid();
        _httpHandler.RespondBytes(new byte[] { 0x25, 0x50, 0x44, 0x46 }, "application/pdf"); // %PDF
        _apiClient.ApplicationsResult = CreateApplication(a =>
        {
            a.Invoice = new ApplicationDetailInvoiceSummary
            {
                Id = invoiceId,
                InvoiceNumber = "INV-2025-013",
                Amount = 5000m,
                Currency = "CZK",
                Status = InvoiceStatus.Issued,
                DueDate = new DateTime(2025, 7, 1)
            };
        });
        var cut = Render();

        var tabButtons = cut.FindAll("button");
        tabButtons.First(b => b.TextContent.Contains("Faktura")).Click();

        cut.Find("[data-preview-invoice]").Click();

        cut.WaitForAssertion(() =>
        {
            var preview = cut.Find("[data-invoice-preview] iframe");
            Assert.That(preview.GetAttribute("src"), Does.StartWith("data:application/pdf;base64,"));
            Assert.That(preview.GetAttribute("title"), Is.EqualTo("Náhled faktury"));
        });
    }

    [Test]
    public async Task InvoiceTab_PreviewButton_CallsCorrectApiUrl()
    {
        var invoiceId = Guid.NewGuid();
        _apiClient.ApplicationsResult = CreateApplication(a =>
        {
            a.Invoice = new ApplicationDetailInvoiceSummary
            {
                Id = invoiceId,
                InvoiceNumber = "INV-2025-014",
                Amount = 5000m,
                Currency = "CZK",
                Status = InvoiceStatus.Issued,
                DueDate = new DateTime(2025, 7, 1)
            };
        });
        var cut = Render();

        var tabButtons = cut.FindAll("button");
        tabButtons.First(b => b.TextContent.Contains("Faktura")).Click();

        cut.Find("[data-preview-invoice]").Click();

        cut.WaitForAssertion(() =>
        {
            Assert.That(_httpHandler.Requests.Last().Uri!.ToString(), Does.Contain($"api/Invoices/{invoiceId}/file"));
        });
    }

    [Test]
    public async Task InvoiceTab_PreviewButton_ShowsError_OnFailure()
    {
        _httpHandler.Respond(HttpStatusCode.NotFound);
        _apiClient.ApplicationsResult = CreateApplication(a =>
        {
            a.Invoice = new ApplicationDetailInvoiceSummary
            {
                Id = Guid.NewGuid(),
                InvoiceNumber = "INV-2025-015",
                Amount = 5000m,
                Currency = "CZK",
                Status = InvoiceStatus.Issued,
                DueDate = new DateTime(2025, 7, 1)
            };
        });
        var cut = Render();

        var tabButtons = cut.FindAll("button");
        tabButtons.First(b => b.TextContent.Contains("Faktura")).Click();

        cut.Find("[data-preview-invoice]").Click();

        cut.WaitForAssertion(() =>
        {
            Assert.That(_notificationService.LastErrorMessage, Does.Contain("Nepodařilo se načíst náhled faktury"));
        });
    }
}
