using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Application.Models;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Services;
using Tabormat.Shared.Enums;

using CampApplication = Tabormat.Domain.Entities.Application;

namespace Tabormat.Api.IntegrationTests;

/// <summary>
/// What a delivery event of the outbox dispatcher does to the database (D-097) on PostgreSQL: the status and the provider id of the e-mail history, the
/// failure of the organizer's own SMTP into its settings, and the rules that make the order and the repetition of events harmless.
/// </summary>
public class EmailEventProcessorTests
{
    private static readonly DateTime Verified = new(2026, 12, 2, 8, 0, 0, DateTimeKind.Utc);
    private static readonly DateTimeOffset After = new(2026, 12, 2, 9, 0, 0, TimeSpan.Zero);

    private TabormatApiFactory _factory = null!;
    private ApiSession _parent = null!;

    [OneTimeSetUp]
    public async Task SetUp()
    {
        _factory = new TabormatApiFactory();
        _parent = await _factory.RegisterParentAsync();
    }

    [OneTimeTearDown]
    public void TearDown() => _factory.Dispose();

    /// <summary>An organizer with verified own SMTP settings and an application with one e-mail in its history.</summary>
    private sealed record Seed(Guid OrganizerId, Guid ApplicationId, Guid MessageId);

    private async Task<Seed> SeedAsync(bool withSettings = true, DateTime? verifiedAt = null, DateTime? updatedAt = null)
    {
        var organizer = await _factory.RegisterOrganizerAsync();
        var organizerId = organizer.OrganizerId!.Value;
        var messageId = Guid.NewGuid();
        var applicationId = await _factory.WithDbAsync(async db =>
        {
            var now = DateTime.UtcNow;
            var camp = new Camp
            {
                Id = Guid.NewGuid(), OrganizerId = organizerId, Name = "IT tábor", Capacity = 30, Price = 3490m,
                StartDate = now.AddDays(30), EndDate = now.AddDays(37), IsRegistrationOpen = true, CreatedAt = now, UpdatedAt = now
            };
            var application = new CampApplication
            {
                Id = Guid.NewGuid(), CampId = camp.Id, ParentId = _parent.UserId, Status = ApplicationStatus.Approved,
                SubmittedAt = now, CreatedAt = now, UpdatedAt = now
            };
            db.Camps.Add(camp);
            db.Applications.Add(application);
            db.ApplicationEmailLogs.Add(Log(application.Id, messageId));
            if (withSettings)
            {
                db.OrganizerMailSettings.Add(new OrganizerMailSettings
                {
                    Id = Guid.NewGuid(), OrganizerId = organizerId, Host = "smtp.orlici.example", Port = 587,
                    OwnFromEmail = "tabor@orlici.example", VerifiedAt = verifiedAt ?? Verified, UpdatedAt = updatedAt ?? Verified
                });
            }

            await db.SaveChangesAsync();
            return application.Id;
        });
        return new Seed(organizerId, applicationId, messageId);
    }

    private static ApplicationEmailLog Log(Guid applicationId, Guid messageId) => new()
    {
        Id = Guid.NewGuid(), ApplicationId = applicationId, Subject = "Přihláška schválena", BodyPreview = "text",
        EmailType = ApplicationEmailType.System, SentAt = DateTime.UtcNow, EmailMessageId = messageId
    };

    private static EmailEvent Event(Guid messageId, EmailEventStatus status, string? category = null, string? providerId = null, DateTimeOffset? at = null,
        Guid? organizerId = null) => new()
    {
        MessageId = messageId, CorrelationId = Guid.NewGuid(), Status = status, Category = category, ProviderMessageId = providerId, OccurredAt = at ?? After,
        OrganizerId = organizerId
    };

    private async Task ProcessAsync(params EmailEvent[] events)
    {
        foreach (var emailEvent in events)
        {
            using var scope = _factory.Services.CreateScope();
            await scope.ServiceProvider.GetRequiredService<IEmailEventProcessor>().ProcessAsync(emailEvent);
        }
    }

    private Task<List<(EmailDeliveryStatus Status, string? ProviderId)>> LogsAsync(Guid messageId) =>
        _factory.WithDbAsync(async db => (await db.ApplicationEmailLogs.AsNoTracking().Where(l => l.EmailMessageId == messageId).ToListAsync())
            .Select(l => (l.DeliveryStatus, l.ProviderMessageId)).ToList());

