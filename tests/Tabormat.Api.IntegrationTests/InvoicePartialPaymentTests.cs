using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Application.Interfaces;
using Tabormat.Infrastructure.Services;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests;

/// <summary>
/// Částečné platby faktury (D-053) přes skutečné API nad PostgreSQL: víc plateb, přechody stavů, odmítnutý přeplatek,
/// storno a nahrazení faktury s platbou, vrácení vybrané platby, splatnost, QR na zbývající částku a blok „Jak zaplatit“
/// pro rodiče (B-022, B-080). Faktura 2 500 Kč.
/// </summary>
public class InvoicePartialPaymentTests
{
    private TabormatApiFactory _factory = null!;
    private readonly RecordingSpdQrCodeService _qrCodes = new();

    [OneTimeSetUp]
    public void SetUp() =>
        _factory = new TabormatApiFactory(
            new Dictionary<string, string?>
            {
                ["FileStorage:BasePath"] = Path.Combine(Path.GetTempPath(), "tabormat-it-uploads"),
            },
            services => services.Replace(ServiceDescriptor.Singleton<ISpdQrCodeService>(_qrCodes)));

    [OneTimeTearDown]
    public void TearDown() => _factory.Dispose();

    /// <summary>The real SPD QR service that also records what each QR payment asks for (the invoice PDF uses it too).</summary>
    private sealed class RecordingSpdQrCodeService : ISpdQrCodeService
    {
        private readonly SpdQrCodeService _inner = new();
        private readonly List<SpdPaymentRequest> _requests = [];

        public IReadOnlyList<SpdPaymentRequest> Requests
        {
            get { lock (_requests) return [.. _requests]; }
        }

        public byte[] GenerateQrCode(SpdPaymentRequest request)
        {
            lock (_requests) _requests.Add(request);
            return _inner.GenerateQrCode(request);
        }

        public string BuildSpdString(SpdPaymentRequest request) => _inner.BuildSpdString(request);
    }

    private static async Task<InvoiceDetailResponse> DetailAsync(ApiSession session, Guid invoiceId) =>
        (await session.Client.GetFromJsonAsync<InvoiceDetailResponse>($"/api/invoices/{invoiceId}"))!;

