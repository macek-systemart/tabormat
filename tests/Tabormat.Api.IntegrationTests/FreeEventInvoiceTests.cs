using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests;

// D-052 (B-064): a free event (price 0 Kč) has no invoices for parents. Through the real API on PostgreSQL: generating
// (single and bulk), uploading, sending (single and bulk) and reminding are refused with 400 and a Czech message, and
// nothing is created or sent. An invoice the event got before (issued while it had a price, or a legacy 0 Kč invoice)
// stays readable and can still be paid.
public class FreeEventInvoiceTests
{
    private const string NoInvoices = "U akce zdarma se faktury nevystavují.";

    private TabormatApiFactory _factory = null!;

    [OneTimeSetUp]
    public void SetUp() =>
        _factory = new TabormatApiFactory(new Dictionary<string, string?>
        {
            ["FileStorage:BasePath"] = Path.Combine(Path.GetTempPath(), "tabormat-it-uploads"),
        });

    [OneTimeTearDown]
    public void TearDown() => _factory.Dispose();

    private Task<int> InvoiceCountAsync(Guid applicationId) =>
        _factory.WithDbAsync(db => db.Invoices.CountAsync(i => i.ApplicationId == applicationId));

    private async Task AssertRefusedAsync(HttpResponseMessage response)
    {
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest), await response.Content.ReadAsStringAsync());
        Assert.That(await response.ErrorAsync(), Is.EqualTo(NoInvoices));
    }

    /// <summary>An invoice issued while the event had a price; then the organizer made the event free.</summary>
    private async Task<(InvoiceScenario Scenario, Guid InvoiceId)> InvoiceOfEventMadeFreeAsync(decimal invoiceAmount = 2500m)
    {
        var s = await _factory.SeedInvoiceScenarioAsync();
        var invoice = await s.Organizer.GenerateInvoiceAsync(s.ApplicationId);
        await _factory.WithDbAsync(async db =>
        {
            var camp = await db.Camps.SingleAsync(c => c.Id == s.CampId);
            camp.Price = 0m;
            var stored = await db.Invoices.SingleAsync(i => i.Id == invoice.InvoiceId);
            stored.Amount = invoiceAmount;
            await db.SaveChangesAsync();
        });
        return (s, invoice.InvoiceId);
    }

    [Test]
    public async Task Generate_FreeEvent_Returns400AndCreatesNoInvoice()
    {
        var s = await _factory.SeedInvoiceScenarioAsync(price: 0m);

        var response = await s.Organizer.Client.PostAsJsonAsync(
            $"/api/applications/{s.ApplicationId}/invoices/generate", new GenerateInvoiceRequest());

        await AssertRefusedAsync(response);
        Assert.That(await InvoiceCountAsync(s.ApplicationId), Is.Zero);
    }

    [Test]
    public async Task BulkGenerate_FreeEvent_Returns400AndCreatesNoInvoice()
    {
        var s = await _factory.SeedInvoiceScenarioAsync(price: 0m);

        var response = await s.Organizer.Client.PostAsJsonAsync(
            $"/api/camps/{s.CampId}/invoices/generate-bulk", new BulkGenerateInvoiceRequest { ApplicationIds = [s.ApplicationId] });

        await AssertRefusedAsync(response);
        Assert.That(await InvoiceCountAsync(s.ApplicationId), Is.Zero);
    }

    [Test]
    public async Task Upload_FreeEvent_Returns400AndCreatesNoInvoice()
    {
        var s = await _factory.SeedInvoiceScenarioAsync(price: 0m);

        var response = await s.Organizer.UploadInvoiceAsync(s.ApplicationId, amount: 500);

        await AssertRefusedAsync(response);
        Assert.That(await InvoiceCountAsync(s.ApplicationId), Is.Zero);
    }

    // The refusal comes after the ownership check: another organizer still gets 403 and learns nothing about the price.
    [Test]
    public async Task Generate_FreeEventOfAnotherOrganizer_Returns403()
    {
        var s = await _factory.SeedInvoiceScenarioAsync(price: 0m);
        var other = await _factory.RegisterOrganizerAsync();

        var response = await other.Client.PostAsJsonAsync(
            $"/api/applications/{s.ApplicationId}/invoices/generate", new GenerateInvoiceRequest());

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden), await response.Content.ReadAsStringAsync());
    }

    [Test]
    public async Task SendBulkSendAndReminder_InvoiceOfAFreeEvent_Return400AndSendNothing()
    {
        var (s, invoiceId) = await InvoiceOfEventMadeFreeAsync();
        await _factory.WithDbAsync(async db =>
        {
            // A sent invoice, so that only the free event stops the reminder.
            var stored = await db.Invoices.SingleAsync(i => i.Id == invoiceId);
            stored.Status = InvoiceStatus.Sent;
            stored.SentAt = DateTime.UtcNow.AddDays(-20);
            await db.SaveChangesAsync();
        });

        var send = await s.Organizer.Client.PostAsync($"/api/invoices/{invoiceId}/send", null);
        var bulkSend = await s.Organizer.Client.PostAsJsonAsync(
            "/api/invoices/send-bulk", new BulkSendInvoiceRequest { InvoiceIds = [invoiceId] });
        var reminder = await s.Organizer.Client.PostAsync($"/api/invoices/{invoiceId}/send-reminder", null);

        await AssertRefusedAsync(send);
        await AssertRefusedAsync(bulkSend);
        await AssertRefusedAsync(reminder);
        Assert.That(_factory.EmailQueue.EmailsTo(s.Parent.Email), Is.Empty);
        var stored = await _factory.WithDbAsync(db => db.Invoices.AsNoTracking().SingleAsync(i => i.Id == invoiceId));
        Assert.That(stored.ReminderCount, Is.Zero);
    }

    // What exists stays readable for the organizer and the parent, and a parent's payment can still be recorded.
    [Test]
    public async Task InvoiceOfAnEventMadeFree_StaysReadableAndPayable()
    {
        var (s, invoiceId) = await InvoiceOfEventMadeFreeAsync();

        var detail = await s.Organizer.Client.GetAsync($"/api/invoices/{invoiceId}");
        var file = await s.Organizer.Client.GetAsync($"/api/invoices/{invoiceId}/file");
        var list = await s.Organizer.Client.GetFromJsonAsync<PaginatedResponse<CampInvoiceListItemResponse>>($"/api/camps/{s.CampId}/invoices?pageSize=100");
        var parentFile = await s.Parent.Client.GetAsync($"/api/invoices/{invoiceId}/file");
        var payment = await s.Organizer.RecordPaymentAsync(invoiceId, 2500m);

        Assert.That(detail.StatusCode, Is.EqualTo(HttpStatusCode.OK), await detail.Content.ReadAsStringAsync());
        Assert.That(file.StatusCode, Is.EqualTo(HttpStatusCode.OK), await file.Content.ReadAsStringAsync());
        Assert.That(list!.Items.Select(i => i.Id), Does.Contain(invoiceId));
        Assert.That(parentFile.StatusCode, Is.EqualTo(HttpStatusCode.OK), await parentFile.Content.ReadAsStringAsync());
        Assert.That(payment.StatusCode, Is.EqualTo(HttpStatusCode.Created), await payment.Content.ReadAsStringAsync());
    }

    [Test]
    public async Task Legacy0KcInvoice_StaysReadable()
    {
        var (s, invoiceId) = await InvoiceOfEventMadeFreeAsync(invoiceAmount: 0m);

        var detail = await s.Organizer.Client.GetAsync($"/api/invoices/{invoiceId}");
        var parentApplication = await s.Parent.Client.GetAsync($"/api/applications/{s.ApplicationId}");

        Assert.That(detail.StatusCode, Is.EqualTo(HttpStatusCode.OK), await detail.Content.ReadAsStringAsync());
        Assert.That((await detail.Content.ReadFromJsonAsync<InvoiceDetailResponse>())!.Amount, Is.Zero);
        Assert.That(parentApplication.StatusCode, Is.EqualTo(HttpStatusCode.OK), await parentApplication.Content.ReadAsStringAsync());
        Assert.That((await parentApplication.Content.ReadFromJsonAsync<ApplicationDetailResponse>())!.Invoice?.Id, Is.EqualTo(invoiceId));
    }
}
