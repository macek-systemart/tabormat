using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Abstractions;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Data;
using Tabormat.Infrastructure.Services;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests;

// I8-backend#4 (D-023): změna dat a její e-mail se dřív ukládaly dvěma samostatnými SaveChanges. Pád mezi nimi buď
// ztratil e-mail (odeslaná přihláška bez potvrzení), nebo nechal e-mail bez změny (odeslaná faktura bez stavu Sent).
// Test simuluje pád těsně před zápisem e-mailu do outboxu, nebo hned po něm: neuloží se ani jedno.
public class EmailOutboxAtomicityTests
{
    private CrashingOutboxApiFactory _factory = null!;

    [OneTimeSetUp]
    public void SetUp() => _factory = new CrashingOutboxApiFactory();

    [OneTimeTearDown]
    public void TearDown() => _factory.Dispose();

    [SetUp]
    public void NoCrash() => _factory.Crash.Reset();

    /// <summary>
    /// Kdy se má „aplikace zhroutit“: před zápisem e-mailu na danou adresu do outboxu, po něm, nebo před n-tým zápisem
    /// (hromadné akce, kde pořadí příjemců není dané).
    /// </summary>
    private sealed class CrashPlan
    {
        private int _writes;
        private readonly ConcurrentQueue<string> _storedTemplates = new();

        public string? BeforeWriteTo { get; set; }
        public string? AfterWriteTo { get; set; }
        public int? BeforeWriteNumber { get; set; }

        /// <summary>Šablony e-mailů, které outbox od posledního resetu zapsal (i ty, které pád pak vrátil).</summary>
        public IReadOnlyCollection<string> StoredTemplates => _storedTemplates.ToArray();

        public void RecordStored(EmailMessage message) => _storedTemplates.Enqueue(message.TemplateCode ?? string.Empty);

        public bool CrashesBefore(EmailMessage message) =>
            string.Equals(message.To, BeforeWriteTo, StringComparison.OrdinalIgnoreCase) ||
            Interlocked.Increment(ref _writes) == BeforeWriteNumber;

        public bool CrashesAfter(EmailMessage message) =>
            string.Equals(message.To, AfterWriteTo, StringComparison.OrdinalIgnoreCase);

        public void Reset()
        {
            BeforeWriteTo = null;
            AfterWriteTo = null;
            BeforeWriteNumber = null;
            _writes = 0;
            _storedTemplates.Clear();
        }
    }

    private sealed class SimulatedCrashException() : Exception("Simulovaný pád mezi zápisem změny a e-mailu.");

    /// <summary>Skutečný outbox, který podle plánu spadne těsně před zápisem e-mailu, nebo hned po něm.</summary>
    private sealed class CrashingEmailQueue(OutboxEmailQueueService outbox, CrashPlan plan) : IEmailQueueService
    {
        public async Task<bool> PublishEmailAsync(EmailMessage message, CancellationToken cancellationToken = default)
        {
            // The registration e-mails of the seeded accounts (D-059) are not part of a scenario: they pass uncounted.
            if (RecordingEmailQueue.RegistrationTemplates.Contains(message.TemplateCode))
                return await outbox.PublishEmailAsync(message, cancellationToken);
            if (plan.CrashesBefore(message))
                throw new SimulatedCrashException();
            var queued = await outbox.PublishEmailAsync(message, cancellationToken);
            if (queued)
                plan.RecordStored(message);
            if (plan.CrashesAfter(message))
                throw new SimulatedCrashException();
            return queued;
        }
    }

