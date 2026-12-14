using Microsoft.EntityFrameworkCore;
using Npgsql;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Data;
using Tabormat.Infrastructure.Data.Configurations;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests;

/// <summary>
/// The tables of the inbound mail (D-088, D-093) on PostgreSQL: what the mapping stores, the unique indexes behind the
/// deduplication of the processor and what the foreign keys do when a camp, an application or an organizer goes. EF InMemory
/// enforces none of it, so it is checked here.
/// </summary>
public class InboundMailMappingTests
{
    private TabormatApiFactory _factory = null!;

    [OneTimeSetUp]
    public void SetUp() => _factory = new TabormatApiFactory();

    [OneTimeTearDown]
    public void TearDown() => _factory.Dispose();

    private static Guid OrganizerOf(InvoiceScenario scenario) => scenario.Organizer.OrganizerId!.Value;

    private static InboundMessage NewMessage(Guid organizerId) => new()
    {
        Id = Guid.NewGuid(),
        OrganizerId = organizerId,
        Source = InboundMessageSource.Imap,
        Size = 1234,
        RawPath = $"mail/raw/2026/12/{Guid.NewGuid():N}.eml",
        ReceivedAt = DateTime.UtcNow,
    };

    private static InboundEmail NewEmail(InboundMessage message, string? messageId, string? sha = null) => new()
    {
        Id = Guid.NewGuid(),
        OrganizerId = message.OrganizerId,
        InboundMessageId = message.Id,
        Source = message.Source,
        MessageIdHeader = messageId,
        FromAddress = "rodic@example.com",
        FromName = "Rodič",
        Subject = "Dotaz",
        ReceivedAt = message.ReceivedAt,
        RawPath = message.RawPath,
        Size = message.Size,
        RawSha256 = sha ?? Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N"),
    };

    private Task AddAsync(params object[] entities) =>
        _factory.WithDbAsync(async db =>
        {
            db.AddRange(entities);
            await db.SaveChangesAsync();
        });

    private async Task<(InboundMessage Message, InboundEmail Email)> StoreEmailAsync(Guid organizerId, string? messageId, string? sha = null)
    {
        var message = NewMessage(organizerId);
        var email = NewEmail(message, messageId, sha);
        await AddAsync(message, email);
        return (message, email);
    }

    private async Task<string?> SqlStateOfAsync(Func<TabormatDbContext, Task> action)
    {
        try
        {
            await _factory.WithDbAsync(action);
            return null;
        }
        catch (Exception ex) when (ex is DbUpdateException { InnerException: PostgresException } or PostgresException)
        {
            return ((ex as PostgresException) ?? (PostgresException)ex.InnerException!).SqlState;
        }
    }

    private Task<string> SqlValueAsync(FormattableString sql) =>
        _factory.WithDbAsync(db => db.Database.SqlQuery<string>(sql).SingleAsync());

    // ==================== What the mapping stores ====================

    [Test]
    public async Task Message_WithEveryColumn_IsReadBackAsStored()
    {
        var scenario = await _factory.SeedInvoiceScenarioAsync();
        var message = NewMessage(OrganizerOf(scenario));
        await AddAsync(message);

        var stored = await _factory.WithDbAsync(db => db.InboundMessages.AsNoTracking().SingleAsync(m => m.Id == message.Id));

        Assert.Multiple(() =>
        {
            Assert.That(stored.OrganizerId, Is.EqualTo(message.OrganizerId));
            Assert.That(stored.Source, Is.EqualTo(InboundMessageSource.Imap));
            Assert.That(stored.RawPath, Is.EqualTo(message.RawPath));
            Assert.That(stored.Size, Is.EqualTo(1234));
            Assert.That(stored.Status, Is.EqualTo(InboundMessageStatus.Received));
            Assert.That(stored.Attempts, Is.Zero);
            Assert.That(stored.ProcessedAt, Is.Null);
        });
    }

    [Test]
    public async Task Enums_AreStoredAsTheirNames()
    {
        var scenario = await _factory.SeedInvoiceScenarioAsync();
        var message = NewMessage(OrganizerOf(scenario));
        var email = NewEmail(message, "<enums@example.com>");
        email.AssignmentSource = InboundAssignmentSource.Thread;
        email.SenderVerification = SenderVerificationStatus.Unverified;
        await AddAsync(message, email);

        await Assert.MultipleAsync(async () =>
        {
            Assert.That(await SqlValueAsync($"SELECT \"Status\" AS \"Value\" FROM \"InboundMessages\" WHERE \"Id\" = {message.Id}"), Is.EqualTo("Received"));
            Assert.That(await SqlValueAsync($"SELECT \"Source\" AS \"Value\" FROM \"InboundMessages\" WHERE \"Id\" = {message.Id}"), Is.EqualTo("Imap"));
            Assert.That(await SqlValueAsync($"SELECT \"AssignmentSource\" AS \"Value\" FROM \"InboundEmails\" WHERE \"Id\" = {email.Id}"), Is.EqualTo("Thread"));
            Assert.That(await SqlValueAsync($"SELECT \"SenderVerification\" AS \"Value\" FROM \"InboundEmails\" WHERE \"Id\" = {email.Id}"), Is.EqualTo("Unverified"));
        });
    }

