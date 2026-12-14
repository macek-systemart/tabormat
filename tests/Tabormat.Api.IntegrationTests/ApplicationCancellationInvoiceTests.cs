using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Application.Interfaces;
using Tabormat.Domain.Entities;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests;

// Regrese (domain#15): zrušení schválené přihlášky (pořadatelem, hromadně i rodičem) nechávalo fakturu živou —
// job ji převedl po splatnosti, rodič dostával upomínky za zrušený tábor a dashboard ji počítal mezi neuhrazené.
// Stejně dopadala faktura vrácená refundací do Sent a živé faktury přihlášek zrušených před opravou.
// Zrušení pořadatelem neuhrazenou fakturu stornuje; zrušení rodičem ji nechává beze změny (review domain#9: platbu
// převodem, která už je na cestě, musí jít zaznamenat), job, upomínky ani počet neuhrazených ji ale neberou.
public class ApplicationCancellationInvoiceTests
{
    private TabormatApiFactory _factory = null!;

    [OneTimeSetUp]
    public void SetUp() => _factory = new TabormatApiFactory();

    [OneTimeTearDown]
    public void TearDown() => _factory.Dispose();

    private Task<Guid> SeedInvoiceAsync(Guid applicationId, InvoiceStatus status) =>
        _factory.WithDbAsync(async db =>
        {
            var now = DateTime.UtcNow;
            var invoice = new Invoice
            {
                Id = Guid.NewGuid(),
                ApplicationId = applicationId,
                OrganizerId = await db.Applications.Where(a => a.Id == applicationId).Select(a => a.Camp.OrganizerId).SingleAsync(),
                InvoiceNumber = $"IT-{Guid.NewGuid():N}",
                Amount = 3000m,
                DueDate = now.Date.AddDays(-1),
                Status = status,
                IssuedAt = now.AddDays(-15),
                SentAt = now.AddDays(-15),
                CreatedAt = now.AddDays(-15),
                UpdatedAt = now.AddDays(-15),
            };
            db.Invoices.Add(invoice);
            await db.SaveChangesAsync();
            return invoice.Id;
        });

    private Task<Invoice> InvoiceAsync(Guid invoiceId) =>
        _factory.WithDbAsync(db => db.Invoices.AsNoTracking().SingleAsync(i => i.Id == invoiceId));

    private static async Task<int> UnpaidInvoicesAsync(ApiSession organizer) =>
        (await organizer.Client.GetFromJsonAsync<DashboardResponse>($"/api/organizers/{organizer.OrganizerId}/dashboard"))!
        .UnpaidInvoices;