    private sealed class CrashingOutboxApiFactory : TabormatApiFactory
    {
        public CrashPlan Crash { get; } = new();

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IEmailQueueService>();
                services.AddScoped<OutboxEmailQueueService>();
                services.AddScoped<IEmailQueueService>(sp =>
                    new CrashingEmailQueue(sp.GetRequiredService<OutboxEmailQueueService>(), Crash));
            });
        }
    }

    private async Task<List<string>> OutboxTemplatesToAsync(string email)
    {
        var payloads = await _factory.WithDbAsync(db => db.EmailOutboxMessages.AsNoTracking().Select(m => m.Payload).ToListAsync());
        return payloads
            .Select(p => JsonSerializer.Deserialize<EmailMessage>(p)!)
            .Where(m => string.Equals(m.To, email, StringComparison.OrdinalIgnoreCase))
            .Select(m => m.TemplateCode ?? string.Empty)
            .ToList();
    }

    private Task<List<string?>> EmailHistoryAsync(Guid applicationId) =>
        _factory.WithDbAsync(db => db.ApplicationEmailLogs.AsNoTracking()
            .Where(l => l.ApplicationId == applicationId).Select(l => l.TemplateCode).ToListAsync());

    private Task<Domain.Entities.Application> LoadApplicationAsync(Guid applicationId) =>
        _factory.WithDbAsync(db => db.Applications.AsNoTracking().SingleAsync(a => a.Id == applicationId));

    private Task<Invoice> LoadInvoiceAsync(Guid invoiceId) =>
        _factory.WithDbAsync(db => db.Invoices.AsNoTracking().SingleAsync(i => i.Id == invoiceId));

    private static void AssertCrashed(HttpResponseMessage response) =>
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.InternalServerError));

    // === Named flows of the finding ===

    [Test]
    public async Task SubmitApplication_CrashBeforeTheConfirmationIsStored_LeavesTheApplicationUnsubmitted()
    {
        var organizer = await _factory.RegisterReadyOrganizerAsync();
        var campId = await organizer.CreateOpenCampAsync();
        var parent = await _factory.RegisterParentAsync();
        var applicationId = await parent.CreateFilledDraftAsync(campId);
        _factory.Crash.BeforeWriteTo = parent.Email;

        AssertCrashed(await parent.SubmitResponseAsync(applicationId));

        var application = await LoadApplicationAsync(applicationId);
        Assert.That(application.SubmittedAt, Is.Null, "the submission is rolled back together with its e-mail");
        Assert.That(application.Status, Is.EqualTo(ApplicationStatus.New));
        Assert.That(await OutboxTemplatesToAsync(parent.Email), Is.Empty);
        Assert.That(await EmailHistoryAsync(applicationId), Is.Empty);

        // Without the failure the same submission goes through, confirmation included.
        _factory.Crash.Reset();
        var retry = await parent.SubmitResponseAsync(applicationId);
        Assert.That(retry.StatusCode, Is.EqualTo(HttpStatusCode.OK), await retry.Content.ReadAsStringAsync());
        Assert.That((await LoadApplicationAsync(applicationId)).SubmittedAt, Is.Not.Null);
        Assert.That(await OutboxTemplatesToAsync(parent.Email), Is.EqualTo(new[] { "application_confirmed" }));
        Assert.That(await EmailHistoryAsync(applicationId), Is.EqualTo(new[] { "application_confirmed" }));
    }

    [Test]
    public async Task SendInvoice_CrashAfterTheEmailIsStored_StoresNeitherTheEmailNorTheSentStatus()
    {
        var scenario = await _factory.SeedInvoiceScenarioAsync();
        var invoice = await scenario.Organizer.GenerateInvoiceAsync(scenario.ApplicationId);
        _factory.Crash.AfterWriteTo = scenario.Parent.Email;

        AssertCrashed(await scenario.Organizer.Client.PostAsync($"/api/invoices/{invoice.InvoiceId}/send", null));

        var stored = await LoadInvoiceAsync(invoice.InvoiceId);
        Assert.That(stored.Status, Is.EqualTo(InvoiceStatus.Issued));
        Assert.That(stored.SentAt, Is.Null);
        Assert.That(await OutboxTemplatesToAsync(scenario.Parent.Email), Is.Empty, "the stored e-mail is rolled back");
        Assert.That(await EmailHistoryAsync(scenario.ApplicationId), Is.Empty);
    }

    [Test]
    public async Task Conversation_CrashAfterQueuing_RollsBackTheFirstMessageNotificationAndPrivateFile()
    {
        var scenario = await _factory.SeedInvoiceScenarioAsync();
        _factory.Crash.AfterWriteTo = scenario.Parent.Email;
        var id = scenario.ApplicationId;
        var path = $"/api/applications/{id}/conversation/messages";
        var clientId = Guid.NewGuid().ToString();
        var directory = Path.Combine(_factory.UploadsPath, "conversation-files", id.ToString());
        MultipartFormDataContent Form() => new()
        {
            { new StringContent(clientId), "ClientMessageId" },
            { new ByteArrayContent("%PDF-1.4 example"u8.ToArray()), "attachments", "doklad.pdf" }
        };
        using var form = Form();
        AssertCrashed(await scenario.Organizer.Client.PostAsync(path, form));
        Assert.That(_factory.Crash.StoredTemplates, Does.Contain(ApplicationConversationService.NotificationCode));
        Assert.That(await OutboxTemplatesToAsync(scenario.Parent.Email), Is.Empty);
        Assert.That(await _factory.WithDbAsync(db => db.ApplicationConversations.AnyAsync(t => t.ApplicationId == id)), Is.False);
        Assert.That(Directory.Exists(directory) && Directory.EnumerateFiles(directory).Any(), Is.False);

        _factory.Crash.Reset();
        using var retry = Form();
        Assert.That((await scenario.Organizer.Client.PostAsync(path, retry)).StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(await OutboxTemplatesToAsync(scenario.Parent.Email), Is.EqualTo(new[] { ApplicationConversationService.NotificationCode }));
        Assert.That(await EmailHistoryAsync(id), Is.Empty);
        Assert.That(Directory.GetFiles(directory), Has.Length.EqualTo(1));
    }

    // === Every other flow that queues an e-mail together with a change ===

    [Test]
    public async Task ChangeStatus_CrashBeforeTheEmailIsStored_KeepsTheStatus()
    {
        var scenario = await SeedApplicationAsync(ApplicationStatus.New);
        _factory.Crash.BeforeWriteTo = scenario.Parent.Email;

        AssertCrashed(await scenario.Organizer.SetStatusResponseAsync(scenario.ApplicationId, ApplicationStatus.Rejected, "Tábor je plný."));

        var application = await LoadApplicationAsync(scenario.ApplicationId);
        Assert.That(application.Status, Is.EqualTo(ApplicationStatus.New));
        Assert.That(application.RejectionReason, Is.Null);
        Assert.That(await EmailHistoryAsync(scenario.ApplicationId), Is.Empty);
    }

    [Test]
    public async Task BulkChangeStatus_CrashOnTheSecondEmail_ChangesNoApplicationAndStoresNoEmail()
    {
        var scenario = await SeedApplicationAsync(ApplicationStatus.New);
        var secondParent = await _factory.RegisterParentAsync();
        var secondApplicationId = await _factory.SeedApprovedApplicationAsync(scenario.CampId, secondParent, ApplicationStatus.New);
        _factory.Crash.BeforeWriteNumber = 2;

        AssertCrashed(await scenario.Organizer.Client.PostAsJsonAsync(
            $"/api/camps/{scenario.CampId}/participants/bulk-status", new BulkStatusChangeRequest
            {
                ApplicationIds = [scenario.ApplicationId, secondApplicationId],
                NewStatus = ApplicationStatus.Rejected,
                RejectionReason = "Tábor je plný."
            }));

        Assert.That((await LoadApplicationAsync(scenario.ApplicationId)).Status, Is.EqualTo(ApplicationStatus.New));
        Assert.That((await LoadApplicationAsync(secondApplicationId)).Status, Is.EqualTo(ApplicationStatus.New));
        Assert.That(await OutboxTemplatesToAsync(scenario.Parent.Email), Is.Empty, "the first e-mail is rolled back too");
        Assert.That(await OutboxTemplatesToAsync(secondParent.Email), Is.Empty);
        Assert.That(await EmailHistoryAsync(scenario.ApplicationId), Is.Empty);
        Assert.That(await EmailHistoryAsync(secondApplicationId), Is.Empty);
    }

    [Test]
    public async Task ParentCancelsApplication_CrashBeforeTheEmailIsStored_KeepsTheApplication()
    {
        var scenario = await SeedApplicationAsync(ApplicationStatus.Approved);
        _factory.Crash.BeforeWriteTo = scenario.Parent.Email;

        AssertCrashed(await scenario.Parent.Client.PostAsync($"/api/applications/{scenario.ApplicationId}/cancel", null));

        Assert.That((await LoadApplicationAsync(scenario.ApplicationId)).Status, Is.EqualTo(ApplicationStatus.Approved));
        Assert.That(await EmailHistoryAsync(scenario.ApplicationId), Is.Empty);
    }

    // An invoiced application: the organizer's notice about the invoice is stored before the parent's confirmation,
    // so a crash on the parent's e-mail comes after it and must roll the notice back together with the cancellation.
    [Test]
    public async Task ParentCancelsInvoicedApplication_CrashAfterTheOrganizerNoticeIsStored_KeepsTheApplicationAndNoNotice()
    {
        var scenario = await _factory.SeedInvoiceScenarioAsync();
        await scenario.Organizer.GenerateInvoiceAsync(scenario.ApplicationId);
        _factory.Crash.BeforeWriteTo = scenario.Parent.Email;

        AssertCrashed(await scenario.Parent.Client.PostAsync($"/api/applications/{scenario.ApplicationId}/cancel", null));

        Assert.That(_factory.Crash.StoredTemplates, Does.Contain("application_cancelled_organizer"),
            "the crash comes only after the organizer's notice was written to the outbox");
        Assert.That((await LoadApplicationAsync(scenario.ApplicationId)).Status, Is.EqualTo(ApplicationStatus.Approved));
        Assert.That(await OutboxTemplatesToAsync(scenario.Organizer.Email), Does.Not.Contain("application_cancelled_organizer"),
            "the organizer's notice is rolled back with the cancellation");
        Assert.That(await OutboxTemplatesToAsync(scenario.Parent.Email), Is.Empty);
        Assert.That(await EmailHistoryAsync(scenario.ApplicationId), Is.Empty);

        // Without the failure the same cancellation goes through, the organizer's notice included.
        _factory.Crash.Reset();
        var retry = await scenario.Parent.Client.PostAsync($"/api/applications/{scenario.ApplicationId}/cancel", null);
        Assert.That(retry.StatusCode, Is.EqualTo(HttpStatusCode.OK), await retry.Content.ReadAsStringAsync());
        Assert.That((await LoadApplicationAsync(scenario.ApplicationId)).Status, Is.EqualTo(ApplicationStatus.Cancelled));
        Assert.That((await OutboxTemplatesToAsync(scenario.Organizer.Email)).Count(t => t == "application_cancelled_organizer"),
            Is.EqualTo(1));
        Assert.That(await OutboxTemplatesToAsync(scenario.Parent.Email), Is.EqualTo(new[] { "application_cancelled" }));
    }

    [Test]
    public async Task ReviewDocument_CrashBeforeTheEmailIsStored_KeepsTheDocumentPending()
    {
        var scenario = await SeedApplicationAsync(ApplicationStatus.New);
        var requiredDocumentId = await scenario.Organizer.CreateRequiredDocumentAsync(scenario.CampId, submissionRequired: false);
        var documentId = await _factory.WithDbAsync(async db =>
        {
            var now = DateTime.UtcNow;
            var document = new ApplicationDocument
            {
                Id = Guid.NewGuid(), ApplicationId = scenario.ApplicationId, RequiredDocumentId = requiredDocumentId,
                FileName = "potvrzeni.pdf", StoragePath = "documents/it/potvrzeni.pdf", FileSize = 1024,
                ContentType = "application/pdf", UploadedAt = now, CreatedAt = now, UpdatedAt = now
            };
            db.ApplicationDocuments.Add(document);
            await db.SaveChangesAsync();
            return document.Id;
        });
        _factory.Crash.BeforeWriteTo = scenario.Parent.Email;

        AssertCrashed(await scenario.Organizer.Client.PatchAsJsonAsync(
            $"/api/applications/{scenario.ApplicationId}/documents/{documentId}/review",
            new ReviewDocumentRequest { NewStatus = ApplicationDocumentStatus.Approved }));

        var stored = await _factory.WithDbAsync(db => db.ApplicationDocuments.AsNoTracking().SingleAsync(d => d.Id == documentId));
        Assert.That(stored.Status, Is.EqualTo(ApplicationDocumentStatus.PendingReview));
        Assert.That(stored.ReviewedAt, Is.Null);
    }

    [Test]
    public async Task BulkEmail_CrashOnTheSecondRecipient_StoresNoEmailAndNoSendLog()
    {
        var scenario = await SeedApplicationAsync(ApplicationStatus.Approved);
        var secondParent = await _factory.RegisterParentAsync();
        var secondApplicationId = await _factory.SeedApprovedApplicationAsync(scenario.CampId, secondParent);
        _factory.Crash.BeforeWriteNumber = 2;
        using var form = new MultipartFormDataContent
        {
            { new StringContent("Pokyny k odjezdu"), "Subject" },
            { new StringContent("Sraz v 8:00 na nádraží."), "Body" },
            { new StringContent(scenario.ApplicationId.ToString()), "ApplicationIds" },
            { new StringContent(secondApplicationId.ToString()), "ApplicationIds" }
        };

        AssertCrashed(await scenario.Organizer.Client.PostAsync($"/api/camps/{scenario.CampId}/participants/bulk-email", form));

        Assert.That(await OutboxTemplatesToAsync(scenario.Parent.Email), Is.Empty, "the first recipient's e-mail is rolled back");
        Assert.That(await OutboxTemplatesToAsync(secondParent.Email), Is.Empty);
        Assert.That(await EmailHistoryAsync(scenario.ApplicationId), Is.Empty);
        Assert.That(await EmailHistoryAsync(secondApplicationId), Is.Empty);
        Assert.That(await _factory.WithDbAsync(db => db.EmailSendLogs.AnyAsync(l => l.CampId == scenario.CampId)), Is.False);
    }

    [Test]
    public async Task RecordPayment_CrashBeforeTheEmailIsStored_RecordsNoPayment()
    {
        var scenario = await _factory.SeedInvoiceScenarioAsync();
        var invoice = await scenario.Organizer.GenerateInvoiceAsync(scenario.ApplicationId);
        _factory.Crash.BeforeWriteTo = scenario.Parent.Email;

        AssertCrashed(await scenario.Organizer.RecordPaymentAsync(invoice.InvoiceId, invoice.Amount));

        Assert.That((await LoadInvoiceAsync(invoice.InvoiceId)).Status, Is.EqualTo(InvoiceStatus.Issued));
        Assert.That(await _factory.WithDbAsync(db => db.Payments.AnyAsync(p => p.InvoiceId == invoice.InvoiceId)), Is.False);
    }

    [Test]
    public async Task CancelInvoice_CrashBeforeTheEmailIsStored_KeepsTheInvoiceSent()
    {
        var scenario = await _factory.SeedInvoiceScenarioAsync();
        var invoice = await scenario.Organizer.GenerateInvoiceAsync(scenario.ApplicationId);
        await scenario.Organizer.SendInvoiceAsync(invoice.InvoiceId);
        _factory.Crash.BeforeWriteTo = scenario.Parent.Email;

        AssertCrashed(await scenario.Organizer.Client.PostAsJsonAsync($"/api/invoices/{invoice.InvoiceId}/cancel",
            new CancelInvoiceRequest { CancelReason = "Omyl" }));

        var stored = await LoadInvoiceAsync(invoice.InvoiceId);
        Assert.That(stored.Status, Is.EqualTo(InvoiceStatus.Sent));
        Assert.That(stored.CancelledAt, Is.Null);
    }

    [Test]
    public async Task Refund_CrashBeforeTheEmailIsStored_KeepsThePaymentPaid()
    {
        var scenario = await _factory.SeedInvoiceScenarioAsync();
        var invoice = await scenario.Organizer.GenerateInvoiceAsync(scenario.ApplicationId);
        var payment = await scenario.Organizer.RecordPaymentAsync(invoice.InvoiceId, invoice.Amount);
        Assert.That(payment.StatusCode, Is.EqualTo(HttpStatusCode.Created), await payment.Content.ReadAsStringAsync());
        _factory.Crash.BeforeWriteTo = scenario.Parent.Email;

        AssertCrashed(await scenario.Organizer.RefundAsync(invoice.InvoiceId));

        Assert.That((await LoadInvoiceAsync(invoice.InvoiceId)).Status, Is.EqualTo(InvoiceStatus.Paid));
        var stored = await _factory.WithDbAsync(db => db.Payments.AsNoTracking().SingleAsync(p => p.InvoiceId == invoice.InvoiceId));
        Assert.That(stored.Status, Is.EqualTo(PaymentStatus.Paid));
        Assert.That(stored.RefundedAt, Is.Null);
    }

    [Test]
    public async Task SendReminder_CrashAfterTheEmailIsStored_StoresNeitherTheEmailNorTheReminderCount()
    {
        var scenario = await _factory.SeedInvoiceScenarioAsync();
        var invoice = await scenario.Organizer.GenerateInvoiceAsync(scenario.ApplicationId);
        await scenario.Organizer.SendInvoiceAsync(invoice.InvoiceId);
        _factory.Crash.AfterWriteTo = scenario.Parent.Email;

        AssertCrashed(await scenario.Organizer.Client.PostAsync($"/api/invoices/{invoice.InvoiceId}/send-reminder", null));

        var stored = await LoadInvoiceAsync(invoice.InvoiceId);
        Assert.That(stored.ReminderCount, Is.Zero);
        Assert.That(stored.LastReminderSentAt, Is.Null);
        Assert.That(await OutboxTemplatesToAsync(scenario.Parent.Email), Is.EqualTo(new[] { "invoice_sent" }));
        Assert.That(await EmailHistoryAsync(scenario.ApplicationId), Is.EqualTo(new[] { "invoice_sent" }));
    }

    private sealed class CountingSignal : IEmailOutboxSignal
    {
        public int Notifications { get; private set; }

        public void Notify() => Notifications++;

        public Task WaitAsync(TimeSpan timeout, CancellationToken cancellationToken) => Task.CompletedTask;
    }

    // An e-mail stored inside the transaction is invisible to the dispatcher until the commit: waking it earlier made
    // it find nothing and sleep until the next poll. The unit of work wakes it once the row is committed.
    [Test]
    public async Task UnitOfWork_CommitsTheEmailWithTheChange_AndWakesTheDispatcherOnlyAfterTheCommit()
    {
        var to = Sessions.UniqueEmail("uow");
        var signal = new CountingSignal();
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TabormatDbContext>();
        var outbox = new OutboxEmailQueueService(db, signal, NullLogger<OutboxEmailQueueService>.Instance);
        var unitOfWork = new UnitOfWork(db, signal);

        var (queued, visibleBeforeCommit, notificationsBeforeCommit) = await unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var stored = await outbox.PublishEmailAsync(new EmailMessage { To = to, Subject = "Předmět", Body = "Tělo" }, ct);
            return (stored, (await OutboxTemplatesToAsync(to)).Count, signal.Notifications);
        });

        Assert.That(queued, Is.True);
        Assert.That(visibleBeforeCommit, Is.Zero, "another connection does not see the uncommitted row");
        Assert.That(notificationsBeforeCommit, Is.Zero, "the dispatcher is not woken before the row is committed");
        Assert.That(signal.Notifications, Is.EqualTo(1));
        Assert.That(await OutboxTemplatesToAsync(to), Has.Count.EqualTo(1));
    }

    /// <summary>Pořadatel, jeho tábor a odeslaná přihláška nového rodiče v zadaném stavu (přímo v DB).</summary>
    private async Task<InvoiceScenario> SeedApplicationAsync(ApplicationStatus status)
    {
        var organizer = await _factory.RegisterOrganizerAsync();
        var parent = await _factory.RegisterParentAsync();
        var campId = await _factory.SeedCampAsync(organizer);
        var applicationId = await _factory.SeedApprovedApplicationAsync(campId, parent, status);
        return new InvoiceScenario(organizer, parent, campId, applicationId);
    }
}