    private Task<OrganizerMailSettings?> SettingsAsync(Guid organizerId) =>
        _factory.WithDbAsync(db => db.OrganizerMailSettings.AsNoTracking().SingleOrDefaultAsync(s => s.OrganizerId == organizerId));

    // ==================== the e-mail history ====================

    [Test]
    public async Task ADeliveredEmail_SetsTheStatusAndTheProviderId_AndTouchesNoSettings()
    {
        var seed = await SeedAsync();

        await ProcessAsync(Event(seed.MessageId, EmailEventStatus.Sent, providerId: "0102018e1b2c3d4e-000000"));

        Assert.That(await LogsAsync(seed.MessageId), Is.EqualTo(new[] { (EmailDeliveryStatus.Sent, (string?)"0102018e1b2c3d4e-000000") }));
        var settings = await SettingsAsync(seed.OrganizerId);
        Assert.That(settings!.LastFailureAt, Is.Null);
        Assert.That(settings.UpdatedAt, Is.EqualTo(Verified));
    }

    // Phase 6: the public demo kept the e-mail instead of sending it. The history says so; the banner of the own SMTP neither rises nor clears, the e-mail
    // went through no server of the organizer.
    [Test]
    public async Task AnEmailTheDemoKept_SetsTheDemoStatus_AndLeavesTheBannerOfTheOwnServerAlone()
    {
        var seed = await SeedAsync();
        await ProcessAsync(Event(seed.MessageId, EmailEventStatus.AttemptFailed, EmailEventCategories.Timeout, at: After.AddMinutes(-5)));
        var before = await SettingsAsync(seed.OrganizerId);

        await ProcessAsync(Event(seed.MessageId, EmailEventStatus.CapturedInDemo, organizerId: seed.OrganizerId));

        var after = await SettingsAsync(seed.OrganizerId);
        var logs = await LogsAsync(seed.MessageId);
        Assert.Multiple(() =>
        {
            Assert.That(logs, Is.EqualTo(new[] { (EmailDeliveryStatus.Demo, (string?)null) }));
            Assert.That(before!.LastFailureCategory, Is.EqualTo(EmailEventCategories.Timeout), "the banner was up before");
            Assert.That(after!.LastFailureAt, Is.EqualTo(before.LastFailureAt));
            Assert.That(after.LastFailureCategory, Is.EqualTo(before.LastFailureCategory));
        });
    }

    [Test]
    public async Task ABulkEmail_UpdatesEveryRowThatCarriesItsId()
    {
        var seed = await SeedAsync();
        await _factory.WithDbAsync(async db =>
        {
            db.ApplicationEmailLogs.Add(Log(seed.ApplicationId, seed.MessageId));
            db.ApplicationEmailLogs.Add(Log(seed.ApplicationId, Guid.NewGuid()));
            await db.SaveChangesAsync();
        });

        await ProcessAsync(Event(seed.MessageId, EmailEventStatus.SentViaOwnSmtp));

        var rows = await LogsAsync(seed.MessageId);
        Assert.That(rows, Has.Count.EqualTo(2));
        Assert.That(rows, Has.All.Matches<(EmailDeliveryStatus Status, string? ProviderId)>(r => r.Status == EmailDeliveryStatus.SentViaOwnSmtp));
        var untouched = await _factory.WithDbAsync(db => db.ApplicationEmailLogs.CountAsync(l =>
            l.ApplicationId == seed.ApplicationId && l.EmailMessageId != seed.MessageId && l.DeliveryStatus == EmailDeliveryStatus.Queued));
        Assert.That(untouched, Is.EqualTo(1));
    }

    [Test]
    public async Task AnEventOfAnEmailWithoutHistory_SystemAndAccountEmail_ChangesNothingAndDoesNotFail()
    {
        var seed = await SeedAsync();

        await ProcessAsync(
            Event(Guid.NewGuid(), EmailEventStatus.AttemptFailed, EmailEventCategories.AuthenticationFailed),
            Event(Guid.NewGuid(), EmailEventStatus.Failed, EmailEventCategories.RetriesExhausted));

        Assert.That((await SettingsAsync(seed.OrganizerId))!.LastFailureAt, Is.Null, "the e-mail of another message never reaches this organizer");
        Assert.That(await LogsAsync(seed.MessageId), Is.EqualTo(new[] { (EmailDeliveryStatus.Queued, (string?)null) }));
    }