    private static async Task<RecordPaymentResponse> PayAsync(ApiSession organizer, Guid invoiceId, decimal amount)
    {
        var response = await organizer.RecordPaymentAsync(invoiceId, amount);
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Created), await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<RecordPaymentResponse>())!;
    }

    private static Task<HttpResponseMessage> RefundAsync(ApiSession organizer, Guid invoiceId, Guid paymentId) =>
        organizer.Client.PostAsJsonAsync($"/api/invoices/{invoiceId}/refund",
            new RefundPaymentRequest { PaymentId = paymentId, RefundReason = "IT vrácení" });

    /// <summary>Invoices.PaidAmount and the sum of the invoice's paid payment rows, straight from the database.</summary>
    private Task<(decimal PaidAmount, decimal PaymentsSum, int PaidRows)> StoredPaymentsAsync(Guid invoiceId) =>
        _factory.WithDbAsync(async db =>
        {
            var paidAmount = await db.Invoices.Where(i => i.Id == invoiceId).Select(i => i.PaidAmount).SingleAsync();
            var paid = await db.Payments.Where(p => p.InvoiceId == invoiceId && p.Status == PaymentStatus.Paid)
                .Select(p => p.Amount).ToListAsync();
            return (paidAmount, paid.Sum(), paid.Count);
        });

    private async Task<(InvoiceScenario Scenario, Guid InvoiceId)> SentInvoiceAsync()
    {
        var s = await _factory.SeedInvoiceScenarioAsync();
        var invoice = await s.Organizer.GenerateInvoiceAsync(s.ApplicationId);
        await s.Organizer.SendInvoiceAsync(invoice.InvoiceId);
        return (s, invoice.InvoiceId);
    }

    [Test]
    public async Task SeveralPayments_AdvanceThenRest_PartiallyPaidThenPaid_OverpaymentRefused()
    {
        var (s, invoiceId) = await SentInvoiceAsync();

        var advance = await PayAsync(s.Organizer, invoiceId, 1000m);
        var afterAdvance = await DetailAsync(s.Organizer, invoiceId);
        var overpayment = await s.Organizer.RecordPaymentAsync(invoiceId, 1502m);
        var rest = await PayAsync(s.Organizer, invoiceId, 1500m);
        var paid = await DetailAsync(s.Organizer, invoiceId);
        var afterPaid = await s.Organizer.RecordPaymentAsync(invoiceId, 1m);

        Assert.Multiple(async () =>
        {
            Assert.That(advance.InvoiceStatus, Is.EqualTo(InvoiceStatus.PartiallyPaid));
            Assert.That(afterAdvance.Status, Is.EqualTo(InvoiceStatus.PartiallyPaid));
            Assert.That(afterAdvance.PaidAmount, Is.EqualTo(1000m));
            Assert.That(afterAdvance.AmountDue, Is.EqualTo(1500m));
            Assert.That(afterAdvance.PaidAt, Is.Null);
            Assert.That(afterAdvance.Payments.Select(p => (p.Id, p.Amount, p.Status)),
                Is.EqualTo(new[] { (advance.PaymentId, 1000m, PaymentStatus.Paid) }));
            Assert.That(overpayment.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(await overpayment.ErrorAsync(), Is.EqualTo(
                "Částka platby 1 502,00 Kč převyšuje zbývající částku k úhradě 1 500,00 Kč (tolerance ±1 Kč)."));
            Assert.That(rest.InvoiceStatus, Is.EqualTo(InvoiceStatus.Paid));
            Assert.That(paid.Status, Is.EqualTo(InvoiceStatus.Paid));
            Assert.That(paid.PaidAmount, Is.EqualTo(2500m));
            Assert.That(paid.AmountDue, Is.EqualTo(0m));
            Assert.That(paid.PaidAt, Is.Not.Null);
            Assert.That(paid.Payments.Select(p => p.Amount), Is.EqualTo(new[] { 1000m, 1500m }));
            Assert.That(paid.PaymentInstructions, Is.Null, "nothing left to pay");
            Assert.That(afterPaid.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest), "a paid invoice takes no payment");
        });
        Assert.That(await StoredPaymentsAsync(invoiceId), Is.EqualTo((2500m, 2500m, 2)));
        // The parent got a confirmation of each payment.
        Assert.That(_factory.EmailQueue.EmailsTo(s.Parent.Email).Count(m => m.TemplateCode == "payment_confirmed"), Is.EqualTo(2));
    }

    [Test]
    public async Task InvoiceWithPartialPayment_CannotBeCancelledNorReplaced()
    {
        var (s, invoiceId) = await SentInvoiceAsync();
        await PayAsync(s.Organizer, invoiceId, 500m);

        var cancel = await s.Organizer.Client.PostAsJsonAsync($"/api/invoices/{invoiceId}/cancel", new CancelInvoiceRequest { CancelReason = "IT" });
        var replace = await s.Organizer.Client.PostAsJsonAsync($"/api/applications/{s.ApplicationId}/invoices/generate",
            new GenerateInvoiceRequest { Replace = true });
        var upload = await s.Organizer.UploadInvoiceAsync(s.ApplicationId, 2500, replace: true);

        Assert.That(cancel.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest), await cancel.Content.ReadAsStringAsync());
        Assert.That(await cancel.ErrorAsync(), Is.EqualTo("Nelze stornovat fakturu, ke které je zaznamenaná platba. Nejdřív platby vraťte."));
        Assert.That(replace.StatusCode, Is.EqualTo(HttpStatusCode.Conflict), await replace.Content.ReadAsStringAsync());
        Assert.That(upload.StatusCode, Is.EqualTo(HttpStatusCode.Conflict), await upload.Content.ReadAsStringAsync());
        var detail = await DetailAsync(s.Organizer, invoiceId);
        Assert.That((detail.Status, detail.PaidAmount), Is.EqualTo((InvoiceStatus.PartiallyPaid, 500m)));
        var activeInvoices = await _factory.WithDbAsync(db =>
            db.Invoices.CountAsync(i => i.ApplicationId == s.ApplicationId && i.Status != InvoiceStatus.Cancelled));
        Assert.That(activeInvoices, Is.EqualTo(1));
    }

    [Test]
    public async Task Refund_ChosenPaymentOfSeveral_RecomputesTheState()
    {
        var (s, invoiceId) = await SentInvoiceAsync();
        var advance = await PayAsync(s.Organizer, invoiceId, 1000m);
        var rest = await PayAsync(s.Organizer, invoiceId, 1500m);

        var refund = await RefundAsync(s.Organizer, invoiceId, advance.PaymentId);
        var again = await RefundAsync(s.Organizer, invoiceId, advance.PaymentId);

        Assert.That(refund.StatusCode, Is.EqualTo(HttpStatusCode.OK), await refund.Content.ReadAsStringAsync());
        var refunded = (await refund.Content.ReadFromJsonAsync<RefundPaymentResponse>())!;
        Assert.Multiple(async () =>
        {
            Assert.That(refunded.PaymentId, Is.EqualTo(advance.PaymentId));
            Assert.That(refunded.Amount, Is.EqualTo(1000m));
            Assert.That(refunded.InvoiceStatus, Is.EqualTo(InvoiceStatus.PartiallyPaid));
            Assert.That(refunded.InvoiceAmountDue, Is.EqualTo(1000m));
            Assert.That(again.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(await again.ErrorAsync(), Is.EqualTo("Tato platba už byla vrácena."));
        });
        var detail = await DetailAsync(s.Organizer, invoiceId);
        Assert.That(detail.Payments.Select(p => (p.Id, p.Status)),
            Is.EqualTo(new[] { (advance.PaymentId, PaymentStatus.Refunded), (rest.PaymentId, PaymentStatus.Paid) }));
        Assert.That(await StoredPaymentsAsync(invoiceId), Is.EqualTo((1500m, 1500m, 1)));
        var mail = _factory.EmailQueue.EmailsTo(s.Parent.Email).Last(m => m.TemplateCode == "payment_refunded");
        Assert.That(mail.Body, Does.Contain("1 000,00"), "the e-mail names the refunded payment");
    }

    // The payment id must belong to the invoice in the URL: another organizer's payment (or another invoice's) is not
    // found, nothing is refunded on either side.
    [Test]
    public async Task Refund_PaymentOfAnotherInvoice_Returns404AndRefundsNothing()
    {
        var (mine, myInvoiceId) = await SentInvoiceAsync();
        var (theirs, theirInvoiceId) = await SentInvoiceAsync();
        await PayAsync(mine.Organizer, myInvoiceId, 1000m);
        var theirPayment = await PayAsync(theirs.Organizer, theirInvoiceId, 1000m);

        var refund = await RefundAsync(mine.Organizer, myInvoiceId, theirPayment.PaymentId);

        Assert.That(refund.StatusCode, Is.EqualTo(HttpStatusCode.NotFound), await refund.Content.ReadAsStringAsync());
        Assert.That(await refund.ErrorAsync(), Is.EqualTo("Platba u této faktury nenalezena."));
        Assert.That(await StoredPaymentsAsync(myInvoiceId), Is.EqualTo((1000m, 1000m, 1)));
        Assert.That(await StoredPaymentsAsync(theirInvoiceId), Is.EqualTo((1000m, 1000m, 1)));
    }

    // D-053: "po splatnosti" holds for a partially paid invoice; it stays Overdue (with its payments) until settled,
    // and still cannot be cancelled. A refund keeps it overdue.
    [Test]
    public async Task PartiallyPaidInvoice_AfterDueDate_IsOverdue_KeepsPayments_AndStaysOverdueAfterRefund()
    {
        var (s, invoiceId) = await SentInvoiceAsync();
        var advance = await PayAsync(s.Organizer, invoiceId, 1000m);
        await _factory.WithDbAsync(async db =>
        {
            var invoice = await db.Invoices.SingleAsync(i => i.Id == invoiceId);
            invoice.DueDate = DateTime.UtcNow.Date.AddDays(-3);
            await db.SaveChangesAsync();
        });

        using (var scope = _factory.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<IOverdueInvoiceService>().ProcessOverdueInvoicesAsync();
        }
        var overdue = await DetailAsync(s.Parent, invoiceId);
        var cancel = await s.Organizer.Client.PostAsJsonAsync($"/api/invoices/{invoiceId}/cancel", new CancelInvoiceRequest());
        var reminder = await s.Organizer.Client.PostAsync($"/api/invoices/{invoiceId}/send-reminder", null);
        var refund = await RefundAsync(s.Organizer, invoiceId, advance.PaymentId);
        var afterRefund = await DetailAsync(s.Organizer, invoiceId);

        Assert.Multiple(() =>
        {
            Assert.That(overdue.Status, Is.EqualTo(InvoiceStatus.Overdue));
            Assert.That((overdue.PaidAmount, overdue.AmountDue), Is.EqualTo((1000m, 1500m)));
            Assert.That(overdue.PaymentInstructions, Is.Not.Null, "the parent still sees how to pay the rest");
            Assert.That(cancel.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(reminder.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(refund.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That((afterRefund.Status, afterRefund.PaidAmount, afterRefund.AmountDue), Is.EqualTo((InvoiceStatus.Overdue, 0m, 2500m)));
        });
        var reminderMail = _factory.EmailQueue.EmailsTo(s.Parent.Email).Last(m => m.TemplateCode == "invoice_reminder");
        Assert.That(reminderMail.Body, Does.Contain("1 500,00"), "the reminder asks for the rest");
    }

    // B-080 + D-053: the QR payment asks for the rest after a partial payment, and the detail offers it exactly then.
    [Test]
    public async Task QrCode_AfterPartialPayment_AsksForTheRest()
    {
        var (s, invoiceId) = await SentInvoiceAsync();
        await PayAsync(s.Organizer, invoiceId, 600m);

        var detail = await DetailAsync(s.Parent, invoiceId);
        var qr = await s.Parent.Client.GetAsync($"/api/invoices/{invoiceId}/qr");

        Assert.That(detail.PaymentInstructions!.QrAvailable, Is.True);
        Assert.That(qr.StatusCode, Is.EqualTo(HttpStatusCode.OK), await qr.Content.ReadAsStringAsync());
        var request = _qrCodes.Requests.Last(r => r.VariableSymbol == detail.VariableSymbol);
        Assert.That(request.Amount, Is.EqualTo(1900m));
        Assert.That(request.Iban, Is.EqualTo(InvoiceSeed.Iban));
    }

    // B-022: the parent of the application sees the organizer's account, the amount due and whether there is a QR code;
    // another parent sees nothing of the invoice.
    [Test]
    public async Task HowToPay_OnlyForTheParentOfTheApplication()
    {
        var (s, invoiceId) = await SentInvoiceAsync();
        await PayAsync(s.Organizer, invoiceId, 500m);
        var otherParent = await _factory.RegisterParentAsync();

        var own = await DetailAsync(s.Parent, invoiceId);
        var foreign = await otherParent.Client.GetAsync($"/api/invoices/{invoiceId}");
        var foreignQr = await otherParent.Client.GetAsync($"/api/invoices/{invoiceId}/qr");

        Assert.Multiple(() =>
        {
            Assert.That(own.PaymentInstructions!.BankAccount, Is.EqualTo("19-2000145399/0800"));
            Assert.That(own.PaymentInstructions.Iban, Is.EqualTo(InvoiceSeed.Iban));
            Assert.That(own.PaymentInstructions.QrAvailable, Is.True);
            Assert.That(own.AmountDue, Is.EqualTo(2000m));
            Assert.That(own.VariableSymbol, Is.Not.Null.And.Not.Empty);
            Assert.That(foreign.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(foreignQr.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
        });
    }

    // B-080: without the organizer's IBAN the parent still gets the account block, QrAvailable is false and the QR
    // endpoint answers 404 (not 400) - the page does not ask for it.
    [Test]
    public async Task HowToPay_OrganizerWithoutIban_NoQrCode()
    {
        // B-302: the invoice keeps the account it was issued with, so the IBAN is taken away before the invoice is issued.
        var s = await _factory.SeedInvoiceScenarioAsync();
        await ChangeBillingAsync(s.Organizer, billing => billing.BankAccountIBAN = null);
        var invoice = await s.Organizer.GenerateInvoiceAsync(s.ApplicationId);
        await s.Organizer.SendInvoiceAsync(invoice.InvoiceId);

        var detail = await DetailAsync(s.Parent, invoice.InvoiceId);
        var qr = await s.Parent.Client.GetAsync($"/api/invoices/{invoice.InvoiceId}/qr");

        Assert.That(detail.PaymentInstructions!.QrAvailable, Is.False);
        Assert.That(detail.PaymentInstructions.Iban, Is.Null);
        Assert.That(detail.PaymentInstructions.BankAccount, Is.EqualTo("19-2000145399/0800"));
        Assert.That(qr.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
    }

    private Task ChangeBillingAsync(ApiSession organizer, Action<Domain.Entities.OrganizerBillingInfo> change) =>
        _factory.WithDbAsync(async db =>
        {
            var organizerId = organizer.OrganizerId!.Value;
            var billing = await db.OrganizerBillingInfos.SingleAsync(b => b.OrganizerId == organizerId);
            change(billing);
            await db.SaveChangesAsync();
        });

    // B-302, D-103: the invoice keeps the account and the IBAN it was issued with. A change of the organizer's billing
    // details afterwards moves neither the "Jak zaplatit" block nor the QR payment of the unpaid invoice.
    [Test]
    public async Task HowToPay_ProfileChangedAfterIssuing_KeepsTheAccountAndTheQrOfTheInvoice()
    {
        var (s, invoiceId) = await SentInvoiceAsync();
        await ChangeBillingAsync(s.Organizer, billing =>
        {
            billing.BankAccount = "123456789/0100";
            billing.BankAccountIBAN = "CZ6501000000000123456789";
        });

        var detail = await DetailAsync(s.Parent, invoiceId);
        var qr = await s.Parent.Client.GetAsync($"/api/invoices/{invoiceId}/qr");

        Assert.Multiple(() =>
        {
            Assert.That(detail.PaymentInstructions!.BankAccount, Is.EqualTo("19-2000145399/0800"));
            Assert.That(detail.PaymentInstructions.Iban, Is.EqualTo(InvoiceSeed.Iban));
            Assert.That(detail.PaymentInstructions.QrAvailable, Is.True);
            Assert.That(qr.StatusCode, Is.EqualTo(HttpStatusCode.OK), "the QR still exists");
            Assert.That(_qrCodes.Requests.Last(r => r.VariableSymbol == detail.VariableSymbol).Iban, Is.EqualTo(InvoiceSeed.Iban));
        });
    }

    // B-302: an IBAN added to the profile after the invoice was issued does not give the existing invoice a QR payment.
    [Test]
    public async Task HowToPay_IbanAddedAfterIssuing_GivesNoQrToTheExistingInvoice()
    {
        var s = await _factory.SeedInvoiceScenarioAsync();
        await ChangeBillingAsync(s.Organizer, billing => billing.BankAccountIBAN = null);
        var invoice = await s.Organizer.GenerateInvoiceAsync(s.ApplicationId);
        await s.Organizer.SendInvoiceAsync(invoice.InvoiceId);
        await ChangeBillingAsync(s.Organizer, billing => billing.BankAccountIBAN = InvoiceSeed.Iban);

        var detail = await DetailAsync(s.Parent, invoice.InvoiceId);
        var qr = await s.Parent.Client.GetAsync($"/api/invoices/{invoice.InvoiceId}/qr");

        Assert.That(detail.PaymentInstructions!.QrAvailable, Is.False);
        Assert.That(detail.PaymentInstructions.Iban, Is.Null);
        Assert.That(qr.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
    }

    // B-302: the invoice the organizer uploaded keeps the account of the profile as it was at the upload too (no QR for an
    // uploaded invoice, the page shows the account only).
    [Test]
    public async Task HowToPay_UploadedInvoice_KeepsTheAccountItWasUploadedWith()
    {
        var s = await _factory.SeedInvoiceScenarioAsync();
        var upload = await s.Organizer.UploadInvoiceAsync(s.ApplicationId, 2500);
        Assert.That(upload.StatusCode, Is.EqualTo(HttpStatusCode.Created), await upload.Content.ReadAsStringAsync());
        var invoiceId = (await upload.Content.ReadFromJsonAsync<UploadExternalInvoiceResponse>())!.InvoiceId;
        await s.Organizer.SendInvoiceAsync(invoiceId);
        await ChangeBillingAsync(s.Organizer, billing =>
        {
            billing.BankAccount = "123456789/0100";
            billing.BankAccountIBAN = "CZ6501000000000123456789";
        });

        var detail = await DetailAsync(s.Parent, invoiceId);

        Assert.That(detail.PaymentInstructions!.BankAccount, Is.EqualTo("19-2000145399/0800"));
        Assert.That(detail.PaymentInstructions.Iban, Is.EqualTo(InvoiceSeed.Iban));
        Assert.That(detail.PaymentInstructions.QrAvailable, Is.False, "an uploaded invoice has no QR payment");
    }

    // The xmin row version of the invoice (D-053): two payments of the whole amount recorded at the same
    // time settle the invoice once - the other one is refused (409 on the concurrent write, or 400 when it already sees
    // the invoice paid) and the paid sum never exceeds the invoice.
    [Test]
    public async Task ConcurrentPayments_OnlyOneIsRecorded()
    {
        var (s, invoiceId) = await SentInvoiceAsync();
        const int parallel = 6;

        var responses = await Task.WhenAll(Enumerable.Range(0, parallel)
            .Select(_ => Task.Run(() => s.Organizer.RecordPaymentAsync(invoiceId, 2500m))));

        var statuses = responses.Select(r => r.StatusCode).ToList();
        Assert.That(statuses.Count(c => c == HttpStatusCode.Created), Is.EqualTo(1), string.Join(", ", statuses));
        Assert.That(statuses.Where(c => c != HttpStatusCode.Created),
            Is.All.AnyOf(HttpStatusCode.Conflict, HttpStatusCode.BadRequest));
        Assert.That(await StoredPaymentsAsync(invoiceId), Is.EqualTo((2500m, 2500m, 1)));
    }
}
