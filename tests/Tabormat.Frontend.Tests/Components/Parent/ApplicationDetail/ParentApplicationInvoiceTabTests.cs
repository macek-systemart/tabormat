using System.Net;
using System.Net.Http.Headers;
using Bunit;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Pages.Parent;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Tests.Components.Parent.ApplicationDetail;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;
using ApplicationDetailPage = Tabormat.Frontend.Pages.Parent.ApplicationDetail;

namespace Tabormat.Frontend.Tests.Components.Parent.ApplicationDetail;

/// <summary>Faktura a platby (ParentApplicationInvoiceTab, InvoicePaymentInstructions): download and the QR code.</summary>
[TestFixture]
public class ParentApplicationInvoiceTabTests : ParentApplicationDetailTestBase
{
    [Test]
    public void InvoiceTab_ShowsDownloadButton()
    {
        var cut = Render();

        cut.FindAll("button[role='tab']").First(tab => tab.TextContent.Contains("Faktura a platby")).Click();

        cut.WaitForAssertion(() =>
        {
            var button = cut.Find("[data-download-invoice]");
            Assert.That(button.TagName, Is.EqualTo("BUTTON").IgnoreCase);
            Assert.That(button.TextContent, Does.Contain("Stáhnout fakturu"));
            Assert.That(cut.Markup, Does.Contain("Faktura a platby"));
            Assert.That(cut.Markup.Replace("\u00a0", " "), Does.Contain("4 500"));
        });
    }

    [Test]
    public async Task InvoiceTab_DownloadButton_CallsFileDownloadService()
    {
        var cut = Render();

        cut.FindAll("button[role='tab']").First(tab => tab.TextContent.Contains("Faktura a platby")).Click();

        cut.WaitForAssertion(() => cut.Find("[data-download-invoice]"));

        await cut.Find("[data-download-invoice]").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());