    // The detail of the sender check is jsonb, so a later step can query it, and the database refuses what is not JSON.
    [Test]
    public async Task SenderVerificationDetail_IsJsonb_AndAnythingElseIsRefused()
    {
        var scenario = await _factory.SeedInvoiceScenarioAsync();
        var message = NewMessage(OrganizerOf(scenario));
        var email = NewEmail(message, "<json@example.com>");
        email.SenderVerification = SenderVerificationStatus.Verified;
        email.SenderVerificationDetail = """{"spf":{"result":"pass","domain":"example.com"},"dkim":[{"domain":"example.com","result":"pass"}]}""";
        await AddAsync(message, email);

        var spf = await SqlValueAsync($"SELECT \"SenderVerificationDetail\"->'spf'->>'result' AS \"Value\" FROM \"InboundEmails\" WHERE \"Id\" = {email.Id}");
        Assert.That(spf, Is.EqualTo("pass"));

        var other = NewMessage(OrganizerOf(scenario));
        var notJson = NewEmail(other, "<notjson@example.com>");
        notJson.SenderVerificationDetail = "not json";
        Assert.That(await SqlStateOfAsync(db => { db.AddRange(other, notJson); return db.SaveChangesAsync(); }),
            Is.EqualTo(PostgresErrorCodes.InvalidTextRepresentation));
    }

    [Test]
    public async Task Email_WithAttachmentsAndAssignment_IsReadBackWithThem()
    {
        var scenario = await _factory.SeedInvoiceScenarioAsync();
        var message = NewMessage(OrganizerOf(scenario));
        var email = NewEmail(message, "<attachments@example.com>");
        email.CampId = scenario.CampId;
        email.ApplicationId = scenario.ApplicationId;
        email.AssignmentSource = InboundAssignmentSource.Manual;
        email.Attachments =
        [
            new InboundEmailAttachment { Id = Guid.NewGuid(), FileName = "potvrzeni.pdf", ContentType = "application/pdf", Size = 2048, PartIndex = 1 },
            new InboundEmailAttachment { Id = Guid.NewGuid(), FileName = "logo.png", ContentType = "image/png", Size = 64, PartIndex = 2, ContentId = "logo@example.com", IsInline = true },
        ];
        await AddAsync(message, email);

        var stored = await _factory.WithDbAsync(db => db.InboundEmails.AsNoTracking().Include(e => e.Attachments).SingleAsync(e => e.Id == email.Id));

        Assert.Multiple(() =>
        {
            Assert.That(stored.CampId, Is.EqualTo(scenario.CampId));
            Assert.That(stored.ApplicationId, Is.EqualTo(scenario.ApplicationId));
            Assert.That(stored.Attachments.Select(a => (a.PartIndex, a.FileName, a.IsInline, a.ContentId)).OrderBy(a => a.PartIndex),
                Is.EqualTo(new[] { (1, "potvrzeni.pdf", false, (string?)null), (2, "logo.png", true, "logo@example.com") }));
        });
    }

    [Test]
    public async Task MailboxList_IsServedByAnIndexOfTheOrganizerAndTheNewestFirst()
    {
        var definition = await SqlValueAsync($"SELECT indexdef AS \"Value\" FROM pg_indexes WHERE indexname = 'IX_InboundEmails_OrganizerId_ReceivedAt'");

        Assert.That(definition, Does.Contain("(\"OrganizerId\", \"ReceivedAt\" DESC)"));
    }

    // ==================== Deduplication indexes ====================

    [Test]
    public async Task Email_SecondWithTheSameMessageIdInTheSameMailbox_IsRejected()
    {
        var scenario = await _factory.SeedInvoiceScenarioAsync();
        await StoreEmailAsync(OrganizerOf(scenario), "<same@example.com>");
        var message = NewMessage(OrganizerOf(scenario));
        var duplicate = NewEmail(message, "<same@example.com>");

        var error = await SqlStateOfAsync(db => { db.AddRange(message, duplicate); return db.SaveChangesAsync(); });

        Assert.That(error, Is.EqualTo(PostgresErrorCodes.UniqueViolation));
    }