    private async Task<(ApiSession Organizer, Guid CampId, ApiSession Parent, Guid ApplicationId)> ApprovedApplicationAsync()
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var campId = await organizer.CreateOpenCampAsync();
        var parent = await _factory.RegisterParentAsync();
        var applicationId = await parent.SubmitNewApplicationAsync(campId);
        await CampFlow.EnsureAsync(await organizer.SetStatusResponseAsync(applicationId, ApplicationStatus.Approved), HttpStatusCode.OK, "approve");
        return (organizer, campId, parent, applicationId);
    }

    private static void AssertCancelledByApplication(Invoice invoice)
    {
        Assert.That(invoice.Status, Is.EqualTo(InvoiceStatus.Cancelled));
        Assert.That(invoice.CancelledAt, Is.Not.Null);
        Assert.That(invoice.CancelReason, Is.EqualTo("Přihláška byla zrušena."));
    }

    [Test]
    public async Task Organizer_CancellingApprovedApplication_CancelsItsUnpaidInvoice()
    {
        var (organizer, _, _, applicationId) = await ApprovedApplicationAsync();
        var invoiceId = await SeedInvoiceAsync(applicationId, InvoiceStatus.Sent);
        Assert.That(await UnpaidInvoicesAsync(organizer), Is.EqualTo(1));

        var cancel = await organizer.SetStatusResponseAsync(applicationId, ApplicationStatus.Cancelled);

        Assert.That(cancel.StatusCode, Is.EqualTo(HttpStatusCode.OK), await cancel.Content.ReadAsStringAsync());
        AssertCancelledByApplication(await InvoiceAsync(invoiceId));
        Assert.That(await UnpaidInvoicesAsync(organizer), Is.EqualTo(0));
    }

    [Test]
    public async Task Organizer_BulkCancellingApprovedApplications_CancelsTheirUnpaidInvoices()
    {
        var (organizer, campId, parent, firstId) = await ApprovedApplicationAsync();
        var secondId = await parent.SubmitNewApplicationAsync(campId, "Anna");
        await CampFlow.EnsureAsync(await organizer.SetStatusResponseAsync(secondId, ApplicationStatus.Approved), HttpStatusCode.OK, "approve");
        var firstInvoiceId = await SeedInvoiceAsync(firstId, InvoiceStatus.Overdue);
        var secondInvoiceId = await SeedInvoiceAsync(secondId, InvoiceStatus.Issued);

        var bulk = await organizer.Client.PostAsJsonAsync($"/api/camps/{campId}/participants/bulk-status",
            new BulkStatusChangeRequest { ApplicationIds = [firstId, secondId], NewStatus = ApplicationStatus.Cancelled });

        Assert.That(bulk.StatusCode, Is.EqualTo(HttpStatusCode.OK), await bulk.Content.ReadAsStringAsync());
        AssertCancelledByApplication(await InvoiceAsync(firstInvoiceId));
        AssertCancelledByApplication(await InvoiceAsync(secondInvoiceId));
        Assert.That(await UnpaidInvoicesAsync(organizer), Is.EqualTo(0));
    }

    [Test]
    public async Task Parent_CancellingApprovedApplication_KeepsItsInvoices_AndUnpaidOneIsNotCounted()
    {
        var (organizer, campId, parent, applicationId) = await ApprovedApplicationAsync();
        var unpaidId = await SeedInvoiceAsync(applicationId, InvoiceStatus.Overdue);
        var paidApplicationId = await parent.SubmitNewApplicationAsync(campId, "Anna");
        await CampFlow.EnsureAsync(await organizer.SetStatusResponseAsync(paidApplicationId, ApplicationStatus.Approved), HttpStatusCode.OK, "approve");
        var paidId = await SeedInvoiceAsync(paidApplicationId, InvoiceStatus.Paid);

        var cancel = await parent.Client.PostAsync($"/api/applications/{applicationId}/cancel", null);
        var cancelPaid = await parent.Client.PostAsync($"/api/applications/{paidApplicationId}/cancel", null);

        Assert.That(cancel.StatusCode, Is.EqualTo(HttpStatusCode.OK), await cancel.Content.ReadAsStringAsync());
        Assert.That(cancelPaid.StatusCode, Is.EqualTo(HttpStatusCode.OK), await cancelPaid.Content.ReadAsStringAsync());
        var unpaid = await InvoiceAsync(unpaidId);
        Assert.That(unpaid.Status, Is.EqualTo(InvoiceStatus.Overdue));
        Assert.That(unpaid.CancelledAt, Is.Null);
        Assert.That(unpaid.CancelReason, Is.Null);
        Assert.That((await InvoiceAsync(paidId)).Status, Is.EqualTo(InvoiceStatus.Paid));
        Assert.That(await UnpaidInvoicesAsync(organizer), Is.EqualTo(0));
    }

    // Upomínky jsou jen ruční (automatické odesílání odstranil balík fakturace), job převádí jen Sent → Overdue.
    private async Task<List<Guid>> InvoicesDueForOverdueAsync()
    {
        using var scope = _factory.Services.CreateScope();
        var repository = scope.ServiceProvider.GetRequiredService<IInvoiceRepository>();
        var dueForOverdue = await repository.GetSentInvoicesBeforeDueDateAsync(DateTime.UtcNow);
        return dueForOverdue.Select(i => i.Id).ToList();
    }

    [Test]
    public async Task RefundAfterCancellation_InvoiceBackInSent_IsNotMadeOverdueNorCountedUnpaid()
    {
        // Uhrazená faktura se zrušením nestornuje; vrácení platby ji ale vrací do Sent a job by ji převedl po splatnosti
        var (organizer, _, parent, applicationId) = await ApprovedApplicationAsync();
        var invoiceId = await SeedInvoiceAsync(applicationId, InvoiceStatus.Paid);
        await _factory.WithDbAsync(async db =>
        {
            db.Payments.Add(new Payment
            {
                Id = Guid.NewGuid(),
                InvoiceId = invoiceId,
                Amount = 3000m,
                Status = PaymentStatus.Paid,
                PaymentMethod = PaymentMethod.BankTransfer,
                PaidAt = DateTime.UtcNow.AddDays(-3),
                CreatedAt = DateTime.UtcNow.AddDays(-3),
                UpdatedAt = DateTime.UtcNow.AddDays(-3),
            });
            await db.SaveChangesAsync();
        });
        await CampFlow.EnsureAsync(await parent.Client.PostAsync($"/api/applications/{applicationId}/cancel", null), HttpStatusCode.OK, "cancel");

        var refund = await organizer.Client.PostAsJsonAsync($"/api/invoices/{invoiceId}/refund",
            new RefundPaymentRequest { RefundReason = "Odhlášení dítěte" });

        Assert.That(refund.StatusCode, Is.EqualTo(HttpStatusCode.OK), await refund.Content.ReadAsStringAsync());
        Assert.That((await InvoiceAsync(invoiceId)).Status, Is.EqualTo(InvoiceStatus.Sent));
        var dueForOverdue = await InvoicesDueForOverdueAsync();
        Assert.That(dueForOverdue, Does.Not.Contain(invoiceId));
        Assert.That(await UnpaidInvoicesAsync(organizer), Is.EqualTo(0));
    }

    [Test]
    public async Task OverdueInvoiceOfApplicationCancelledBeforeTheFix_IsNotMadeOverdue_NorCountsUnpaid()
    {
        // Data z doby před opravou: rodič zrušil schválenou přihlášku a faktura zůstala po splatnosti
        var (organizer, _, _, applicationId) = await ApprovedApplicationAsync();
        var invoiceId = await SeedInvoiceAsync(applicationId, InvoiceStatus.Overdue);
        var sentInvoiceId = await SeedInvoiceAsync(applicationId, InvoiceStatus.Sent);
        await _factory.WithDbAsync(async db =>
        {
            var application = await db.Applications.SingleAsync(a => a.Id == applicationId);
            application.Status = ApplicationStatus.Cancelled;
            await db.SaveChangesAsync();
        });

        var dueForOverdue = await InvoicesDueForOverdueAsync();

        Assert.That(dueForOverdue, Does.Not.Contain(sentInvoiceId));
        Assert.That(await UnpaidInvoicesAsync(organizer), Is.EqualTo(0));
    }

    [Test]
    public async Task OverdueInvoiceOfApprovedApplication_IsStillMadeOverdueAndCounted()
    {
        var (organizer, _, _, applicationId) = await ApprovedApplicationAsync();
        var overdueId = await SeedInvoiceAsync(applicationId, InvoiceStatus.Overdue);
        var sentId = await SeedInvoiceAsync(applicationId, InvoiceStatus.Sent);

        var dueForOverdue = await InvoicesDueForOverdueAsync();

        Assert.That(dueForOverdue, Does.Contain(sentId));
        Assert.That(await UnpaidInvoicesAsync(organizer), Is.EqualTo(2));
    }
}
