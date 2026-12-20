using Microsoft.EntityFrameworkCore;
using Tabormat.Application.Authorization;
using Tabormat.Application.Models;
using Tabormat.Application.Services;
using Tabormat.Application.Services.InboundMail;
using Tabormat.Domain.Entities;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;
using Tabormat.Tests.TestDoubles;

using CampApplication = Tabormat.Domain.Entities.Application;

namespace Tabormat.Tests.Application;

/// <summary>
/// The mail by conversations: what is one message, what a thread counts, who reads it. The queries run over EF InMemory here; the same over PostgreSQL and through the API is in
/// <c>MailThreadsApiTests</c>.
/// </summary>
[TestFixture]
public class MailThreadServiceTests
{
    private static readonly InboxFilter Mailbox = new(null, null, false, false, false, null);
    private static readonly InboxFilter Archive = Mailbox with { Archived = true };

    private InboxFixture _f = null!;
    private MailThreadService _service = null!;

    [SetUp]
    public async Task SetUp()
    {
        _f = new InboxFixture();
        await _f.InitializeAsync();
        _service = _f.CreateThreadService();
    }

    [TearDown]
    public void TearDown() => _f.Dispose();

    private static DateTime At(int hour) => InboxFixture.Now.AddDays(-1).Date.AddHours(hour);

    private async Task<PaginatedResponse<MailThreadSummaryResponse>> ListAsync(InboxFilter? filter = null, int page = 1, int pageSize = 20)
    {
        var (response, error, _) = await _service.ListInboxThreadsAsync(_f.OrganizerId, _f.OwnerUserId, false, filter ?? Mailbox, page, pageSize);
        Assert.That(error, Is.Null);
        return response!;
    }

    private async Task<MailThreadResponse> GetAsync(Guid threadId, int page = 1, int pageSize = 20)
    {
        var (response, error, _) = await _service.GetInboxThreadAsync(_f.OrganizerId, _f.OwnerUserId, false, threadId, page, pageSize);
        Assert.That(error, Is.Null);
        return response!;
    }

    private async Task<List<MailThreadSummaryResponse>> ListAtAsync(Guid applicationId)
    {
        var (response, error, _) = await _service.ListApplicationThreadsAsync(applicationId, _f.OwnerUserId, false, 1, 20);
        Assert.That(error, Is.Null);
        return response!.Items;
    }

    private async Task<MailThreadResponse> GetAtAsync(Guid applicationId, Guid threadId)
    {
        var (response, error, _) = await _service.GetApplicationThreadAsync(applicationId, _f.OwnerUserId, false, threadId, 1, 20);
        Assert.That(error, Is.Null);
        return response!;
    }

    /// <summary>An invoice, the question of the parent about it, the answer from the mailbox (with its line in the history) and the thanks: one conversation at an application.</summary>
    private async Task<(CampApplication Application, ApplicationEmailLog Invoice, InboundEmail Question, InboundEmailReply Answer, InboundEmail Thanks)> AddConversationAsync()
    {
        var application = await _f.AddApplicationAsync("jana@example.test", "Anna", "Nováková");
        var invoice = await _f.AddSentEmailAsync(application, l => { l.SentAt = At(8); l.AttachmentNames = "FV-2026-001.pdf"; });
        var question = await ReceiveAsync(application, invoice.ThreadKey, 9, "Re: Faktura za tábor", "Kdy je splatná?", read: true);
        var answer = await _f.AddReplyAsync(question, r => { r.SentAt = At(10); r.Body = "Do konce ledna."; }, ("splátky.pdf", 2048));
        await _f.AddSentEmailAsync(application, l =>
        {
            l.SentAt = At(10); l.EmailMessageId = answer.EmailMessageId; l.ThreadKey = invoice.ThreadKey; l.TemplateCode = InboxReplyService.TemplateCode; l.BodyText = answer.Body;
            l.Subject = answer.Subject; l.AttachmentNames = "splátky.pdf"; l.EmailType = ApplicationEmailType.Custom;
        });
        var thanks = await ReceiveAsync(application, invoice.ThreadKey, 11, "Re: Faktura za tábor", "Děkuji.");
        return (application, invoice, question, answer, thanks);
    }