    [Test]
    public async Task AnUnusableEvent_IsIgnored()
    {
        var seed = await SeedAsync();

        await ProcessAsync(
            Event(Guid.Empty, EmailEventStatus.Sent),
            Event(seed.MessageId, (EmailEventStatus)42));

        Assert.That(await LogsAsync(seed.MessageId), Is.EqualTo(new[] { (EmailDeliveryStatus.Queued, (string?)null) }));
    }

    [TestCase("has space")]
    [TestCase("<script>alert(1)</script>")]
    [TestCase("")]
    public async Task AProviderIdThatIsNotAnId_IsNotStored_ButTheStatusIs(string providerId)
    {
        var seed = await SeedAsync();

        await ProcessAsync(Event(seed.MessageId, EmailEventStatus.Sent, providerId: providerId));

        Assert.That(await LogsAsync(seed.MessageId), Is.EqualTo(new[] { (EmailDeliveryStatus.Sent, (string?)null) }));
    }

    [Test]
    public async Task ALaterEventWithoutAProviderId_KeepsTheOneThatIsStored()
    {
        var seed = await SeedAsync();

        await ProcessAsync(Event(seed.MessageId, EmailEventStatus.Sent, providerId: "abc-123"), Event(seed.MessageId, EmailEventStatus.Sent));

        Assert.That(await LogsAsync(seed.MessageId), Is.EqualTo(new[] { (EmailDeliveryStatus.Sent, (string?)"abc-123") }));
    }

    [Test]
    public async Task TheSameEventTwice_LeavesTheSameState()
    {
        var seed = await SeedAsync();
        var emailEvent = Event(seed.MessageId, EmailEventStatus.AttemptFailed, EmailEventCategories.Timeout, "id-1");

        await ProcessAsync(emailEvent);
        var once = (await LogsAsync(seed.MessageId), await SettingsAsync(seed.OrganizerId));
        await ProcessAsync(emailEvent);
        var twice = (await LogsAsync(seed.MessageId), await SettingsAsync(seed.OrganizerId));

        Assert.That(twice.Item1, Is.EqualTo(once.Item1));
        Assert.That(twice.Item2!.LastFailureAt, Is.EqualTo(once.Item2!.LastFailureAt));
        Assert.That(twice.Item2.LastFailureCategory, Is.EqualTo(once.Item2.LastFailureCategory));
    }

    // ==================== the failure of the own SMTP ====================

    [Test]
    public async Task AnAttemptOfTheOwnServerThatFailed_RaisesTheFailure_WithTheCategory_AndKeepsTheVerification()
    {
        var seed = await SeedAsync();

        await ProcessAsync(Event(seed.MessageId, EmailEventStatus.AttemptFailed, EmailEventCategories.AuthenticationFailed));

        var settings = await SettingsAsync(seed.OrganizerId);
        Assert.Multiple(() =>
        {
            Assert.That(settings!.LastFailureCategory, Is.EqualTo(EmailEventCategories.AuthenticationFailed));
            Assert.That(settings.LastFailureAt, Is.EqualTo(After.UtcDateTime));
            Assert.That(settings.LastFailureAt!.Value.Kind, Is.EqualTo(DateTimeKind.Utc));
            Assert.That(settings.VerifiedAt, Is.EqualTo(Verified), "the banner is raised, the settings are not touched otherwise");
        });
        Assert.That((await LogsAsync(seed.MessageId)).Single().Status, Is.EqualTo(EmailDeliveryStatus.Queued), "an attempt that will be repeated is not the end of the e-mail");
    }

    [TestCase("bad category!", "Unknown")]
    [TestCase(null, "Unknown")]
    [TestCase("SomethingFromANewerWorker", "SomethingFromANewerWorker")]
    public async Task AnAttemptWithAnOddCategory_IsRecordedAsASafeText(string? category, string expected)
    {
        var seed = await SeedAsync();

        await ProcessAsync(Event(seed.MessageId, EmailEventStatus.AttemptFailed, category));

        Assert.That((await SettingsAsync(seed.OrganizerId))!.LastFailureCategory, Is.EqualTo(expected));
    }

