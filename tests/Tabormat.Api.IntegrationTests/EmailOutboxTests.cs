using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Application.Settings;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Data;
using Tabormat.Infrastructure.MailSending;
using Tabormat.Infrastructure.Services;
using Tabormat.Shared.DTOs;

namespace Tabormat.Api.IntegrationTests;

// gdpr-email#2 / #15: API e-maily neposílá přímo v požadavku (výpadek SMTP serveru by je tiše zahodil), ale
// ukládá je do outboxu v PostgreSQL; dispatcher je odešle a do přijetí SMTP serverem je drží.
public class EmailOutboxTests
{
    private OutboxApiFactory _factory = null!;

    [OneTimeSetUp]
    public void SetUp() => _factory = new OutboxApiFactory();

    [OneTimeTearDown]
    public void TearDown() => _factory.Dispose();

    /// <summary>Stejná pipeline jako <see cref="TabormatApiFactory"/>, ale se skutečným outboxem místo záznamníku.</summary>
    private sealed class OutboxApiFactory : TabormatApiFactory
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IEmailQueueService>();
                services.AddScoped<IEmailQueueService, OutboxEmailQueueService>();
            });
        }
    }

    /// <summary>The SMTP server of the test: takes every message, or refuses it all.</summary>
    private sealed class FakeSender(bool accepts, string? refusedAddress = null) : IEmailSender
    {
        public List<EmailMessage> Sent { get; } = [];

        public Task<EmailSendResult> SendAsync(EmailMessage message, CancellationToken cancellationToken = default)
        {
            if (!accepts || message.To == refusedAddress)
            {
                throw new IOException("connection refused");
            }

            Sent.Add(message);
            return Task.FromResult(new EmailSendResult(EmailRoute.Instance));
        }
    }

    /// <summary>The instance has an SMTP server, no organizer has an own one (the mail settings are not what these tests are about).</summary>
    private sealed class InstanceRoutes : IMailRouteResolver
    {
        public bool InstanceConfigured => true;

        public Task<MailRoute?> ResolveAsync(Guid? organizerId, CancellationToken cancellationToken) =>
            Task.FromResult<MailRoute?>(new MailRoute(EmailRoute.Instance));

        public Task<IReadOnlyList<Guid>> OrganizersWithOwnSmtpAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<Guid>>([]);

        public Task<Guid?> SystemMailOrganizerAsync(CancellationToken cancellationToken) => Task.FromResult<Guid?>(null);
    }

    private async Task<List<(Guid RowId, EmailMessage Message, int Priority, int Attempts)>> OutboxRowsToAsync(string email)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TabormatDbContext>();
        var rows = await db.EmailOutboxMessages.AsNoTracking().ToListAsync();
        return rows
            .Select(r => (r.Id, JsonSerializer.Deserialize<EmailMessage>(r.Payload)!, r.Priority, r.AttemptCount))
            .Where(r => r.Item2.To == email)
            .ToList();
    }

    /// <summary>
    /// Forgot-password only stores the request and answers at once (PasswordResetRequestBackgroundService stores the
    /// e-mail later, so the response does not reveal whether the account exists): wait until the outbox has the rows.
    /// </summary>
    private async Task<List<(Guid RowId, EmailMessage Message, int Priority, int Attempts)>> WaitForOutboxRowsToAsync(
        string email, int count)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (true)
        {
            var rows = await OutboxRowsToAsync(email);
            if (rows.Count >= count || DateTime.UtcNow > deadline)
            {
                return rows;
            }
            await Task.Delay(50);
        }
    }

    private async Task<int> DispatchAsync(IEmailSender sender)
    {
        using var scope = _factory.Services.CreateScope();
        var dispatcher = new EmailOutboxDispatcher(
            scope.ServiceProvider.GetRequiredService<TabormatDbContext>(),
            sender,
            new InstanceRoutes(),
            scope.ServiceProvider.GetRequiredService<IEmailEventProcessor>(),
            Options.Create(new EmailOutboxSettings { BatchSize = 1000 }),
            TimeProvider.System,
            NullLogger<EmailOutboxDispatcher>.Instance);
        return await dispatcher.DispatchPendingAsync(CancellationToken.None);
    }

    [Test]
    public async Task ForgotPassword_StoresHighPriorityEmailInOutbox_AndKeepsItUntilTheServerTakesIt()
    {
        var parent = await _factory.RegisterParentAsync();

        var response = await _factory.CreateClient().PostAsJsonAsync("/api/auth/forgot-password",
            new ForgotPasswordRequest { Email = parent.Email });
        Assert.That((int)response.StatusCode, Is.InRange(200, 299));

        var rows = await WaitForOutboxRowsToAsync(parent.Email, 1);
        Assert.That(rows, Has.Count.EqualTo(1));
        Assert.That(rows[0].Message.TemplateCode, Is.EqualTo("password-reset"));
        Assert.That(rows[0].Priority, Is.EqualTo(1), "password reset is sent before the bulk e-mails");

        // SMTP server down: the e-mail stays in the outbox (formerly it was dropped and the API still answered 200).
        await DispatchAsync(new FakeSender(accepts: false));
        var afterFailure = await OutboxRowsToAsync(parent.Email);
        Assert.That(afterFailure, Has.Count.EqualTo(1));
        Assert.That(afterFailure[0].Attempts, Is.EqualTo(1));

        // The server is back: once due, the message is sent with the same MessageId and removed.
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<TabormatDbContext>();
            var row = await db.EmailOutboxMessages.SingleAsync(r => r.Id == afterFailure[0].RowId);
            row.NextAttemptAt = DateTime.UtcNow.AddSeconds(-1);
            await db.SaveChangesAsync();
        }
        var sender = new FakeSender(accepts: true);
        await DispatchAsync(sender);

        Assert.That(sender.Sent.Select(m => m.MessageId), Does.Contain(rows[0].Message.MessageId));
        Assert.That(await OutboxRowsToAsync(parent.Email), Is.Empty);
    }

    [Test]
    public async Task BulkEmail_StoresTheAttachmentOnce_AndEveryRecipientGetsIt()
    {
        // gdpr-email#2: an 8 MB attachment used to be stored once per recipient (~0.9 GB for 80 recipients).
        var organizer = await _factory.RegisterOrganizerAsync();
        var parents = new List<ApiSession>();
        for (var i = 0; i < 3; i++)
        {
            parents.Add(await _factory.RegisterParentAsync());
        }
        var applicationIds = new List<Guid>();
        Guid campId;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<TabormatDbContext>();
            var now = DateTime.UtcNow;
            var camp = new Camp
            {
                Id = Guid.NewGuid(), OrganizerId = organizer.OrganizerId!.Value, Name = "Outbox tábor", Capacity = 30,
                Price = 1490m, StartDate = now.AddDays(30), EndDate = now.AddDays(37), CreatedAt = now, UpdatedAt = now
            };
            db.Camps.Add(camp);
            foreach (var parent in parents)
            {
                var application = new Tabormat.Domain.Entities.Application
                {
                    Id = Guid.NewGuid(), CampId = camp.Id, ParentId = parent.UserId, Status = Tabormat.Shared.Enums.ApplicationStatus.Approved,
                    SubmittedAt = now, CreatedAt = now, UpdatedAt = now
                };
                db.Applications.Add(application);
                applicationIds.Add(application.Id);
            }
            await db.SaveChangesAsync();
            campId = camp.Id;
        }
        var pdf = new byte[256 * 1024];
        Random.Shared.NextBytes(pdf);
        using var form = new MultipartFormDataContent
        {
            { new StringContent("Pokyny k táboru"), "Subject" },
            { new StringContent("V příloze posíláme pokyny."), "Body" }
        };
        foreach (var id in applicationIds)
        {
            form.Add(new StringContent(id.ToString()), "ApplicationIds");
        }
        var file = new ByteArrayContent(pdf);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        form.Add(file, "attachments", "pokyny.pdf");

        var response = await organizer.Client.PostAsync($"/api/camps/{campId}/participants/bulk-email", form);
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Accepted), await response.Content.ReadAsStringAsync());

        var base64 = Convert.ToBase64String(pdf);
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<TabormatDbContext>();
            var recipients = parents.Select(p => p.Email).ToList();
            var rows = (await db.EmailOutboxMessages.AsNoTracking().ToListAsync())
                .Where(r => recipients.Contains(JsonSerializer.Deserialize<EmailMessage>(r.Payload)!.To))
                .ToList();
            Assert.That(rows, Has.Count.EqualTo(3));
            Assert.That(rows.Select(r => r.AttachmentSetId).Distinct().Count(), Is.EqualTo(1), "one stored copy of the attachment");
            Assert.That(rows.Select(r => JsonSerializer.Deserialize<EmailMessage>(r.Payload)!.Attachments), Is.All.Empty);
            Assert.That(rows.Select(r => r.Payload.Length), Is.All.LessThan(10_000), "the payloads do not repeat the attachment");
            var set = await db.EmailOutboxAttachmentSets.AsNoTracking().SingleAsync(s => s.Id == rows[0].AttachmentSetId);
            Assert.That(JsonSerializer.Deserialize<List<EmailAttachment>>(set.Payload)!.Single().Base64Content, Is.EqualTo(base64));
        }

        var sender = new FakeSender(accepts: true);
        await DispatchAsync(sender);

        foreach (var parent in parents)
        {
            var delivered = sender.Sent.Single(m => m.To == parent.Email);
            Assert.That(delivered.Attachments.Single().FileName, Is.EqualTo("pokyny.pdf"));
            Assert.That(delivered.Attachments.Single().Base64Content, Is.EqualTo(base64));
        }
    }

    [Test]
    public async Task BulkEmail_FailedAccountCopy_RetriesOnlyThatDeliveryWithItsAttachment()
    {
        var organizer = await _factory.RegisterOrganizerAsync();
        var parent = await _factory.RegisterParentAsync();
        var campId = await _factory.SeedCampAsync(organizer);
        var id = await _factory.SeedApprovedApplicationAsync(campId, parent);
        var contact = Sessions.UniqueEmail("contact");
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<TabormatDbContext>();
            db.ParentProfiles.Add(new ParentProfile { UserId = parent.UserId, ContactEmail = contact, CopyToAccount = true });
            await db.SaveChangesAsync();
        }
        using var form = new MultipartFormDataContent
        {
            { new StringContent("Pokyny"), "Subject" },
            { new StringContent("V příloze posíláme pokyny."), "Body" },
            { new StringContent(id.ToString()), "ApplicationIds" },
            { new ByteArrayContent([1, 2, 3]) { Headers = { ContentType = new MediaTypeHeaderValue("application/pdf") } }, "attachments", "pokyny.pdf" },
        };
        var response = await organizer.Client.PostAsync($"/api/camps/{campId}/participants/bulk-email", form);
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Accepted), await response.Content.ReadAsStringAsync());
        Assert.That((await response.Content.ReadFromJsonAsync<BulkEmailResponse>())!.RecipientCount, Is.EqualTo(1));
        var first = new FakeSender(true, parent.Email);
        await DispatchAsync(first);
        var original = first.Sent.Single(m => m.To == contact);
        Assert.That(await OutboxRowsToAsync(contact), Is.Empty);
        var copy = (await OutboxRowsToAsync(parent.Email)).Single();
        Assert.That(copy.Message.MessageId, Is.Not.EqualTo(original.MessageId));
        Assert.That(copy.Attempts, Is.EqualTo(1));
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<TabormatDbContext>();
            var row = await db.EmailOutboxMessages.SingleAsync(r => r.Id == copy.RowId);
            row.NextAttemptAt = DateTime.UtcNow.AddSeconds(-1);
            await db.SaveChangesAsync();
        }
        var retry = new FakeSender(true);
        await DispatchAsync(retry);
        Assert.That(retry.Sent.Any(m => m.To == contact), Is.False);
        var delivered = retry.Sent.Single(m => m.To == parent.Email);
        Assert.That(delivered.MessageId, Is.EqualTo(copy.Message.MessageId));
        Assert.That(delivered.Attachments.Single().Base64Content, Is.EqualTo(original.Attachments.Single().Base64Content));
    }

    [Test]
    public async Task ForgotPassword_UnknownEmail_StoresNothing()
    {
        var email = Sessions.UniqueEmail("nobody");

        var response = await _factory.CreateClient().PostAsJsonAsync("/api/auth/forgot-password",
            new ForgotPasswordRequest { Email = email });

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        // The request is processed in the background: only once it is done does "no e-mail" mean anything.
        await PasswordResetRequestTests.WaitUntilProcessedAsync(_factory, email);
        Assert.That(await OutboxRowsToAsync(email), Is.Empty);
    }

    // domain#19: the invoice becomes Sent (and the e-mail history says so) only when its e-mail is in the outbox.

    [Test]
    public async Task SendInvoice_ToADeletedParentAccount_Returns400AndLeavesTheInvoiceUnsent()
    {
        var scenario = await _factory.SeedInvoiceScenarioAsync();
        var invoice = await scenario.Organizer.GenerateInvoiceAsync(scenario.ApplicationId);
        var statusBefore = await _factory.WithDbAsync(db =>
            db.Invoices.AsNoTracking().Where(i => i.Id == invoice.InvoiceId).Select(i => i.Status).SingleAsync());
        // The outbox refuses the anonymized address of a deleted account.
        var deletedAddress = AnonymizedAccount.EmailFor(scenario.Parent.UserId);
        await _factory.WithDbAsync(async db =>
        {
            var parent = await db.Users.SingleAsync(u => u.Id == scenario.Parent.UserId);
            parent.Email = deletedAddress;
            await db.SaveChangesAsync();
        });

        var response = await scenario.Organizer.Client.PostAsync($"/api/invoices/{invoice.InvoiceId}/send", null);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await response.ErrorAsync(),
            Is.EqualTo("Rodiči nelze odeslat e-mail: jeho účet byl smazán nebo nemá platnou e-mailovou adresu."));
        var stored = await _factory.WithDbAsync(db => db.Invoices.AsNoTracking().SingleAsync(i => i.Id == invoice.InvoiceId));
        Assert.That(stored.Status, Is.EqualTo(statusBefore));
        Assert.That(stored.SentAt, Is.Null);
        Assert.That(await _factory.WithDbAsync(db => db.ApplicationEmailLogs.AnyAsync(l =>
            l.ApplicationId == scenario.ApplicationId && l.TemplateCode == "invoice_sent")), Is.False);
        Assert.That(await OutboxRowsToAsync(deletedAddress), Is.Empty);
    }

    [Test]
    public async Task SendInvoice_StoresTheEmailInTheOutbox_AndMarksTheInvoiceSent()
    {
        var scenario = await _factory.SeedInvoiceScenarioAsync();
        var invoice = await scenario.Organizer.GenerateInvoiceAsync(scenario.ApplicationId);

        var response = await scenario.Organizer.Client.PostAsync($"/api/invoices/{invoice.InvoiceId}/send", null);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
        var stored = await _factory.WithDbAsync(db => db.Invoices.AsNoTracking().SingleAsync(i => i.Id == invoice.InvoiceId));
        Assert.That(stored.Status, Is.EqualTo(Tabormat.Shared.Enums.InvoiceStatus.Sent));
        Assert.That(stored.SentAt, Is.Not.Null);
        var rows = await OutboxRowsToAsync(scenario.Parent.Email);
        Assert.That(rows.Select(r => r.Message.TemplateCode), Is.EqualTo(new[] { "invoice_sent" }));
        Assert.That(await _factory.WithDbAsync(db => db.ApplicationEmailLogs.CountAsync(l =>
            l.ApplicationId == scenario.ApplicationId && l.TemplateCode == "invoice_sent")), Is.EqualTo(1));
    }
}