    private Task<InboundEmail> ReceiveAsync(CampApplication? application, Guid thread, int hour, string subject, string text, bool read = false, string from = "jana@example.test") =>
        _f.AddEmailAsync(e =>
        {
            e.ThreadKey = thread; e.ReceivedAt = At(hour); e.Subject = subject; e.TextBody = text; e.Preview = text; e.FromAddress = from;
            e.ReadAt = read ? At(hour + 1) : null; e.ApplicationId = application?.Id; e.CampId = application?.CampId;
            e.AssignmentSource = application is null ? InboundAssignmentSource.None : InboundAssignmentSource.Thread;
        });

    // ---------- one message is one message ----------

    [Test]
    public async Task AConversation_HasEveryMessageOnce_TheNewestFirst_WithItsTextAndItsFiles()
    {
        var (application, invoice, question, answer, thanks) = await AddConversationAsync();

        foreach (var thread in new[] { await GetAsync(invoice.ThreadKey), await GetAtAsync(application.Id, invoice.ThreadKey) })
        {
            var messages = thread.Messages.Items;
            Assert.Multiple(() =>
            {
                Assert.That(messages.Select(m => m.Id), Is.EqualTo(new[] { thanks.Id, answer.Id, question.Id, invoice.Id }), "the answer is there once, not again from the history");
                Assert.That(messages.Select(m => m.Direction), Is.EqualTo(new[] { MailDirection.Received, MailDirection.Sent, MailDirection.Received, MailDirection.Sent }));
                Assert.That(messages.Select(m => m.TextBody), Is.EqualTo(new[] { "Děkuji.", "Do konce ledna.", "Kdy je splatná?", "Dobrý den, posíláme fakturu." }));
                Assert.That(messages.Select(m => m.IsTextStored), Is.All.True);
                Assert.That(messages.Select(m => m.ApplicationId), Is.All.EqualTo(application.Id));
                Assert.That(messages.Select(m => m.ApplicationChildName), Is.All.EqualTo("Anna Nováková"));
                Assert.That(messages[1].AnswersMessageId, Is.EqualTo(question.Id));
                Assert.That(messages[1].To, Is.EqualTo("jana@example.test"));
                Assert.That(messages[1].SentByUserName, Is.EqualTo("info@orlici.example"));
                Assert.That(messages[1].Attachments.Single(), Has.Property("FileName").EqualTo("splátky.pdf").And.Property("Size").EqualTo(2048));
                Assert.That(messages[3].Attachments.Single(), Has.Property("FileName").EqualTo("FV-2026-001.pdf").And.Property("Size").Null.And.Property("Id").Null);
                Assert.That(messages[3].To, Is.EqualTo("jana@example.test"), "an e-mail about an application goes to the account of the parent");
                Assert.That(messages[3].EmailType, Is.EqualTo(ApplicationEmailType.Invoice));
                Assert.That(thread.Messages.TotalCount, Is.EqualTo(4));
            });
        }
    }