    [Test]
    public async Task AFailedEmailThatNamesTheOwnServer_RaisesTheFailure()
    {
        var seed = await SeedAsync();

        await ProcessAsync(Event(seed.MessageId, EmailEventStatus.Failed, EmailEventCategories.ConnectionFailed));

        var settings = await SettingsAsync(seed.OrganizerId);
        Assert.That(settings!.LastFailureCategory, Is.EqualTo(EmailEventCategories.ConnectionFailed));
        Assert.That((await LogsAsync(seed.MessageId)).Single().Status, Is.EqualTo(EmailDeliveryStatus.Failed));
    }

    [TestCase(EmailEventCategories.RecipientRejected)]
    [TestCase(EmailEventCategories.MessageRejected)]
    [TestCase(EmailEventCategories.InvalidMessage)]
    [TestCase(EmailEventCategories.RetriesExhausted)]
    [TestCase(EmailEventCategories.Unknown)]
    [TestCase("SomethingFromANewerWorker")]
    [TestCase(null)]
    public async Task AFailedEmailThatSaysNothingAboutTheOwnServer_OnlyMarksTheHistory(string? category)
    {
        var seed = await SeedAsync();

        await ProcessAsync(Event(seed.MessageId, EmailEventStatus.Failed, category));

        Assert.That((await SettingsAsync(seed.OrganizerId))!.LastFailureAt, Is.Null, "a bad recipient is not a bad server");
        Assert.That((await LogsAsync(seed.MessageId)).Single().Status, Is.EqualTo(EmailDeliveryStatus.Failed));
    }

    [Test]
    public async Task AnEventThatHappenedBeforeTheOrganizerVerifiedTheServer_IsOldNews_ForTheSettings()
    {
        var seed = await SeedAsync(verifiedAt: After.UtcDateTime.AddMinutes(30), updatedAt: Verified);

        await ProcessAsync(Event(seed.MessageId, EmailEventStatus.Failed, EmailEventCategories.Timeout));

        Assert.That((await SettingsAsync(seed.OrganizerId))!.LastFailureAt, Is.Null);
        Assert.That((await LogsAsync(seed.MessageId)).Single().Status, Is.EqualTo(EmailDeliveryStatus.Failed), "the history still learns what happened");
    }

    [Test]
    public async Task AnEventThatHappenedBeforeTheOrganizerSavedTheSettings_IsOldNews()
    {
        var seed = await SeedAsync(updatedAt: After.UtcDateTime.AddMinutes(30));

        await ProcessAsync(Event(seed.MessageId, EmailEventStatus.AttemptFailed, EmailEventCategories.Timeout));

        Assert.That((await SettingsAsync(seed.OrganizerId))!.LastFailureAt, Is.Null);
    }

    [Test]
    public async Task AnOlderFailure_DoesNotOverwriteANewerOne()
    {
        var seed = await SeedAsync();
        var second = Guid.NewGuid();
        await _factory.WithDbAsync(async db =>
        {
            db.ApplicationEmailLogs.Add(Log(seed.ApplicationId, second));
            await db.SaveChangesAsync();
        });

        await ProcessAsync(
            Event(second, EmailEventStatus.AttemptFailed, EmailEventCategories.TlsFailed, at: After.AddMinutes(10)),
            Event(seed.MessageId, EmailEventStatus.AttemptFailed, EmailEventCategories.Timeout, at: After));

        var settings = await SettingsAsync(seed.OrganizerId);
        Assert.That(settings!.LastFailureCategory, Is.EqualTo(EmailEventCategories.TlsFailed));
        Assert.That(settings.LastFailureAt, Is.EqualTo(After.UtcDateTime.AddMinutes(10)));
    }