    [Test]
    public async Task Email_TheSameMessageIdInAnotherMailbox_IsAllowed()
    {
        var first = await _factory.SeedInvoiceScenarioAsync();
        var second = await _factory.SeedInvoiceScenarioAsync();
        await StoreEmailAsync(OrganizerOf(first), "<shared@example.com>");
        var message = NewMessage(OrganizerOf(second));

        var error = await SqlStateOfAsync(db => { db.AddRange(message, NewEmail(message, "<shared@example.com>")); return db.SaveChangesAsync(); });

        Assert.That(error, Is.Null);
    }

    [Test]
    public async Task Email_WithoutMessageId_IsDeduplicatedByTheHashOfTheRawMessage()
    {
        var scenario = await _factory.SeedInvoiceScenarioAsync();
        var other = await _factory.SeedInvoiceScenarioAsync();
        var sha = new string('a', 64);
        await StoreEmailAsync(OrganizerOf(scenario), null, sha);

        var sameMailbox = NewMessage(OrganizerOf(scenario));
        var errorSame = await SqlStateOfAsync(db => { db.AddRange(sameMailbox, NewEmail(sameMailbox, null, sha)); return db.SaveChangesAsync(); });
        var otherMailbox = NewMessage(OrganizerOf(other));
        var errorOther = await SqlStateOfAsync(db => { db.AddRange(otherMailbox, NewEmail(otherMailbox, null, sha)); return db.SaveChangesAsync(); });

        Assert.Multiple(() =>
        {
            Assert.That(errorSame, Is.EqualTo(PostgresErrorCodes.UniqueViolation));
            Assert.That(errorOther, Is.Null, "the hash is unique within the mailbox only");
        });
    }

    // The hash index covers only the e-mails without a Message-ID; with one, the Message-ID decides.
    [Test]
    public async Task Email_WithMessageId_IsNotHeldBackByTheHashIndex()
    {
        var scenario = await _factory.SeedInvoiceScenarioAsync();
        var sha = new string('b', 64);
        await StoreEmailAsync(OrganizerOf(scenario), "<one@example.com>", sha);
        var message = NewMessage(OrganizerOf(scenario));

        var error = await SqlStateOfAsync(db => { db.AddRange(message, NewEmail(message, "<two@example.com>", sha)); return db.SaveChangesAsync(); });

        Assert.That(error, Is.Null);
    }

    [Test]
    public async Task Email_ManyWithoutMessageIdAndDifferentHashes_AreAllowed()
    {
        var scenario = await _factory.SeedInvoiceScenarioAsync();
        await StoreEmailAsync(OrganizerOf(scenario), null);
        var message = NewMessage(OrganizerOf(scenario));

        var error = await SqlStateOfAsync(db => { db.AddRange(message, NewEmail(message, null)); return db.SaveChangesAsync(); });

        Assert.That(error, Is.Null, "NULL Message-ID values do not collide in the Message-ID index");
    }

    [Test]
    public async Task Message_SecondEmailOfTheSameMessage_IsRejected()
    {
        var scenario = await _factory.SeedInvoiceScenarioAsync();
        var (message, _) = await StoreEmailAsync(OrganizerOf(scenario), "<first@example.com>");

        var error = await SqlStateOfAsync(db => { db.Add(NewEmail(message, "<second@example.com>")); return db.SaveChangesAsync(); });

        Assert.That(error, Is.EqualTo(PostgresErrorCodes.UniqueViolation));
    }

    [Test]
    public async Task Attachment_SecondRowForTheSamePartOfAnEmail_IsRejected()
    {
        var scenario = await _factory.SeedInvoiceScenarioAsync();
        var (_, email) = await StoreEmailAsync(OrganizerOf(scenario), "<parts@example.com>");
        await AddAsync(new InboundEmailAttachment { Id = Guid.NewGuid(), InboundEmailId = email.Id, FileName = "a.pdf", ContentType = "application/pdf", PartIndex = 3 });

        var error = await SqlStateOfAsync(db =>
        {
            db.Add(new InboundEmailAttachment { Id = Guid.NewGuid(), InboundEmailId = email.Id, FileName = "b.pdf", ContentType = "application/pdf", PartIndex = 3 });
            return db.SaveChangesAsync();
        });

        Assert.That(error, Is.EqualTo(PostgresErrorCodes.UniqueViolation));
    }

    // ==================== Foreign keys ====================

    // A message belongs to the organizer, who exists; there is no queue row for nobody.
    [Test]
    public async Task Message_OfAnOrganizerWhoDoesNotExist_IsRejected()
    {
        var message = NewMessage(Guid.NewGuid());

        var error = await SqlStateOfAsync(db => { db.Add(message); return db.SaveChangesAsync(); });

        Assert.That(error, Is.EqualTo(PostgresErrorCodes.ForeignKeyViolation));
    }