    [Test]
    public async Task TheSummary_SaysWithWhom_HowMany_AndWhatWasLast()
    {
        var (application, invoice, question, _, thanks) = await AddConversationAsync();

        foreach (var thread in new[] { (await ListAsync()).Items.Single(), (await ListAtAsync(application.Id)).Single() })
        {
            Assert.Multiple(() =>
            {
                Assert.That(thread.Id, Is.EqualTo(invoice.ThreadKey));
                Assert.That(thread.Subject, Is.EqualTo("Faktura za tábor"), "of the first message");
                Assert.That(thread.CounterpartyAddress, Is.EqualTo("jana@example.test"));
                Assert.That(thread.CounterpartyName, Is.EqualTo("Jana Nováková"));
                Assert.That(thread.MessageCount, Is.EqualTo(4));
                Assert.That(thread.UnreadCount, Is.EqualTo(1));
                Assert.That(thread.UnassignedCount, Is.Zero);
                Assert.That(thread.LastMessageAt, Is.EqualTo(At(11)));
                Assert.That(thread.LastMessageDirection, Is.EqualTo(MailDirection.Received));
                Assert.That(thread.LastMessagePreview, Is.EqualTo("Děkuji."));
                Assert.That(thread.HasAttachments, Is.True);
                Assert.That(thread.ReceivedMessageIds, Is.EqualTo(new[] { thanks.Id, question.Id }));
                Assert.That(thread.ApplicationId, Is.EqualTo(application.Id));
            });
        }
    }

    // The row of the list says "Odpovězeno" by the last message: an answer that did not leave must not look like one.
    [TestCase(true)]
    [TestCase(false)]
    public async Task TheSummary_SaysWhatBecameOfTheLastSentMessage(bool fromTheMailbox)
    {
        var application = await _f.AddApplicationAsync("jana@example.test");
        var invoice = await _f.AddSentEmailAsync(application, l => l.SentAt = At(8));
        var question = await ReceiveAsync(application, invoice.ThreadKey, 9, "Re: Faktura za tábor", "Kdy je splatná?");
        Assert.That((await ListAsync()).Items.Single().LastMessageDeliveryStatus, Is.Null, "the last message is a received one");

        await (fromTheMailbox
            ? (Task)_f.AddReplyAsync(question, r => { r.SentAt = At(10); r.DeliveryStatus = EmailDeliveryStatus.Failed; })
            : _f.AddSentEmailAsync(application, l => { l.SentAt = At(10); l.ThreadKey = invoice.ThreadKey; l.DeliveryStatus = EmailDeliveryStatus.Failed; }));

        var thread = (await ListAsync()).Items.Single();
        Assert.That((thread.LastMessageDirection, thread.LastMessageDeliveryStatus), Is.EqualTo((MailDirection.Sent, (EmailDeliveryStatus?)EmailDeliveryStatus.Failed)));
    }

    // What the actions on a conversation are called with is all of it: "the whole conversation is deleted" must be true for a long one too.
    [Test]
    public async Task TheSummary_NamesEveryReceivedMessage_OfAConversationLongerThanOneRequestTakes()
    {
        var thread = Guid.NewGuid();
        for (var i = 0; i <= InboxBulkRequest.MaxIds; i++)
        {
            await _f.AddEmailAsync(e => { e.ThreadKey = thread; e.ReceivedAt = At(1).AddMinutes(i); });
        }

        Assert.That((await ListAsync()).Items.Single().ReceivedMessageIds, Has.Count.EqualTo(InboxBulkRequest.MaxIds + 1));
    }

    // ---------- whom an answer would go to ----------

    // The address of an answer is the sender's choice: one that nobody in the conversation wrote to and that did not begin it is said to be new, whatever the sender calls himself.
    [Test]
    public async Task AnAddressThatCameIntoTheConversation_IsNew_UntilSomethingIsSentToIt()
    {
        var application = await _f.AddApplicationAsync("jana@example.test");
        var invoice = await _f.AddSentEmailAsync(application, l => l.SentAt = At(8));
        var parent = await ReceiveAsync(application, invoice.ThreadKey, 9, "Re: Faktura za tábor", "Kdy je splatná?", from: "Jana@Example.test");
        var forged = await _f.AddEmailAsync(e => { e.ThreadKey = invoice.ThreadKey; e.ReceivedAt = At(10); e.FromAddress = "jana@example.test"; e.ReplyTo = "jana@podvod.test"; });
        var grandmother = await ReceiveAsync(null, invoice.ThreadKey, 11, "Re: Faktura za tábor", "Posílá babička.", from: "babicka@example.test");

        async Task<bool> IsNewAsync(Guid id) => (await GetAsync(invoice.ThreadKey)).Messages.Items.Single(m => m.Id == id).IsNewAddress;

        Assert.Multiple(async () =>
        {
            Assert.That(await IsNewAsync(parent.Id), Is.False, "the invoice went to her account");
            Assert.That(await IsNewAsync(forged.Id), Is.True);
            Assert.That(await IsNewAsync(grandmother.Id), Is.True);
            Assert.That(await IsNewAsync(invoice.Id), Is.False, "a sent message is not answered");
        });

        await _f.AddReplyAsync(grandmother, r => r.SentAt = At(12));
        Assert.That(await IsNewAsync(grandmother.Id), Is.False);
    }