    [Test]
    public async Task ADeliveryThroughTheOwnServer_ClearsTheFailureThatIsNotNewerThanIt()
    {
        var seed = await SeedAsync();
        await ProcessAsync(Event(seed.MessageId, EmailEventStatus.AttemptFailed, EmailEventCategories.Timeout, at: After));
        var second = Guid.NewGuid();
        await _factory.WithDbAsync(async db =>
        {
            db.ApplicationEmailLogs.Add(Log(seed.ApplicationId, second));
            await db.SaveChangesAsync();
        });

        await ProcessAsync(Event(second, EmailEventStatus.SentViaOwnSmtp, at: After.AddMinutes(5)));

        var settings = await SettingsAsync(seed.OrganizerId);
        Assert.That(settings!.LastFailureAt, Is.Null);
        Assert.That(settings.LastFailureCategory, Is.Null);
    }

    [Test]
    public async Task ADeliveryThroughTheOwnServer_DoesNotClearANewerFailure()
    {
        var seed = await SeedAsync();
        var second = Guid.NewGuid();
        await _factory.WithDbAsync(async db =>
        {
            db.ApplicationEmailLogs.Add(Log(seed.ApplicationId, second));
            await db.SaveChangesAsync();
        });
        await ProcessAsync(Event(second, EmailEventStatus.AttemptFailed, EmailEventCategories.Timeout, at: After.AddMinutes(5)));

        await ProcessAsync(Event(seed.MessageId, EmailEventStatus.SentViaOwnSmtp, at: After));

        Assert.That((await SettingsAsync(seed.OrganizerId))!.LastFailureCategory, Is.EqualTo(EmailEventCategories.Timeout));
    }

    [Test]
    public async Task APlatformDelivery_DoesNotClearTheFailureOfTheOwnServer()
    {
        var seed = await SeedAsync();
        var second = Guid.NewGuid();
        await _factory.WithDbAsync(async db =>
        {
            db.ApplicationEmailLogs.Add(Log(seed.ApplicationId, second));
            await db.SaveChangesAsync();
        });
        await ProcessAsync(Event(seed.MessageId, EmailEventStatus.AttemptFailed, EmailEventCategories.Timeout, at: After));

        await ProcessAsync(Event(second, EmailEventStatus.Sent, at: After.AddMinutes(5)));

        Assert.That((await SettingsAsync(seed.OrganizerId))!.LastFailureCategory, Is.EqualTo(EmailEventCategories.Timeout));
    }

    [Test]
    public async Task AnOrganizerWithoutSettings_GetsNoRowFromAnEvent()
    {
        var seed = await SeedAsync(withSettings: false);

        await ProcessAsync(Event(seed.MessageId, EmailEventStatus.Failed, EmailEventCategories.Timeout));

        Assert.That(await SettingsAsync(seed.OrganizerId), Is.Null);
        Assert.That((await LogsAsync(seed.MessageId)).Single().Status, Is.EqualTo(EmailDeliveryStatus.Failed));
    }

    [Test]
    public async Task TheFailureOfOneOrganizer_NeverReachesAnother()
    {
        var first = await SeedAsync();
        var second = await SeedAsync();

        await ProcessAsync(Event(first.MessageId, EmailEventStatus.AttemptFailed, EmailEventCategories.Timeout));

        Assert.That((await SettingsAsync(second.OrganizerId))!.LastFailureAt, Is.Null);
    }

    // ==================== an answer sent from the mailbox (B-282) ====================

    /// <summary>An answer in the mailbox of the organizer that has no row in any history of e-mails (the e-mail answered is not assigned to an application).</summary>
    private async Task<(Guid ReplyId, Guid MessageId)> SeedReplyAsync(Guid organizerId)
    {
        var messageId = Guid.NewGuid();
        var replyId = await _factory.WithDbAsync(async db =>
        {
            var now = DateTime.UtcNow;
            var rawPath = $"mail/raw/test/{Guid.NewGuid():N}.eml";
            var inbound = new InboundMessage
            {
                Id = Guid.NewGuid(), OrganizerId = organizerId, Source = InboundMessageSource.Imap, Size = 10, RawPath = rawPath,
                ReceivedAt = now, Status = InboundMessageStatus.Processed, ProcessedAt = now
            };
            var email = new InboundEmail
            {
                Id = Guid.NewGuid(), OrganizerId = organizerId, InboundMessageId = inbound.Id, Source = InboundMessageSource.Imap,
                FromAddress = "jana@example.test", FromName = "Jana", To = "tabor@poradatel.example.test", Subject = "Dotaz", ReceivedAt = now,
                RawPath = rawPath, Size = 10, RawSha256 = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N")
            };
            var reply = new InboundEmailReply
            {
                Id = Guid.NewGuid(), InboundEmailId = email.Id, SentAt = now, Recipient = "jana@example.test", Subject = "Re: Dotaz",
                Body = "Dobrý den", EmailMessageId = messageId
            };
            db.InboundMessages.Add(inbound);
            db.InboundEmails.Add(email);
            db.InboundEmailReplies.Add(reply);
            await db.SaveChangesAsync();
            return reply.Id;
        });
        return (replyId, messageId);
    }