        cut.WaitForAssertion(() =>
        {
            Assert.That(_fileDownloadService.LastUrl, Is.EqualTo($"api/Invoices/{TestInvoiceId}/file"));
            Assert.That(_fileDownloadService.LastFallbackFileName, Is.EqualTo("faktura-2026-001.pdf"));
        });
    }

    [Test]
    public async Task InvoiceTab_DownloadButton_ShowsErrorOnFailure()
    {
        _fileDownloadService.ShouldThrow = new HttpRequestException("Connection refused");
        var cut = Render();

        cut.FindAll("button[role='tab']").First(tab => tab.TextContent.Contains("Faktura a platby")).Click();

        cut.WaitForAssertion(() => cut.Find("[data-download-invoice]"));

        await cut.Find("[data-download-invoice]").ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());

        cut.WaitForAssertion(() =>
        {
            Assert.That(_notificationService.LastErrorMessage, Is.EqualTo("Nepodařilo se připojit k serveru."));
        });
    }

    // === QR Code Tests ===

    [Test]
    public void InvoiceTab_ShowsQrCode_WhenGeneratedAndSent()
    {
        _apiClient.InvoiceDetailResult = new InvoiceDetailResponse
        {
            Id = TestInvoiceId,
            ApplicationId = TestApplicationId,
            InvoiceNumber = "2026-001",
            Amount = 4500,
            Currency = "CZK",
            DueDate = new DateTime(2026, 3, 1),
            Status = InvoiceStatus.Sent,
            IsGenerated = true,
            VariableSymbol = "123456",
            AmountDue = 4500,
            PaymentInstructions = QrInstructions()
        };

        var cut = Render();
        cut.FindAll("button[role='tab']").First(tab => tab.TextContent.Contains("Faktura a platby")).Click();

        cut.WaitForAssertion(() =>
        {
            var qrSection = cut.Find("[data-qr-code]");
            Assert.That(qrSection.InnerHtml, Does.Contain("Naskenujte QR kód pro platbu"));
            Assert.That(qrSection.InnerHtml, Does.Contain("data:image/png;base64,"));
        });
    }

    [Test]
    public void InvoiceTab_ShowsQrCode_WhenGeneratedAndOverdue()
    {
        _apiClient.ApplicationResult = CreateApplication();
        _apiClient.ApplicationResult.Invoice!.Status = InvoiceStatus.Overdue;
        _apiClient.InvoiceDetailResult = new InvoiceDetailResponse
        {
            Id = TestInvoiceId,
            ApplicationId = TestApplicationId,
            InvoiceNumber = "2026-001",
            Amount = 4500,
            Currency = "CZK",
            DueDate = new DateTime(2026, 3, 1),
            Status = InvoiceStatus.Overdue,
            IsGenerated = true,
            VariableSymbol = "123456",
            AmountDue = 4500,
            PaymentInstructions = QrInstructions()
        };

        var cut = Render();
        cut.FindAll("button[role='tab']").First(tab => tab.TextContent.Contains("Faktura a platby")).Click();

        cut.WaitForAssertion(() =>
        {
            var qrSection = cut.Find("[data-qr-code]");
            Assert.That(qrSection.InnerHtml, Does.Contain("Naskenujte QR kód pro platbu"));
        });
    }

    [Test]
    public void InvoiceTab_HidesQrCode_WhenNotGenerated()
    {
        _apiClient.InvoiceDetailResult = new InvoiceDetailResponse
        {
            Id = TestInvoiceId,
            ApplicationId = TestApplicationId,
            InvoiceNumber = "2026-001",
            Amount = 4500,
            Currency = "CZK",
            DueDate = new DateTime(2026, 3, 1),
            Status = InvoiceStatus.Sent,
            IsGenerated = false,
            VariableSymbol = "123456"
        };

        var cut = Render();
        cut.FindAll("button[role='tab']").First(tab => tab.TextContent.Contains("Faktura a platby")).Click();

        cut.WaitForAssertion(() =>
        {
            cut.Find("[data-download-invoice]");
            Assert.That(cut.FindAll("[data-qr-code]").Count, Is.EqualTo(0));
        });
    }

    [Test]
    public void InvoiceTab_HidesQrCode_WhenStatusIsPaid()
    {
        _apiClient.InvoiceDetailResult = new InvoiceDetailResponse
        {
            Id = TestInvoiceId,
            ApplicationId = TestApplicationId,
            InvoiceNumber = "2026-001",
            Amount = 4500,
            Currency = "CZK",
            DueDate = new DateTime(2026, 3, 1),
            Status = InvoiceStatus.Paid,
            IsGenerated = true,
            VariableSymbol = "123456",
            PaidAt = new DateTime(2026, 2, 20)
        };

        var cut = Render();
        cut.FindAll("button[role='tab']").First(tab => tab.TextContent.Contains("Faktura a platby")).Click();

        cut.WaitForAssertion(() =>
        {
            cut.Find("[data-download-invoice]");
            Assert.That(cut.FindAll("[data-qr-code]").Count, Is.EqualTo(0));
        });
    }

    [Test]
    public void InvoiceTab_HidesQrCode_WhenQrEndpointFails()
    {
        _httpHandler.Respond(HttpStatusCode.BadRequest);
        _apiClient.InvoiceDetailResult = new InvoiceDetailResponse
        {
            Id = TestInvoiceId,
            ApplicationId = TestApplicationId,
            InvoiceNumber = "2026-001",
            Amount = 4500,
            Currency = "CZK",
            DueDate = new DateTime(2026, 3, 1),
            Status = InvoiceStatus.Sent,
            IsGenerated = true,
            VariableSymbol = "123456",
            AmountDue = 4500,
            PaymentInstructions = QrInstructions()
        };

        var cut = Render();
        cut.FindAll("button[role='tab']").First(tab => tab.TextContent.Contains("Faktura a platby")).Click();

        cut.WaitForAssertion(() =>
        {
            cut.Find("[data-download-invoice]");
            Assert.That(cut.FindAll("[data-qr-code]").Count, Is.EqualTo(0));
            // Regression: the failure was silent; the parent pays by the details shown (and in the PDF).
            Assert.That(cut.Find("[data-qr-unavailable]").TextContent, Does.Contain("QR kód pro platbu se nepodařilo načíst"));
        });
    }

    [Test]
    public void InvoiceTab_NoQrCode_WhenNoInvoice()
    {
        _apiClient.ApplicationResult = CreateApplication(withInvoice: false);

        var cut = Render();
        cut.FindAll("button[role='tab']").First(tab => tab.TextContent.Contains("Faktura a platby")).Click();

        cut.WaitForAssertion(() =>
        {
            Assert.That(cut.Markup, Does.Contain("Faktura zatím není vystavena"));
            Assert.That(cut.FindAll("[data-qr-code]").Count, Is.EqualTo(0));
        });
    }

    // D-052: a free event has no invoice to wait for; the tab says why instead of "not issued yet".
    [Test]
    public void InvoiceTab_FreeEvent_SaysItIsFreeInsteadOfWaitingForAnInvoice()
    {
        _apiClient.ApplicationResult = CreateApplication(status: ApplicationStatus.Approved, withInvoice: false);
        _apiClient.CampResult.Price = 0;
        _apiClient.CampResult.EventType = EventType.Other;

        var cut = Render();
        cut.FindAll("button[role='tab']").First(tab => tab.TextContent.Contains("Faktura a platby")).Click();

        cut.WaitForAssertion(() =>
        {
            var note = cut.Find("[data-free-event-invoice]");
            Assert.That(note.TextContent, Does.Contain("Akce je zdarma"));
            Assert.That(note.TextContent, Does.Contain("Nic neplatíte, faktura se proto nevystavuje."));
            Assert.That(cut.Markup, Does.Not.Contain("Faktura zatím není vystavena"));
        });
    }

    // === "Jak zaplatit" and partial payments (B-022, D-053, B-080) ===

    private static InvoicePaymentInstructionsResponse QrInstructions(bool qrAvailable = true) => new()
    {
        BankAccount = "19-2000145399/0800",
        Iban = "CZ6508000000192000145399",
        QrAvailable = qrAvailable
    };

    /// <summary>An approved application whose invoice of 4 500 Kč has an advance of 1 500 Kč (and a refunded payment).</summary>
    private void ArrangePartiallyPaid(bool qrAvailable = true)
    {
        _apiClient.ApplicationResult = CreateApplication(status: ApplicationStatus.Approved);
        var invoice = _apiClient.ApplicationResult.Invoice!;
        invoice.Status = InvoiceStatus.PartiallyPaid;
        invoice.PaidAmount = 1500;
        invoice.AmountDue = 3000;
        invoice.Payments =
        [
            new InvoicePaymentResponse
            {
                Id = Guid.NewGuid(), Amount = 700, Currency = "CZK", Status = PaymentStatus.Refunded,
                PaidAt = new DateTime(2026, 2, 12, 9, 0, 0, DateTimeKind.Utc), RefundedAt = new DateTime(2026, 2, 13, 9, 0, 0, DateTimeKind.Utc),
                CreatedAt = new DateTime(2026, 2, 12, 9, 0, 0, DateTimeKind.Utc)
            },
            new InvoicePaymentResponse
            {
                Id = Guid.NewGuid(), Amount = 1500, Currency = "CZK", Status = PaymentStatus.Paid,
                PaidAt = new DateTime(2026, 2, 15, 9, 0, 0, DateTimeKind.Utc), CreatedAt = new DateTime(2026, 2, 15, 9, 0, 0, DateTimeKind.Utc)
            }
        ];
        _apiClient.InvoiceDetailResult = CreateInvoiceDetail();
        _apiClient.InvoiceDetailResult.Status = InvoiceStatus.PartiallyPaid;
        _apiClient.InvoiceDetailResult.IsGenerated = true;
        _apiClient.InvoiceDetailResult.PaidAmount = 1500;
        _apiClient.InvoiceDetailResult.AmountDue = 3000;
        _apiClient.InvoiceDetailResult.PaymentInstructions = QrInstructions(qrAvailable);
    }

    private IRenderedComponent<ApplicationDetailPage> RenderInvoiceTab()
    {
        var cut = Render();
        cut.FindAll("button[role='tab']").First(tab => tab.TextContent.Contains("Faktura a platby")).Click();
        return cut;
    }

    private static string Text(IRenderedComponent<ApplicationDetailPage> cut, string selector) =>
        cut.Find(selector).TextContent.Replace('\u00a0', ' ').Trim();

    [Test]
    public void HowToPay_PartiallyPaid_ShowsAccountVariableSymbolTheRestDueDateAndQr()
    {
        ArrangePartiallyPaid();

        var cut = RenderInvoiceTab();

        cut.WaitForAssertion(() =>
        {
            var block = cut.Find("[data-how-to-pay]");
            Assert.That(block.QuerySelector("h3")!.TextContent, Is.EqualTo("Jak zaplatit"));
            Assert.That(Text(cut, "[data-pay-account]"), Is.EqualTo("19-2000145399/0800"));
            Assert.That(Text(cut, "[data-pay-iban]"), Is.EqualTo("CZ6508000000192000145399"));
            Assert.That(Text(cut, "[data-pay-variable-symbol]"), Is.EqualTo("123456"));
            Assert.That(Text(cut, "[data-pay-amount]"), Is.EqualTo("3 000,00 Kč"), "the rest, not the invoice amount");
            Assert.That(Text(cut, "[data-pay-due-date]"), Is.EqualTo("01.03.2026"));
            Assert.That(block.QuerySelector("[data-qr-code] img"), Is.Not.Null);
            Assert.That(_httpHandler.Requests.Last().Uri!.ToString(), Does.Contain($"api/Invoices/{TestInvoiceId}/qr"));
        });
    }

    // B-203: the IBAN reads in groups of four; the text itself (and what gets copied) stays without spaces.
    [Test]
    public void HowToPay_Iban_IsShownInGroupsOfFour()
    {
        ArrangePartiallyPaid();

        var cut = RenderInvoiceTab();

        cut.WaitForAssertion(() =>
        {
            var groups = cut.FindAll("[data-pay-iban] > span").Select(g => g.TextContent).ToList();
            Assert.That(groups, Is.EqualTo(new[] { "CZ65", "0800", "0000", "1920", "0014", "5399" }));
            Assert.That(cut.Find("[data-pay-iban]").TextContent, Is.EqualTo("CZ6508000000192000145399"));
        });
    }

    // UX review w2e: „Platební údaje“ in the header opens this tab, so how to pay comes first, before the invoice details.
    [Test]
    public void HowToPay_ComesBeforeTheInvoiceDetails()
    {
        ArrangePartiallyPaid();

        var cut = RenderInvoiceTab();

        cut.WaitForAssertion(() =>
        {
            var markup = cut.Find("[data-tab-content='invoice']").InnerHtml;
            var howToPay = markup.IndexOf("data-how-to-pay", StringComparison.Ordinal);
            Assert.That(howToPay, Is.GreaterThan(-1));
            Assert.That(howToPay, Is.LessThan(markup.IndexOf("Číslo faktury", StringComparison.Ordinal)));
            Assert.That(howToPay, Is.LessThan(markup.IndexOf("data-download-invoice", StringComparison.Ordinal)));
        });
    }

    [Test]
    public void PartiallyPaid_ShowsWhatIsPaidTheRestAndThePayments()
    {
        ArrangePartiallyPaid();

        var cut = RenderInvoiceTab();

        cut.WaitForAssertion(() =>
        {
            Assert.That(cut.Find("[data-tab-content='invoice']").TextContent, Does.Contain("Částečně uhrazeno"));
            Assert.That(Text(cut, "[data-invoice-paid]"), Does.Contain("Uhrazeno").And.Contain("1 500,00 Kč"));
            Assert.That(Text(cut, "[data-invoice-remaining]"), Does.Contain("Zbývá uhradit").And.Contain("3 000,00 Kč"));
            var payments = cut.FindAll("[data-invoice-payment]").Select(p => p.TextContent.Replace('\u00a0', ' ')).ToList();
            Assert.That(payments, Has.Count.EqualTo(2));
            Assert.That(payments[0], Does.Contain("700,00 Kč").And.Contain("vráceno 13.02.2026"));
            Assert.That(payments[1], Does.Contain("15.02.2026").And.Contain("1 500,00 Kč").And.Not.Contain("vráceno"));
        });
    }

    // B-080: without a QR code on the server (no IBAN, an uploaded invoice) the page does not ask for one - no error
    // response in the browser console - and the account details are still there.
    [Test]
    public void HowToPay_NoQrOnTheServer_DoesNotAskForIt()
    {
        ArrangePartiallyPaid(qrAvailable: false);

        var cut = RenderInvoiceTab();

        cut.WaitForAssertion(() =>
        {
            cut.Find("[data-how-to-pay]");
            Assert.That(cut.FindAll("[data-qr-code]"), Is.Empty);
            Assert.That(cut.FindAll("[data-qr-unavailable]"), Is.Empty);
            Assert.That(Text(cut, "[data-pay-account]"), Is.EqualTo("19-2000145399/0800"));
            Assert.That(_httpHandler.Requests.Select(r => r.Uri!.ToString()), Has.None.Contain("/qr"));
        });
    }

    // Nothing left to pay (the server sends no payment details): no block, no QR request.
    [Test]
    public void HowToPay_PaidInvoice_HasNoBlock()
    {
        _apiClient.ApplicationResult = CreateApplication(status: ApplicationStatus.Approved);
        _apiClient.ApplicationResult.Invoice!.Status = InvoiceStatus.Paid;
        _apiClient.InvoiceDetailResult = CreateInvoiceDetail();
        _apiClient.InvoiceDetailResult.Status = InvoiceStatus.Paid;
        _apiClient.InvoiceDetailResult.IsGenerated = true;

        var cut = RenderInvoiceTab();

        cut.WaitForAssertion(() =>
        {
            cut.Find("[data-download-invoice]");
            Assert.That(cut.FindAll("[data-how-to-pay]"), Is.Empty);
            Assert.That(_httpHandler.Requests.Select(r => r.Uri!.ToString()), Has.None.Contain("/qr"));
        });
    }

    // D-052: an invoice of a free event (issued before the price became 0 Kč) gets no "Jak zaplatit" block.
    [Test]
    public void HowToPay_FreeEvent_HasNoBlock()
    {
        ArrangePartiallyPaid();
        _apiClient.CampResult.Price = 0;

        var cut = RenderInvoiceTab();

        cut.WaitForAssertion(() =>
        {
            cut.Find("[data-download-invoice]");
            Assert.That(cut.FindAll("[data-how-to-pay]"), Is.Empty);
        });
    }

    // The organizer filled in no account at all: the block points to the invoice PDF instead.
    [Test]
    public void HowToPay_NoAccount_PointsToThePdf()
    {
        ArrangePartiallyPaid(qrAvailable: false);
        _apiClient.InvoiceDetailResult.PaymentInstructions = new InvoicePaymentInstructionsResponse();

        var cut = RenderInvoiceTab();

        cut.WaitForAssertion(() =>
        {
            Assert.That(cut.FindAll("[data-pay-account]"), Is.Empty);
            Assert.That(Text(cut, "[data-pay-account-missing]"), Is.EqualTo("Číslo účtu pořadatele najdete ve faktuře (PDF)."));
            Assert.That(Text(cut, "[data-pay-amount]"), Is.EqualTo("3 000,00 Kč"));
        });
    }
}