    [Test]
    public async Task WhoBeganTheConversation_IsNotNewInIt()
    {
        var thread = Guid.NewGuid();
        var form = await _f.AddEmailAsync(e => { e.ThreadKey = thread; e.ReceivedAt = At(8); e.FromAddress = "formular@skola.test"; e.ReplyTo = "Petr@Example.test"; });
        var next = await ReceiveAsync(null, thread, 9, "Re: Dotaz", "Ještě něco.", from: "petr@example.test");
        var stranger = await ReceiveAsync(null, thread, 10, "Re: Dotaz", "Já také.", from: "cizi@example.test");

        var messages = (await GetAsync(thread)).Messages.Items;

        Assert.That(messages.Where(m => m.IsNewAddress).Select(m => m.Id), Is.EqualTo(new[] { stranger.Id }), $"not {form.Id} nor {next.Id}");
    }

    // An auto-reply that came last is nothing to answer: the row says so. An answer of a person after it takes the mark away.
    [Test]
    public async Task TheSummary_SaysThatTheNewestReceivedMessageIsAutomatic()
    {
        var thread = Guid.NewGuid();
        await _f.AddEmailAsync(e => { e.ThreadKey = thread; e.ReceivedAt = At(9); });
        Assert.That((await ListAsync()).Items.Single().IsAutomatic, Is.False);

        var automatic = await _f.AddEmailAsync(e => { e.ThreadKey = thread; e.ReceivedAt = At(10); e.IsAutomatic = true; });
        await _f.AddReplyAsync(automatic, r => r.SentAt = At(11));
        Assert.That((await ListAsync()).Items.Single().IsAutomatic, Is.True, "a sent message after it changes nothing");

        await _f.AddEmailAsync(e => { e.ThreadKey = thread; e.ReceivedAt = At(12); });
        Assert.That((await ListAsync()).Items.Single().IsAutomatic, Is.False);
    }

    // One bulk e-mail to a parent of two children is one message: each application shows it, the mailbox shows it once.
    [Test]
    public async Task ABulkEmailAboutTwoApplications_IsOneMessage()
    {
        var first = await _f.AddApplicationAsync("jana@example.test", "Anna");
        var second = await _f.AddApplicationAsync("jana@example.test", "Petr");
        var log = await _f.AddSentEmailAsync(first);
        await _f.AddSentEmailAsync(second, l => { l.EmailMessageId = log.EmailMessageId; l.ThreadKey = log.ThreadKey; });

        Assert.That((await GetAsync(log.ThreadKey)).Messages.Items, Has.Count.EqualTo(1));
        Assert.That((await ListAtAsync(first.Id)).Single().ApplicationChildName, Does.StartWith("Anna"));
        Assert.That((await ListAtAsync(second.Id)).Single().ApplicationChildName, Does.StartWith("Petr"));
    }

    [Test]
    public async Task AnOldEmail_SaysThatItsTextIsNotStored()
    {
        var application = await _f.AddApplicationAsync("jana@example.test");
        var old = await _f.AddSentEmailAsync(application, l => { l.BodyText = null; l.AttachmentNames = null; });

        var message = (await GetAtAsync(application.Id, old.ThreadKey)).Messages.Items.Single();

        Assert.Multiple(() =>
        {
            Assert.That(message.IsTextStored, Is.False);
            Assert.That(message.TextBody, Is.Null);
            Assert.That(message.Subject, Is.EqualTo("Faktura za tábor"));
            Assert.That(message.Attachments, Is.Empty);
        });
    }

