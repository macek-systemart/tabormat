using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using Tabormat.Application.Models;
using Tabormat.Application.Settings;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Data;
using Tabormat.Infrastructure.MailSending;
using Tabormat.Infrastructure.Services;

namespace Tabormat.Tests.Infrastructure;

/// <summary>
/// gdpr-email#2 / domain#19: e-mail se nesmí ztratit při výpadku SMTP serveru. API ho uloží do outboxu v hlavní DB
/// a dispatcher ho odešle přímo, a smaže ho, až server zprávu přijme; do té doby zůstává v outboxu. Ukládání do outboxu
/// testuje tenhle soubor; dispatcher zabírá zprávy SQL zámkem, který EF InMemory nezná, proto běží jeho testy nad
/// PostgreSQL v <c>Tabormat.Api.IntegrationTests/EmailOutboxDispatcherTests</c> (A18).
/// </summary>
[TestFixture]
public class EmailOutboxTests
{
    private TabormatDbContext _db = null!;
    private Mock<IEmailOutboxSignal> _signal = null!;

    [SetUp]
    public void SetUp()
    {
        _db = new TabormatDbContext(new DbContextOptionsBuilder<TabormatDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        _signal = new Mock<IEmailOutboxSignal>();
    }

    [TearDown]
    public void TearDown() => _db.Dispose();

    private OutboxEmailQueueService CreateQueue() =>
        new(_db, _signal.Object, NullLogger<OutboxEmailQueueService>.Instance);

    private EmailOutboxDispatcher CreateDispatcher(EmailOutboxSettings? settings = null) =>
        new(_db, Mock.Of<IEmailSender>(), Mock.Of<IMailRouteResolver>(), Mock.Of<IEmailEventProcessor>(), Options.Create(settings ?? new EmailOutboxSettings()),
            TimeProvider.System, NullLogger<EmailOutboxDispatcher>.Instance);

    private static EmailMessage Message(string to = "rodic@example.com", int priority = 0) => new()
    {
        MessageId = Guid.NewGuid(),
        TemplateCode = "invoice_sent",
        To = to,
        Subject = "Faktura",
        Body = "<p>Faktura</p>",
        Priority = priority,
        Attachments = [new EmailAttachment { FileName = "faktura.pdf", ContentType = "application/pdf", Base64Content = "JVBERi0=" }]
    };

    [Test]
    public async Task PublishEmailAsync_StoresTheWholeMessageDurably_AndWakesTheDispatcher()
    {
        var message = Message(priority: 1);

        var queued = await CreateQueue().PublishEmailAsync(message);

        Assert.That(queued, Is.True);
        var row = await _db.EmailOutboxMessages.SingleAsync();
        Assert.That(row.MessageId, Is.EqualTo(message.MessageId));
        Assert.That(row.Priority, Is.EqualTo(1));
        Assert.That(row.AttemptCount, Is.Zero);
        var payload = JsonSerializer.Deserialize<EmailMessage>(row.Payload)!;
        Assert.That(payload.To, Is.EqualTo("rodic@example.com"));
        var set = await _db.EmailOutboxAttachmentSets.SingleAsync(s => s.Id == row.AttachmentSetId);
        var attachment = JsonSerializer.Deserialize<List<EmailAttachment>>(set.Payload)!.Single();
        Assert.That(attachment.FileName, Is.EqualTo("faktura.pdf"));
        Assert.That(attachment.Base64Content, Is.EqualTo("JVBERi0="));
        _signal.Verify(s => s.Notify(), Times.Once);
    }

    [Test]
    public async Task PublishEmailAsync_StoresTheOrganizerOnTheRow_AndNoServerOfHisInThePayload()
    {
        var organizerId = Guid.NewGuid();
        var message = Message();
        message.OrganizerId = organizerId;
        message.Transport = new EmailTransport { Host = "smtp.orlici.example", Port = 587, PasswordCipher = "v1.cipher", FromEmail = "tabor@orlici.example" };

        await CreateQueue().PublishEmailAsync(message);

        var row = await _db.EmailOutboxMessages.SingleAsync();
        Assert.Multiple(() =>
        {
            Assert.That(row.OrganizerId, Is.EqualTo(organizerId), "the dispatcher parks and releases by the organizer without reading the payload");
            Assert.That(JsonSerializer.Deserialize<EmailMessage>(row.Payload)!.OrganizerId, Is.EqualTo(organizerId));
            Assert.That(row.Payload, Does.Not.Contain("v1.cipher").And.Not.Contain("smtp.orlici.example"));
            Assert.That(row.AwaitsMailSetup, Is.False);
            Assert.That(row.LeaseToken, Is.Null);
        });
    }

    [Test]
    public async Task PublishEmailAsync_SameAttachmentsForManyRecipients_StoresThemOnce()
    {
        // Bulk e-mail: the same attachments (up to 8 MB) go to every recipient. One copy per outbox row meant
        // ~0.9 GB written to PostgreSQL for 80 recipients.
        var attachments = new List<EmailAttachment>
        {
            new() { FileName = "pokyny.pdf", ContentType = "application/pdf", Base64Content = new string('A', 4096) }
        };
        var queue = CreateQueue();
        for (var i = 0; i < 3; i++)
        {
            var message = Message($"rodic{i}@example.com");
            message.Attachments = attachments;
            await queue.PublishEmailAsync(message);
        }

        Assert.That(_db.ChangeTracker.Entries<EmailOutboxAttachmentSet>(), Is.Empty, "the set is not kept in memory either");
        var rows = await _db.EmailOutboxMessages.ToListAsync();
        var set = await _db.EmailOutboxAttachmentSets.SingleAsync();
        Assert.That(rows, Has.Count.EqualTo(3));
        Assert.That(rows.Select(r => r.AttachmentSetId), Is.All.EqualTo(set.Id));
        Assert.That(rows.Select(r => r.Payload), Has.None.Contains(attachments[0].Base64Content), "payloads do not repeat the attachment");
        Assert.That(attachments[0].Base64Content, Has.Length.EqualTo(4096), "the caller's message is left intact");
    }

    [Test]
    public async Task PublishEmailAsync_DifferentAttachments_AreStoredSeparately_WithoutAttachmentsNoSet()
    {
        var queue = CreateQueue();
        var invoice = Message("a@example.com");
        var other = Message("b@example.com");
        other.Attachments = [new EmailAttachment { FileName = "faktura.pdf", ContentType = "application/pdf", Base64Content = "JVBERi1=" }];
        var plain = Message("c@example.com");
        plain.Attachments = [];

        await queue.PublishEmailAsync(invoice);
        await queue.PublishEmailAsync(other);
        await queue.PublishEmailAsync(plain);

        Assert.That(await _db.EmailOutboxAttachmentSets.CountAsync(), Is.EqualTo(2));
        var plainRow = (await _db.EmailOutboxMessages.ToListAsync())
            .Single(r => JsonSerializer.Deserialize<EmailMessage>(r.Payload)!.To == "c@example.com");
        Assert.That(plainRow.AttachmentSetId, Is.Null);
    }

    [Test]
    public void DefaultMaxAttempts_OutlastsAnSmtpOutageOfAnHour_ButNotOfAWholeDay()
    {
        // Every pending e-mail accumulates attempts while the SMTP server is down; a low limit would turn an outage into lost e-mails, the very thing
        // the outbox exists to prevent. A message that cannot go out for a day is not worth keeping in the queue: it ends as failed and the organizer sees it.
        var settings = new EmailOutboxSettings();
        var dispatcher = CreateDispatcher(settings);

        var total = TimeSpan.Zero;
        for (var attempt = 1; attempt < settings.MaxAttempts; attempt++)
        {
            total += dispatcher.GetRetryDelay(attempt);
        }

        Assert.That(total, Is.GreaterThanOrEqualTo(TimeSpan.FromHours(1)));
        Assert.That(total, Is.LessThan(TimeSpan.FromHours(24)));
    }

    [Test]
    public async Task PublishEmailAsync_AlsoPersistsTheCallersPendingChangesInTheSameSave()
    {
        // The outbox shares the scoped DbContext: a state change still pending in the change tracker is
        // committed atomically with the e-mail.
        var invoiceLikeEntity = new HealthInsuranceCompany { Id = Guid.NewGuid(), Code = "999", Name = "Testovací pojišťovna" };
        _db.HealthInsuranceCompanies.Add(invoiceLikeEntity);

        await CreateQueue().PublishEmailAsync(Message());

        Assert.That(_db.Entry(invoiceLikeEntity).State, Is.EqualTo(EntityState.Unchanged));
        Assert.That(await _db.EmailOutboxMessages.CountAsync(), Is.EqualTo(1));
    }

    [Test]
    public async Task PublishEmailAsync_ManyMessages_LeavesNoOutboxRowInTheChangeTracker()
    {
        // Bulk e-mail: one row per recipient, each with the whole Base64 attachment in its payload. A row kept in the
        // request's change tracker would keep its payload in memory until the request ends.
        var queue = CreateQueue();
        for (var i = 0; i < 5; i++)
        {
            await queue.PublishEmailAsync(Message($"rodic{i}@example.com"));
        }

        Assert.That(_db.ChangeTracker.Entries<EmailOutboxMessage>(), Is.Empty);
        Assert.That(await _db.EmailOutboxMessages.CountAsync(), Is.EqualTo(5));
    }

    [Test]
    public async Task PublishEmailAsync_CancelledRequest_StillStoresTheEmail()
    {
        using var aborted = new CancellationTokenSource();
        await aborted.CancelAsync();

        var queued = await CreateQueue().PublishEmailAsync(Message(), aborted.Token);

        Assert.That(queued, Is.True);
        Assert.That(await _db.EmailOutboxMessages.CountAsync(), Is.EqualTo(1));
    }

    [Test]
    public async Task PublishEmailAsync_WithoutRecipient_IsNotQueued()
    {
        var queued = await CreateQueue().PublishEmailAsync(Message(to: " "));

        Assert.That(queued, Is.False);
        Assert.That(await _db.EmailOutboxMessages.CountAsync(), Is.Zero);
    }

    [Test]
    public async Task PublishEmailAsync_ToDeletedAccount_IsNotQueued()
    {
        // gdpr-email#13: a deleted (anonymized) parent may still have an old application with an unpaid invoice.
        var queued = await CreateQueue().PublishEmailAsync(Message(to: AnonymizedAccount.EmailFor(Guid.NewGuid())));

        Assert.That(queued, Is.False);
        Assert.That(await _db.EmailOutboxMessages.CountAsync(), Is.Zero);
    }

    [Test]
    public void GetRetryDelay_GrowsExponentially_UpToTheCap()
    {
        var dispatcher = CreateDispatcher();

        Assert.That(dispatcher.GetRetryDelay(1), Is.EqualTo(TimeSpan.FromSeconds(2)));
        Assert.That(dispatcher.GetRetryDelay(5), Is.EqualTo(TimeSpan.FromSeconds(32)));
        Assert.That(dispatcher.GetRetryDelay(30), Is.EqualTo(TimeSpan.FromSeconds(300)));
    }
}
