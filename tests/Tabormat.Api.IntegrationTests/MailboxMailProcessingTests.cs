using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using MimeKit;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Services.InboundMail;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.MailboxPolling;
using Tabormat.Infrastructure.MailProcessing;
using Tabormat.Application.Settings;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests;

/// <summary>
/// A message downloaded from an organizer's own mailbox (E5, D-100): it is stored by the store of the mailbox (as <see cref="InboundMessageSource.Imap"/>)
/// and processed without an envelope. What the processing then does with it: whose it is, which application it belongs to (the reply to our e-mail,
/// also one that went through SES), and that our own notification coming back through the mailbox is dropped.
/// </summary>
public class MailboxMailProcessingTests
{
    // The domain our Message-Ids carry (a reply points to the id before it).
    private const string SentDomain = "smtp.tabormat.test";

    private readonly ScriptedSenderVerifier _verifier = new();

    private string _root = null!;
    private TabormatApiFactory _factory = null!;
    private ApiSession _organizer = null!;
    private Guid _campId;
    private ApiSession _parent = null!;
    private Guid _applicationId;
    private Guid _sentMessageId;
    private DbMailboxPollStore _store = null!;
    private MailboxPollJob _job = null!;
    private long _uid = 100;

    private string Uploads => Path.Combine(_root, "uploads");

    private IInboundMailProcessor Processor => _factory.Services.GetRequiredService<IInboundMailProcessor>();

    [OneTimeSetUp]
    public async Task SetUp()
    {
        _root = InboundMailTestDelivery.NewRoot();
        _factory = new TabormatApiFactory(
            new Dictionary<string, string?>
            {
                ["FileStorage:BasePath"] = Uploads,
            },
            configureServices: services => services.Replace(ServiceDescriptor.Singleton<ISenderVerifier>(_verifier)));

        // What the other fixtures left in the queue would come due while these tests run (their files are gone with their folders).
        await _factory.DisableAllMailboxesAsync();
        await _factory.WithDbAsync(db => db.InboundMessages
            .Where(m => m.Status == InboundMessageStatus.Received || m.Status == InboundMessageStatus.Processing)
            .ExecuteUpdateAsync(set => set.SetProperty(m => m.Status, InboundMessageStatus.Failed).SetProperty(m => m.LastError, "TestLeftover")));

        _organizer = await _factory.RegisterReadyOrganizerAsync();
        _campId = await _organizer.CreateOpenCampAsync();

        // An application and the e-mail sent about it: its id is what a reply points to.
        _parent = await _factory.RegisterParentAsync();
        _applicationId = await _parent.SubmitNewApplicationAsync(_campId);
        var sent = await _factory.EmailQueue.WaitForEmailAsync(_parent.Email);
        _sentMessageId = sent.MessageId;

        // The mailbox of the organizer that the messages come through, claimed once: the lease of the job is the fence of every store.
        var time = new FakeTimeProvider(DateTimeOffset.UtcNow);
        _store = new DbMailboxPollStore(
            _factory.Services.GetRequiredService<IServiceScopeFactory>(),
            _factory.Services.GetRequiredService<InboundMessageWriter>(),
            _factory.Services.GetRequiredService<IInboundMailSignal>(),
            Options.Create(new MailboxPollingSettings { RoundTimeoutSeconds = 3000 }),
            time);
        var now = time.GetUtcNow().UtcDateTime;
        await _factory.WithDbAsync(async db =>
        {
            db.OrganizerMailboxes.Add(new OrganizerMailbox
            {
                Id = Guid.NewGuid(),
                OrganizerId = _organizer.OrganizerId!.Value,
                Protocol = MailboxProtocol.Imap,
                Host = "imap.orlici.example",
                Port = 993,
                Security = OwnSmtpSecurity.SslOnConnect,
                Username = "tabor@orlici.example",
                PasswordCipher = "cipher",
                Enabled = true,
                EnabledAt = now,
                VerifiedAt = now,
                BaselineAt = now,
                UidValidity = 7,
                LastUid = _uid,
                CreatedAt = now,
                UpdatedAt = now,
            });
            await db.SaveChangesAsync();
        });
        _job = (await _store.ClaimDueAsync(1000, CancellationToken.None)).Single(j => j.OrganizerId == _organizer.OrganizerId);
    }