    // The answer stays in the history of the application it was sent about, the message it answers is with the other one now.
    [Test]
    public async Task AMessageMovedToAnotherApplication_TakesItsAnswerAlong_AndTheHistoryKeepsItsLine()
    {
        var (application, invoice, question, answer, _) = await AddConversationAsync();
        var other = await _f.AddApplicationAsync("petr@example.test", "Petr");
        await using (var db = _f.Db.NewContext())
        {
            (await db.InboundEmails.SingleAsync(e => e.Id == question.Id)).ApplicationId = other.Id;
            await db.SaveChangesAsync();
        }

        var here = (await GetAtAsync(application.Id, invoice.ThreadKey)).Messages.Items;
        var there = (await GetAtAsync(other.Id, invoice.ThreadKey)).Messages.Items;

        Assert.Multiple(() =>
        {
            Assert.That(here, Has.Count.EqualTo(3));
            Assert.That(here.Select(m => m.TextBody), Does.Contain("Do konce ledna.").And.Not.Contain("Kdy je splatná?"));
            Assert.That(here.Select(m => m.Id), Does.Not.Contain(answer.Id), "the line of the history stands in for it");
            Assert.That(there.Select(m => m.Id), Is.EqualTo(new[] { answer.Id, question.Id }));
        });
    }

    [Test]
    public async Task AnApplication_ShowsOnlyTheMessagesThatBelongToIt()
    {
        var (application, invoice, _, _, _) = await AddConversationAsync();
        var unassigned = await ReceiveAsync(null, invoice.ThreadKey, 12, "Re: Faktura za tábor", "Posílá babička.", from: "babicka@example.test");

        Assert.That((await GetAtAsync(application.Id, invoice.ThreadKey)).Messages.Items.Select(m => m.Id), Does.Not.Contain(unassigned.Id));
        Assert.That((await GetAsync(invoice.ThreadKey)).Messages.Items.Select(m => m.Id), Does.Contain(unassigned.Id));
        Assert.That((await ListAsync()).Items.Single().UnassignedCount, Is.EqualTo(1));
    }

    [Test]
    public async Task ALongConversation_IsReadByPages_FromItsEnd()
    {
        var thread = Guid.NewGuid();
        var ids = new List<Guid>();
        for (var i = 0; i < 5; i++)
        {
            ids.Add((await ReceiveAsync(null, thread, 8 + i, "Dotaz", $"Zpráva {i}")).Id);
        }

        ids.Reverse();
        var second = await GetAsync(thread, page: 2, pageSize: 2);

        Assert.Multiple(() =>
        {
            Assert.That(second.Messages.Items.Select(m => m.Id), Is.EqualTo(ids.Skip(2).Take(2)));
            Assert.That(second.Messages.TotalCount, Is.EqualTo(5));
            Assert.That(second.Thread.MessageCount, Is.EqualTo(5));
            Assert.That(second.Thread.ReceivedMessageIds, Is.EqualTo(ids));
        });
        Assert.That((await GetAsync(thread, page: 9)).Messages.Items, Is.Empty);
    }

    // ---------- the list of the mailbox ----------