    private Task<EmailDeliveryStatus> ReplyStatusAsync(Guid replyId) =>
        _factory.WithDbAsync(db => db.InboundEmailReplies.AsNoTracking().Where(r => r.Id == replyId).Select(r => r.DeliveryStatus).SingleAsync());

    [Test]
    public async Task AnAnswerOfTheMailbox_FollowsTheEventsOfItsMessage_AndOnlyOfItsMessage()
    {
        var seed = await SeedAsync();
        var (replyId, messageId) = await SeedReplyAsync(seed.OrganizerId);
        var (otherId, _) = await SeedReplyAsync(seed.OrganizerId);

        await ProcessAsync(Event(messageId, EmailEventStatus.SentViaOwnSmtp));
        Assert.That(await ReplyStatusAsync(replyId), Is.EqualTo(EmailDeliveryStatus.SentViaOwnSmtp));

        await ProcessAsync(Event(messageId, EmailEventStatus.Failed, EmailEventCategories.RetriesExhausted));

        await Assert.MultipleAsync(async () =>
        {
            Assert.That(await ReplyStatusAsync(replyId), Is.EqualTo(EmailDeliveryStatus.Failed));
            Assert.That(await ReplyStatusAsync(otherId), Is.EqualTo(EmailDeliveryStatus.Queued), "another answer is not touched");
        });
    }

    // The answer is not in the history of an application, so only the organizer that the event names can get the banner.
    [Test]
    public async Task AnAttemptOfAnAnswerWithoutAHistoryRow_RaisesTheBannerOfTheOrganizerThatTheEventNames()
    {
        var seed = await SeedAsync();
        var (replyId, messageId) = await SeedReplyAsync(seed.OrganizerId);

        await ProcessAsync(Event(messageId, EmailEventStatus.AttemptFailed, EmailEventCategories.AuthenticationFailed, organizerId: seed.OrganizerId));

        Assert.That(await ReplyStatusAsync(replyId), Is.EqualTo(EmailDeliveryStatus.Queued), "an attempt that will be repeated is not the end of the answer");
        Assert.That((await SettingsAsync(seed.OrganizerId))!.LastFailureCategory, Is.EqualTo(EmailEventCategories.AuthenticationFailed));
    }

    [Test]
    public async Task AnEventOfAnAnswerWithoutAHistoryRowAndWithoutAnOrganizer_RaisesNoBanner()
    {
        var seed = await SeedAsync();
        var (_, messageId) = await SeedReplyAsync(seed.OrganizerId);

        await ProcessAsync(Event(messageId, EmailEventStatus.AttemptFailed, EmailEventCategories.AuthenticationFailed));

        Assert.That((await SettingsAsync(seed.OrganizerId))!.LastFailureAt, Is.Null);
    }

    [Test]
    public async Task ADeliveryThroughTheOwnServer_ClearsTheFailure_OfTheOrganizerThatTheEventNames_EvenWithoutAHistoryRow()
    {
        var seed = await SeedAsync();
        var (_, messageId) = await SeedReplyAsync(seed.OrganizerId);
        await ProcessAsync(Event(messageId, EmailEventStatus.AttemptFailed, EmailEventCategories.Timeout, at: After, organizerId: seed.OrganizerId));

        await ProcessAsync(Event(messageId, EmailEventStatus.SentViaOwnSmtp, at: After.AddMinutes(1), organizerId: seed.OrganizerId));

        Assert.That((await SettingsAsync(seed.OrganizerId))!.LastFailureAt, Is.Null);
    }
}