    [OneTimeTearDown]
    public async Task TearDown()
    {
        await _factory.DisableAllMailboxesAsync();
        _factory.Dispose();
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [SetUp]
    public async Task EmptyQueue()
    {
        _verifier.Handler = null;
        await DrainAsync();
    }

    // ---------- helpers ----------

    private static string NewSender() => $"sender-{Guid.NewGuid():N}@sender.example.test";

    private static string NewMessageId() => $"<{Guid.NewGuid():N}@mail.example.test>";

    // A message the parent wrote from the e-mail of his account.
    private byte[] FromParent(string? inReplyTo = null, params string[] references) => Raw("tabor@orlici.example", m =>
    {
        m.From.Clear();
        m.From.Add(MailboxAddress.Parse(_parent.Email));
        m.InReplyTo = inReplyTo;
        m.References.AddRange(references);
    });

    private static byte[] Raw(string to, Action<MimeMessage>? headers = null)
    {
        var message = new MimeMessage();
        message.From.Add(MailboxAddress.Parse($"Jana Nováková <{NewSender()}>"));
        message.To.Add(MailboxAddress.Parse(to));
        message.Subject = "Dotaz na tábor";
        message.Date = new DateTimeOffset(2026, 12, 2, 10, 0, 0, TimeSpan.FromHours(1));
        message.MessageId = NewMessageId().Trim('<', '>');
        message.Body = new TextPart("plain") { Text = "Dobrý den, ptám se na tábor." };
        headers?.Invoke(message);
        message.Prepare(EncodingConstraint.SevenBit);
        var options = FormatOptions.Default.Clone();
        options.NewLineFormat = NewLineFormat.Dos;
        using var stream = new MemoryStream();
        message.WriteTo(options, stream);
        return stream.ToArray();
    }

    /// <summary>Stores the raw message as the download of the mailbox does and returns the queue row.</summary>
    private async Task<InboundMessage> DownloadAsync(byte[] raw)
    {
        await _store.StoreImapAsync(_job, ++_uid, raw, CancellationToken.None);
        // The queue is empty before every test (SetUp), so the one waiting row is the message just stored.
        return await _factory.WithDbAsync(db => db.InboundMessages.AsNoTracking().SingleAsync(m =>
            m.OrganizerId == _organizer.OrganizerId && m.Source == InboundMessageSource.Imap && m.Status == InboundMessageStatus.Received));
    }

    private async Task DrainAsync()
    {
        for (var round = 0; round < 100; round++)
        {
            if (await Processor.ProcessPendingAsync() == 0)
            {
                return;
            }
        }

        Assert.Fail("the queue does not get empty");
    }

    private Task<InboundMessage> MessageAsync(Guid id) =>
        _factory.WithDbAsync(db => db.InboundMessages.AsNoTracking().SingleAsync(m => m.Id == id));

    private async Task<InboundEmail> ProcessedAsync(InboundMessage stored)
    {
        await DrainAsync();
        Assert.That((await MessageAsync(stored.Id)).Status, Is.EqualTo(InboundMessageStatus.Processed));
        return await _factory.WithDbAsync(db => db.InboundEmails.AsNoTracking().SingleAsync(e => e.InboundMessageId == stored.Id));
    }

    // ---------- the processing of a message that came through the mailbox ----------

    [Test]
    public async Task AMessageOfTheMailbox_BecomesAnInboundEmailOfItsOrganizer_WithoutAnEnvelope()
    {
        var stored = await DownloadAsync(Raw("tabor@orlici.example"));

        var email = await ProcessedAsync(stored);

        var message = await MessageAsync(stored.Id);
        Assert.Multiple(() =>
        {
            Assert.That(stored.Source, Is.EqualTo(InboundMessageSource.Imap));
            Assert.That(email.OrganizerId, Is.EqualTo(_organizer.OrganizerId));
            Assert.That(email.Source, Is.EqualTo(InboundMessageSource.Imap));
            Assert.That(email.To, Is.EqualTo("tabor@orlici.example"));
            Assert.That(email.Subject, Is.EqualTo("Dotaz na tábor"));
            Assert.That(email.TextBody.TrimEnd(), Is.EqualTo("Dobrý den, ptám se na tábor."));
            Assert.That(message.LastError, Is.Null);
        });
    }

    [Test]
    public async Task AReplyToOurEmail_ThatCameThroughTheOrganizersOwnMailbox_IsAssignedByInReplyTo()
    {
        var stored = await DownloadAsync(Raw("tabor@orlici.example", m => m.InReplyTo = $"{_sentMessageId:N}@{SentDomain}"));

        var email = await ProcessedAsync(stored);

        Assert.Multiple(() =>
        {
            Assert.That(email.ApplicationId, Is.EqualTo(_applicationId));
            Assert.That(email.AssignmentSource, Is.EqualTo(InboundAssignmentSource.Thread));
        });
    }

    [Test]
    public async Task AReplyToAnEmailThatWentThroughSes_IsAssignedByTheIdentifierSesGaveIt()
    {
        // SES rewrites the Message-ID of what it sends to <id@region.amazonses.com>; the platform kept the id it gave (ProviderMessageId).
        var sesId = "0102019a" + Guid.NewGuid().ToString("N")[..16] + "-ab12cd34-0000";
        await _factory.WithDbAsync(db => db.ApplicationEmailLogs
            .Where(l => l.EmailMessageId == _sentMessageId)
            .ExecuteUpdateAsync(set => set.SetProperty(l => l.ProviderMessageId, sesId)));
        var stored = await DownloadAsync(Raw("tabor@orlici.example", m => m.InReplyTo = $"{sesId}@eu-central-1.amazonses.com"));

        var email = await ProcessedAsync(stored);

        Assert.Multiple(() =>
        {
            Assert.That(email.ApplicationId, Is.EqualTo(_applicationId));
            Assert.That(email.AssignmentSource, Is.EqualTo(InboundAssignmentSource.Thread));
        });
    }

    [Test]
    public async Task AReplyThatPointsToAnIdentifierNobodyKnows_IsNotAssignedToAnyApplication()
    {
        var stored = await DownloadAsync(Raw("tabor@orlici.example", m => m.InReplyTo = "unknown-identifier@eu-central-1.amazonses.com"));

        var email = await ProcessedAsync(stored);

        Assert.That(email.ApplicationId, Is.Null);
    }

    // ---------- the threads ----------

    private async Task<Guid> ReplyAsync(Guid emailId, string body)
    {
        using var scope = _factory.Services.CreateScope();
        var (response, error, _) = await scope.ServiceProvider.GetRequiredService<IInboxReplyService>()
            .ReplyAsync(_organizer.OrganizerId!.Value, _organizer.UserId, false, emailId, new InboxReplyRequest { Body = body }, null);
        Assert.That(error, Is.Null);
        return response!.MessageId;
    }

    private Task AssignAsync(Guid emailId, Guid applicationId) => _factory.WithDbAsync(db => db.InboundEmails.Where(e => e.Id == emailId).ExecuteUpdateAsync(set => set
        .SetProperty(e => e.ApplicationId, applicationId).SetProperty(e => e.CampId, _campId).SetProperty(e => e.AssignmentSource, InboundAssignmentSource.Manual)));

    // The organizer answered first and assigned the message then, so the answer has no line in the history of the application: only the mailbox knows it was sent.
    [Test]
    public async Task AnAnswerToAnAnswerFromTheMailbox_FollowsTheApplicationTheMessageWasAssignedTo_AndStaysInTheThread()
    {
        var first = await ProcessedAsync(await DownloadAsync(FromParent()));
        Assert.That(first.ApplicationId, Is.Null);
        var replyId = await ReplyAsync(first.Id, "Dobrý den, ano.");
        var unassigned = await ProcessedAsync(await DownloadAsync(FromParent($"{replyId:N}@{SentDomain}")));
        await AssignAsync(first.Id, _applicationId);
        var assigned = await ProcessedAsync(await DownloadAsync(FromParent($"{replyId:N}@{SentDomain}")));

        Assert.Multiple(async () =>
        {
            Assert.That(await _factory.WithDbAsync(db => db.ApplicationEmailLogs.AnyAsync(l => l.EmailMessageId == replyId)), Is.False);
            Assert.That(unassigned.ApplicationId, Is.Null, "the answered message was nobody's when this one came");
            Assert.That(assigned.ApplicationId, Is.EqualTo(_applicationId));
            Assert.That(assigned.AssignmentSource, Is.EqualTo(InboundAssignmentSource.Thread));
            Assert.That(new[] { unassigned.ThreadKey, assigned.ThreadKey }, Is.All.EqualTo(first.ThreadKey));
        });
    }

    // The address an answer goes to is the sender's choice (Reply-To), so an answer to anybody but the parent's account gives nobody a way into the application; the conversation still holds together.
    [Test]
    public async Task AnAnswerToAnAnswer_ThatWentToAnAddressThatIsNotTheParents_IsInTheThread_ButNotAtTheApplication()
    {
        var first = await ProcessedAsync(await DownloadAsync(Raw("tabor@orlici.example")));
        await AssignAsync(first.Id, _applicationId);
        var replyId = await ReplyAsync(first.Id, "Dobrý den, ano.");

        var next = await ProcessedAsync(await DownloadAsync(Raw("tabor@orlici.example", m => m.InReplyTo = $"{replyId:N}@{SentDomain}")));

        Assert.That(next.ApplicationId, Is.Null);
        Assert.That(next.ThreadKey, Is.EqualTo(first.ThreadKey));
    }

    // The organizer moved the message to another application of the family after he had answered it: the history of the first one still has the answer, the next message goes where the conversation
    // is now. Moved to somebody else's application, it goes nowhere: the answer went to a parent who has nothing to do with that one.
    [TestCase(true)]
    [TestCase(false)]
    public async Task AnAnswerToAnAnswer_OfAMessageMovedToAnotherApplication_GoesToTheNewOne_OnlyWhenItIsOfTheSameParent(bool sameParent)
    {
        var other = await (sameParent ? _parent : await _factory.RegisterParentAsync()).SubmitNewApplicationAsync(_campId);
        var first = await ProcessedAsync(await DownloadAsync(FromParent()));
        await AssignAsync(first.Id, _applicationId);
        var replyId = await ReplyAsync(first.Id, "Dobrý den, ano.");
        Assert.That(await _factory.WithDbAsync(db => db.ApplicationEmailLogs.AnyAsync(l => l.EmailMessageId == replyId && l.ApplicationId == _applicationId)), Is.True);
        await AssignAsync(first.Id, other);

        var next = await ProcessedAsync(await DownloadAsync(FromParent($"{replyId:N}@{SentDomain}")));

        Assert.That(next.ApplicationId, Is.EqualTo(sameParent ? other : (Guid?)null));
        Assert.That(next.ThreadKey, Is.EqualTo(first.ThreadKey));
    }

    // The organizer took the message away from the application after he had answered it. The history of the application still has the answer and the chain of the next message still names the e-mail
    // the conversation began with; neither may put the next message back where the organizer does not want it.
    [TestCase(false)]
    [TestCase(true)]
    public async Task AnAnswerToAnAnswer_OfAMessageTakenAwayFromTheApplication_DoesNotReturnToIt(bool keptAtTheCamp)
    {
        var first = await ProcessedAsync(await DownloadAsync(FromParent()));
        await AssignAsync(first.Id, _applicationId);
        var replyId = await ReplyAsync(first.Id, "Dobrý den, ano.");
        Assert.That(await _factory.WithDbAsync(db => db.ApplicationEmailLogs.AnyAsync(l => l.EmailMessageId == replyId && l.ApplicationId == _applicationId)), Is.True);
        await _factory.WithDbAsync(db => db.InboundEmails.Where(e => e.Id == first.Id).ExecuteUpdateAsync(set => set
            .SetProperty(e => e.ApplicationId, (Guid?)null).SetProperty(e => e.CampId, keptAtTheCamp ? _campId : (Guid?)null)));

        var next = await ProcessedAsync(await DownloadAsync(FromParent($"{replyId:N}@{SentDomain}")));
        var withTheChain = await ProcessedAsync(await DownloadAsync(FromParent($"{replyId:N}@{SentDomain}", $"{_sentMessageId:N}@{SentDomain}", $"{replyId:N}@{SentDomain}")));

        Assert.Multiple(() =>
        {
            Assert.That(next.ApplicationId, Is.Null);
            Assert.That(withTheChain.ApplicationId, Is.Null, "the older e-mail about the application does not decide instead of the answer");
            Assert.That(next.ThreadKey, Is.EqualTo(first.ThreadKey));
        });
    }

    // The same when the answer is known only by the identifier the provider gave it, and when the message is at an application of a camp that was deleted meanwhile.
    [Test]
    public async Task AnAnswerToAnAnswer_NamedByTheIdentifierOfTheProvider_FollowsTheMessageToo()
    {
        var first = await ProcessedAsync(await DownloadAsync(FromParent()));
        await AssignAsync(first.Id, _applicationId);
        var replyId = await ReplyAsync(first.Id, "Dobrý den, ano.");
        var sesId = "0102019b" + Guid.NewGuid().ToString("N")[..16] + "-ab12cd34-0000";
        await _factory.WithDbAsync(db => db.ApplicationEmailLogs.Where(l => l.EmailMessageId == replyId).ExecuteUpdateAsync(set => set.SetProperty(l => l.ProviderMessageId, sesId)));
        await _factory.WithDbAsync(db => db.InboundEmails.Where(e => e.Id == first.Id).ExecuteUpdateAsync(set => set.SetProperty(e => e.ApplicationId, (Guid?)null)));

        var next = await ProcessedAsync(await DownloadAsync(FromParent($"{sesId}@eu-central-1.amazonses.com")));

        Assert.That(next.ApplicationId, Is.Null);
    }

    [Test]
    public async Task AnAnswerToAnAnswer_OfAMessageAtAnApplicationOfADeletedCamp_IsNotAssignedByAnOlderEmail()
    {
        var deletedCamp = await _organizer.CreateOpenCampAsync();
        var gone = await _parent.SubmitNewApplicationAsync(deletedCamp);
        var first = await ProcessedAsync(await DownloadAsync(FromParent()));
        await AssignAsync(first.Id, gone);
        var replyId = await ReplyAsync(first.Id, "Dobrý den, ano.");
        await _factory.WithDbAsync(db => db.Camps.Where(c => c.Id == deletedCamp).ExecuteUpdateAsync(set => set.SetProperty(c => c.DeletedAt, DateTime.UtcNow)));

        var next = await ProcessedAsync(await DownloadAsync(FromParent($"{replyId:N}@{SentDomain}", $"{_sentMessageId:N}@{SentDomain}", $"{replyId:N}@{SentDomain}")));

        Assert.That(next.ApplicationId, Is.Null);
    }

    // Somebody sends a message with the Message-ID of another one: it is stored without it, and it must not get into the conversation by it either.
    [Test]
    public async Task AMessageWithACopiedMessageId_DoesNotJoinTheThreadOfTheOriginal()
    {
        var messageId = NewMessageId().Trim('<', '>');
        var original = await ProcessedAsync(await DownloadAsync(Raw("tabor@orlici.example", m => m.MessageId = messageId)));
        var copy = await ProcessedAsync(await DownloadAsync(Raw("tabor@orlici.example", m => m.MessageId = messageId)));
        var answer = await ProcessedAsync(await DownloadAsync(Raw("tabor@orlici.example", m => m.InReplyTo = messageId)));

        Assert.Multiple(() =>
        {
            Assert.That(copy.MessageIdHeader, Is.Null);
            Assert.That(copy.ThreadKey, Is.EqualTo(copy.Id));
            Assert.That(answer.ThreadKey, Is.EqualTo(original.ThreadKey));
        });
    }

    [TestCase("X-Tabormat-Notification")]
    [TestCase("X-Tabormat-Loop")]
    public async Task OurOwnNotification_ComingBackThroughTheMailbox_IsDropped_AndItsFileIsDeleted(string headerName)
    {
        var stored = await DownloadAsync(Raw("tabor@orlici.example", m => m.Headers.Add(headerName, "x")));

        await DrainAsync();

        var message = await MessageAsync(stored.Id);
        await Assert.MultipleAsync(async () =>
        {
            Assert.That(message.Status, Is.EqualTo(InboundMessageStatus.Dropped));
            Assert.That(message.LastError, Is.EqualTo("LoopHeader"));
            Assert.That(File.Exists(Path.Combine(Uploads, stored.RawPath)), Is.False);
            Assert.That(await _factory.WithDbAsync(db => db.InboundEmails.AnyAsync(e => e.InboundMessageId == stored.Id)), Is.False);
        });
    }

    [Test]
    public async Task ASenderOfTheMailbox_IsNotCheckedAgainstAnEnvelope()
    {
        _verifier.Calls.Clear();
        var stored = await DownloadAsync(Raw("tabor@orlici.example"));

        await ProcessedAsync(stored);

        // The mailbox has no envelope to check the sender against (D-100): the verifier is asked for the signatures in the message, without one.
        Assert.That(_verifier.Calls.Select(c => c.Envelope), Is.Not.Empty.And.All.Null);
    }
}