    [Test]
    public async Task TheList_IsByTheLastMessageEitherWay_AndEveryThreadIsThereOnce()
    {
        var (_, invoice, _, _, _) = await AddConversationAsync();
        var older = await ReceiveAsync(null, Guid.NewGuid(), 7, "Nabídka", "Nabízíme srub.", from: "srub@example.test");
        await _f.AddReplyAsync(older, r => r.SentAt = At(13));
        var middle = await ReceiveAsync(null, Guid.NewGuid(), 12, "Dotaz", "Máte místo?", from: "petr@example.test");
        // Nobody answered this e-mail, so it is not in the mailbox.
        await _f.AddSentEmailAsync(await _f.AddApplicationAsync("eva@example.test"), l => l.SentAt = At(20));

        var all = await ListAsync();
        var second = await ListAsync(page: 2, pageSize: 1);

        Assert.Multiple(() =>
        {
            Assert.That(all.Items.Select(t => t.Id), Is.EqualTo(new[] { older.ThreadKey, middle.ThreadKey, invoice.ThreadKey }));
            Assert.That(all.TotalCount, Is.EqualTo(3));
            Assert.That(all.Items[0].LastMessageDirection, Is.EqualTo(MailDirection.Sent));
            Assert.That(all.Items[0].LastMessagePreview, Is.EqualTo("Děkujeme za dotaz."));
            Assert.That(second.Items.Single().Id, Is.EqualTo(middle.ThreadKey));
            Assert.That(second.TotalCount, Is.EqualTo(3));
        });
    }

    [Test]
    public async Task TheFilters_AreThoseOfTheList_AndTheThreadIsShownWhole()
    {
        var (application, invoice, _, _, _) = await AddConversationAsync();
        var offer = await ReceiveAsync(null, Guid.NewGuid(), 7, "Nabídka srubu", "Nabízíme srub.", read: true, from: "srub@example.test");

        async Task<IEnumerable<Guid>> Found(InboxFilter filter) => (await ListAsync(filter)).Items.Select(t => t.Id);

        Assert.Multiple(async () =>
        {
            Assert.That(await Found(Mailbox with { ApplicationId = application.Id }), Is.EqualTo(new[] { invoice.ThreadKey }));
            Assert.That(await Found(Mailbox with { CampId = _f.CampId }), Is.EqualTo(new[] { invoice.ThreadKey }));
            Assert.That(await Found(Mailbox with { UnreadOnly = true }), Is.EqualTo(new[] { invoice.ThreadKey }));
            Assert.That(await Found(Mailbox with { Unassigned = true }), Is.EqualTo(new[] { offer.ThreadKey }));
            Assert.That((await ListAsync(Mailbox with { UnreadOnly = true })).Items.Single().MessageCount, Is.EqualTo(4));
        });
    }

    [Test]
    public async Task AThreadWithAnArchivedMessage_IsInBothLists_UntilAllOfItIsArchived()
    {
        var thread = Guid.NewGuid();
        var first = await ReceiveAsync(null, thread, 8, "Dotaz", "První.");
        var second = await ReceiveAsync(null, thread, 9, "Re: Dotaz", "Druhá.");

        async Task ArchiveAsync(Guid id)
        {
            await using var db = _f.Db.NewContext();
            (await db.InboundEmails.SingleAsync(e => e.Id == id)).ArchivedAt = InboxFixture.Now;
            await db.SaveChangesAsync();
        }

        await ArchiveAsync(first.Id);
        Assert.Multiple(async () =>
        {
            Assert.That((await ListAsync()).Items.Single(), Has.Property("UnreadCount").EqualTo(1).And.Property("IsArchived").False);
            Assert.That((await ListAsync(Archive)).Items.Single(), Has.Property("UnreadCount").EqualTo(1).And.Property("IsArchived").False);
        });

        await ArchiveAsync(second.Id);
        Assert.Multiple(async () =>
        {
            Assert.That((await ListAsync()).Items, Is.Empty);
            Assert.That((await ListAsync(Archive)).Items.Single(), Has.Property("UnreadCount").EqualTo(2).And.Property("IsArchived").True);
        });
    }

    // ---------- related threads: a hint, never a connection ----------