    [Test]
    public async Task DeletingTheCamp_LeavesTheEmailInTheMailbox_WithoutTheCamp()
    {
        var scenario = await _factory.SeedInvoiceScenarioAsync();
        var message = NewMessage(OrganizerOf(scenario));
        var email = NewEmail(message, "<camp@example.com>");
        email.CampId = scenario.CampId;
        await AddAsync(message, email);

        await _factory.WithDbAsync(db => db.Camps.Where(c => c.Id == scenario.CampId).ExecuteDeleteAsync());

        var stored = await _factory.WithDbAsync(db => db.InboundEmails.AsNoTracking().SingleAsync(e => e.Id == email.Id));
        Assert.That(stored.CampId, Is.Null);
    }

    [Test]
    public async Task DeletingTheApplication_LeavesTheEmailInTheMailbox_WithoutTheApplication()
    {
        var scenario = await _factory.SeedInvoiceScenarioAsync();
        var message = NewMessage(OrganizerOf(scenario));
        var email = NewEmail(message, "<application@example.com>");
        email.CampId = scenario.CampId;
        email.ApplicationId = scenario.ApplicationId;
        email.AssignmentSource = InboundAssignmentSource.Manual;
        await AddAsync(message, email);

        await _factory.WithDbAsync(async db =>
        {
            await db.Invoices.Where(i => i.ApplicationId == scenario.ApplicationId).ExecuteDeleteAsync();
            await db.Applications.Where(a => a.Id == scenario.ApplicationId).ExecuteDeleteAsync();
        });

        var stored = await _factory.WithDbAsync(db => db.InboundEmails.AsNoTracking().SingleAsync(e => e.Id == email.Id));
        Assert.Multiple(() =>
        {
            Assert.That(stored.ApplicationId, Is.Null);
            Assert.That(stored.CampId, Is.EqualTo(scenario.CampId), "the camp is still there");
        });
    }

    [Test]
    public async Task DeletingTheQueueRow_DeletesItsEmailAndAttachments()
    {
        var scenario = await _factory.SeedInvoiceScenarioAsync();
        var (message, email) = await StoreEmailAsync(OrganizerOf(scenario), "<queue@example.com>");
        await AddAsync(new InboundEmailAttachment { Id = Guid.NewGuid(), InboundEmailId = email.Id, FileName = "a.pdf", ContentType = "application/pdf", PartIndex = 1 });

        await _factory.WithDbAsync(db => db.InboundMessages.Where(m => m.Id == message.Id).ExecuteDeleteAsync());

        var left = await _factory.WithDbAsync(async db => new[]
        {
            await db.InboundEmails.CountAsync(e => e.Id == email.Id),
            await db.InboundEmailAttachments.CountAsync(a => a.InboundEmailId == email.Id),
        });
        Assert.That(left, Is.EqualTo(new[] { 0, 0 }));
    }

    [Test]
    public async Task DeletingTheEmail_KeepsTheQueueRow()
    {
        var scenario = await _factory.SeedInvoiceScenarioAsync();
        var (message, email) = await StoreEmailAsync(OrganizerOf(scenario), "<keep@example.com>");

        await _factory.WithDbAsync(db => db.InboundEmails.Where(e => e.Id == email.Id).ExecuteDeleteAsync());

        Assert.That(await _factory.WithDbAsync(db => db.InboundMessages.CountAsync(m => m.Id == message.Id)), Is.EqualTo(1));
    }

    // Organizers are anonymized, not deleted, in the application; the cascade is for a database cleaned by hand.
    [Test]
    public async Task DeletingTheOrganizer_DeletesTheWholeMailbox()
    {
        var organizer = await _factory.RegisterOrganizerAsync();
        var (message, email) = await StoreEmailAsync(organizer.OrganizerId!.Value, "<organizer@example.com>");
        var queued = NewMessage(organizer.OrganizerId.Value);
        await AddAsync(queued, new InboundEmailAttachment { Id = Guid.NewGuid(), InboundEmailId = email.Id, FileName = "a.pdf", ContentType = "application/pdf", PartIndex = 1 });

        await _factory.WithDbAsync(async db =>
        {
            await db.OrganizerBillingInfos.Where(b => b.OrganizerId == organizer.OrganizerId).ExecuteDeleteAsync();
            await db.Organizers.Where(o => o.Id == organizer.OrganizerId).ExecuteDeleteAsync();
        });

        var left = await _factory.WithDbAsync(async db => new[]
        {
            await db.InboundMessages.CountAsync(m => m.Id == message.Id || m.Id == queued.Id),
            await db.InboundEmails.CountAsync(e => e.Id == email.Id),
            await db.InboundEmailAttachments.CountAsync(a => a.InboundEmailId == email.Id),
        });
        Assert.That(left, Is.EqualTo(new[] { 0, 0, 0 }));
    }
}