    [Test]
    public async Task ContactDelivery_RecognizesOnlyItsRecipient_WithoutLinkingFamiliesOrDisclosingTheContact()
    {
        const string contact = "shared@example.test";
        const string subject = "Výprava";
        async Task<ApplicationEmailLog> SendAsync(CampApplication application)
        {
            var log = SentEmailLog.Create(application.Id, new EmailMessage { Subject = subject, To = contact },
                ApplicationEmailType.Custom, At(8), _f.OwnerUserId, mailTarget: ParentMailTarget.Contact);
            await _f.Db.SeedAsync(log);
            return log;
        }

        var first = await _f.AddApplicationAsync("first@example.test");
        var second = await _f.AddApplicationAsync("second@example.test");
        var sent = await SendAsync(first);
        var other = await SendAsync(second);
        var before = await GetAsync(sent.ThreadKey);
        await ReceiveAsync(first, sent.ThreadKey, 9, subject, "Z účtu", from: "first@example.test");
        await ReceiveAsync(first, sent.ThreadKey, 10, subject, "Z kontaktu", from: "SHARED@example.test");
        await ReceiveAsync(second, other.ThreadKey, 11, subject, "Druhá rodina", from: contact);
        var thread = await GetAsync(sent.ThreadKey);
        var unmatched = await ReceiveAsync(null, Guid.NewGuid(), 12, subject, "Bez hlaviček", from: contact);
        var lost = await GetAsync(unmatched.ThreadKey);
        Assert.Multiple(() =>
        {
            Assert.That(before.Thread.CounterpartyAddress, Is.EqualTo("Kontaktní e-mail rodiče"));
            Assert.That(before.Messages.Items.Single().To, Is.EqualTo(before.Thread.CounterpartyAddress));
            Assert.That(thread.Messages.Items[0].IsNewAddress, Is.False);
            Assert.That(thread.Messages.Items[1].IsNewAddress, Is.True);
            Assert.That(thread.Related, Is.Empty);
            Assert.That(lost.Related, Is.Empty);
        });
    }

    [Test]
    public async Task AThreadWithTheSameSubjectAndCounterparty_IsShownAsRelated_AndStaysAThreadOfItsOwn()
    {
        var application = await _f.AddApplicationAsync("jana@example.test");
        var invoice = await _f.AddSentEmailAsync(application, l => l.SentAt = At(8));
        var lost = await ReceiveAsync(null, Guid.NewGuid(), 9, "RE: Fwd:  faktura za  tábor", "Píšu z telefonu.", from: "Jana@Example.test");
        await ReceiveAsync(null, Guid.NewGuid(), 10, "Faktura za tábor", "Jiná rodina.", from: "petr@example.test");
        await ReceiveAsync(null, Guid.NewGuid(), 11, "Doprava", "Jiná věc.");

        var ofLost = await GetAsync(lost.ThreadKey);
        var ofInvoice = await GetAsync(invoice.ThreadKey);

        Assert.Multiple(async () =>
        {
            Assert.That(ofLost.Related.Select(t => t.Id), Is.EqualTo(new[] { invoice.ThreadKey }));
            Assert.That(ofInvoice.Related.Select(t => t.Id), Is.EqualTo(new[] { lost.ThreadKey }));
            Assert.That(ofLost.Messages.Items, Has.Count.EqualTo(1));
            Assert.That(ofLost.Thread.ApplicationId, Is.Null, "the subject assigns nothing");
            Assert.That((await ListAtAsync(application.Id)).Select(t => t.Id), Is.EqualTo(new[] { invoice.ThreadKey }));
            Assert.That((await GetAtAsync(application.Id, invoice.ThreadKey)).Related, Is.Empty);
        });
    }

    [TestCase("Re: Dotaz", "dotaz")]
    [TestCase("RE[2]: FW: Odp: Dotaz", "dotaz")]
    [TestCase("Re:Dotaz  na\ttábor", "dotaz na tábor")]
    [TestCase("Rekreace: ceny", "rekreace: ceny")]
    [TestCase("Re:", "")]
    [TestCase(null, "")]
    public void TheSubject_IsComparedWithoutThePrefixes(string? subject, string expected) => Assert.That(MailSubject.Comparable(subject), Is.EqualTo(expected));

    // ---------- who reads it ----------

    [Test]
    public async Task TheAdmin_ReadsNoThread_OfAnOrganizerNorOfAnApplication()
    {
        var (application, invoice, _, _, _) = await AddConversationAsync();
        var admin = Guid.NewGuid();

        var answers = new (string? Error, int Status)[]
        {
            Of(await _service.ListInboxThreadsAsync(_f.OrganizerId, admin, true, Mailbox, 1, 20)),
            Of(await _service.GetInboxThreadAsync(_f.OrganizerId, admin, true, invoice.ThreadKey, 1, 20)),
            Of(await _service.ListApplicationThreadsAsync(application.Id, admin, true, 1, 20)),
            Of(await _service.GetApplicationThreadAsync(application.Id, admin, true, invoice.ThreadKey, 1, 20))
        };

        Assert.That(answers, Is.All.EqualTo((ResourceAccess.MailboxAdminDenied, 403)));
    }

    private static (string? Error, int Status) Of<T>((T? Response, string? Error, int StatusCode) answer)
        where T : class
    {
        Assert.That(answer.Response, Is.Null);
        return (answer.Error, answer.StatusCode);
    }

    [Test]
    public async Task AThreadOfAnotherOrganizer_IsNotFound_AlsoWhenBothMailboxesHaveTheSameKey()
    {
        var (foreign, camp) = await _f.AddForeignOrganizerAsync();
        var shared = Guid.NewGuid();
        await _f.AddEmailAsync(e => { e.ThreadKey = shared; e.Subject = "Cizí"; }, organizerId: foreign.Id);
        var foreignApplication = await _f.AddApplicationAsync("petr@example.test", campId: camp.Id);
        var foreignSent = await _f.AddSentEmailAsync(foreignApplication, l => l.ThreadKey = shared);

        Assert.That(Of(await _service.GetInboxThreadAsync(_f.OrganizerId, _f.OwnerUserId, false, shared, 1, 20)), Is.EqualTo((MailThreadService.ThreadNotFound, 404)));
        Assert.That(Of(await _service.GetInboxThreadAsync(foreign.Id, _f.OwnerUserId, false, shared, 1, 20)).Status, Is.EqualTo(403));
        Assert.That(Of(await _service.ListApplicationThreadsAsync(foreignApplication.Id, _f.OwnerUserId, false, 1, 20)).Status, Is.EqualTo(403));

        var own = await _f.AddEmailAsync(e => { e.ThreadKey = shared; e.Subject = "Naše"; });
        var thread = await GetAsync(shared);
        Assert.That(thread.Messages.Items.Select(m => m.Id), Is.EqualTo(new[] { own.Id }), $"{foreignSent.Id} is of another organizer");
    }

    [Test]
    public async Task ADraft_HasNoThreadsForTheOrganizer_AndAnUnknownApplicationNeither()
    {
        var draft = await _f.AddApplicationAsync("jana@example.test", submitted: false);

        Assert.That(Of(await _service.ListApplicationThreadsAsync(draft.Id, _f.OwnerUserId, false, 1, 20)), Is.EqualTo((ResourceAccess.ApplicationNotFound, 404)));
        Assert.That(Of(await _service.ListApplicationThreadsAsync(Guid.NewGuid(), _f.OwnerUserId, false, 1, 20)), Is.EqualTo((ResourceAccess.ApplicationNotFound, 404)));
    }

    [Test]
    public async Task AThreadOfAnotherApplication_IsNotFoundAtThisOne()
    {
        var (_, invoice, _, _, _) = await AddConversationAsync();
        var other = await _f.AddApplicationAsync("petr@example.test");

        Assert.That(Of(await _service.GetApplicationThreadAsync(other.Id, _f.OwnerUserId, false, invoice.ThreadKey, 1, 20)), Is.EqualTo((MailThreadService.ThreadNotFound, 404)));
    }
}
