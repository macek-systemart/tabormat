using Moq;
using Microsoft.EntityFrameworkCore;
using Tabormat.Application.Authorization;
using Tabormat.Application.Models;
using Tabormat.Application.Services;
using Tabormat.Application.Services.InboundMail;
using Tabormat.Domain.Entities;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;
using Tabormat.Tests.TestDoubles;

namespace Tabormat.Tests.Application;

/// <summary>
/// The mailbox of an organizer (E3a, D-098): who gets in (the owner alone, the admin never), what the list and the detail show, how an e-mail
/// is read, archived, assigned and deleted, and what the download of an attachment delivers.
/// </summary>
[TestFixture]
public class InboxServiceTests
{
    private static readonly InboxFilter AllOfMailbox = new(null, null, false, false, false, null);

    private InboxFixture _f = null!;
    private InboxService _service = null!;

    [SetUp]
    public async Task SetUp()
    {
        _f = new InboxFixture();
        await _f.InitializeAsync();
        _service = _f.CreateService();
    }

    [TearDown]
    public void TearDown() => _f.Dispose();

    private Task<(PaginatedResponse<InboxListItemResponse>? Response, string? Error, int StatusCode)> List(InboxFilter? filter = null, int page = 1, int pageSize = 20) =>
        _service.ListAsync(_f.OrganizerId, _f.OwnerUserId, false, filter ?? AllOfMailbox, page, pageSize);

    private Task<(InboxMessageDetailResponse? Response, string? Error, int StatusCode)> Detail(Guid emailId) =>
        _service.GetAsync(_f.OrganizerId, _f.OwnerUserId, false, emailId);

    // ---- who gets in ------------------------------------------------------------------------------------------------------------------

    [Test]
    public async Task EveryMethod_RefusesTheAdmin_WithTheMailboxMessage()
    {
        var email = await _f.AddEmailAsync(attachments: [InboxFixture.Attachment()]);
        var attachmentId = (await _f.Db.ReadAsync(c => c.InboundEmailAttachments.Select(a => a.Id).SingleAsync()));
        var admin = Guid.NewGuid();
        var results = new List<(string Method, int Status, string? Error)>();

        async Task Check<T>(string method, Task<(T Response, string? Error, int StatusCode)> call)
        {
            var (_, error, status) = await call;
            results.Add((method, status, error));
        }

        await Check("List", _service.ListAsync(_f.OrganizerId, admin, true, AllOfMailbox, 1, 20));
        await Check("UnreadCount", _service.GetUnreadCountAsync(_f.OrganizerId, admin, true));
        await Check("Get", _service.GetAsync(_f.OrganizerId, admin, true, email.Id));
        await Check("Update", _service.UpdateAsync(_f.OrganizerId, admin, true, email.Id, new UpdateInboxMessageRequest { IsRead = true }));
        await Check("Assign", _service.AssignAsync(_f.OrganizerId, admin, true, email.Id, new AssignInboxMessageRequest()));
        await Check("Candidates", _service.FindApplicationCandidatesAsync(_f.OrganizerId, admin, true, email.Id, null));
        await Check("CandidatesBySenders", _service.FindApplicationCandidatesBySendersAsync(_f.OrganizerId, admin, true, ["jana@example.test"], 3));
        await Check("Search", _service.SearchApplicationsAsync(_f.OrganizerId, admin, true, "Novák", null, 10));
        await Check("OwnTexts", _service.GetOwnTextsAsync(_f.OrganizerId, admin, true, [email.Id], 2000));
        await Check("Attachment", _service.GetAttachmentAsync(_f.OrganizerId, admin, true, email.Id, attachmentId));
        await Check("Source", _service.GetSourceAsync(_f.OrganizerId, admin, true, email.Id));
        await Check("Bulk", _service.BulkAsync(_f.OrganizerId, admin, true, new InboxBulkRequest { Ids = [email.Id], Action = InboxBulkAction.Delete }));
        await Check("MarkAllRead", _service.MarkAllReadAsync(_f.OrganizerId, admin, true, new InboxMarkAllReadRequest()));
        var (deleteError, deleteStatus) = await _service.DeleteAsync(_f.OrganizerId, admin, true, email.Id);
        results.Add(("Delete", deleteStatus, deleteError));

        Assert.Multiple(() =>
        {
            foreach (var (method, status, error) in results)
            {
                Assert.That(status, Is.EqualTo(403), method);
                Assert.That(error, Is.EqualTo(ResourceAccess.MailboxAdminDenied), method);
            }
        });
        Assert.That(await _f.Db.ReadAsync(c => c.InboundEmails.CountAsync()), Is.EqualTo(1), "the e-mail is untouched");
    }

    [Test]
    public async Task AdminWhoOwnsTheOrganizerAccount_IsRefusedToo()
    {
        // Not even his own account's organizer: the rule is about the role, the mailbox is never the admin's.
        var (_, error, status) = await _service.GetUnreadCountAsync(_f.OrganizerId, _f.OwnerUserId, true);

        Assert.That(status, Is.EqualTo(403));
        Assert.That(error, Is.EqualTo(ResourceAccess.MailboxAdminDenied));
    }

    [Test]
    public async Task AnotherOrganizer_IsRefused()
    {
        var (_, error, status) = await _service.ListAsync(_f.OrganizerId, Guid.NewGuid(), false, AllOfMailbox, 1, 20);

        Assert.That(status, Is.EqualTo(403));
        Assert.That(error, Is.EqualTo(ResourceAccess.AccessDenied));
    }

    [Test]
    public async Task UnknownOrganizer_IsNotFound()
    {
        var (_, _, status) = await _service.ListAsync(Guid.NewGuid(), _f.OwnerUserId, false, AllOfMailbox, 1, 20);

        Assert.That(status, Is.EqualTo(404));
    }

    [Test]
    public async Task EmailOfAnotherMailbox_IsNotFound_ByEveryMethod()
    {
        var (foreign, _) = await _f.AddForeignOrganizerAsync();
        var foreignEmail = await _f.AddEmailAsync(organizerId: foreign.Id, attachments: [InboxFixture.Attachment()]);
        var foreignAttachmentId = await _f.Db.ReadAsync(c => c.InboundEmailAttachments.Select(a => a.Id).SingleAsync());
        var statuses = new List<int>
        {
            (await Detail(foreignEmail.Id)).StatusCode,
            (await _service.UpdateAsync(_f.OrganizerId, _f.OwnerUserId, false, foreignEmail.Id, new UpdateInboxMessageRequest { IsRead = true })).StatusCode,
            (await _service.AssignAsync(_f.OrganizerId, _f.OwnerUserId, false, foreignEmail.Id, new AssignInboxMessageRequest())).StatusCode,
            (await _service.FindApplicationCandidatesAsync(_f.OrganizerId, _f.OwnerUserId, false, foreignEmail.Id, null)).StatusCode,
            (await _service.GetAttachmentAsync(_f.OrganizerId, _f.OwnerUserId, false, foreignEmail.Id, foreignAttachmentId)).StatusCode,
            (await _service.GetSourceAsync(_f.OrganizerId, _f.OwnerUserId, false, foreignEmail.Id)).StatusCode,
            (await _service.DeleteAsync(_f.OrganizerId, _f.OwnerUserId, false, foreignEmail.Id)).StatusCode
        };

        Assert.That(statuses, Is.All.EqualTo(404));
        Assert.That(await _f.Db.ReadAsync(c => c.InboundEmails.CountAsync()), Is.EqualTo(1));
    }

    [Test]
    public async Task BulkAndMarkAllRead_AreRefused_ToAnotherOrganizer()
    {
        var email = await _f.AddEmailAsync();
        var stranger = Guid.NewGuid();
        var request = new InboxBulkRequest { Ids = [email.Id], Action = InboxBulkAction.Delete };

        var bulk = await _service.BulkAsync(_f.OrganizerId, stranger, false, request);
        var markAll = await _service.MarkAllReadAsync(_f.OrganizerId, stranger, false, new InboxMarkAllReadRequest());

        Assert.Multiple(() =>
        {
            Assert.That(bulk.StatusCode, Is.EqualTo(403));
            Assert.That(bulk.Error, Is.EqualTo(ResourceAccess.AccessDenied));
            Assert.That(markAll.StatusCode, Is.EqualTo(403));
        });
        Assert.That(await _f.Db.ReadAsync(c => c.InboundEmails.CountAsync()), Is.EqualTo(1), "nothing was deleted");
    }

    // ---- list -------------------------------------------------------------------------------------------------------------------------

    [Test]
    public async Task List_NewestFirst_WithTheAssignmentAndTheCountOfRealAttachments()
    {
        var application = await _f.AddApplicationAsync("jana@example.test", "Eliška", "Svobodová");
        await _f.AddEmailAsync(e => { e.Subject = "Starší"; e.ReceivedAt = InboxFixture.Now.AddDays(-2); });
        var newer = await _f.AddEmailAsync(
            e =>
            {
                e.Subject = "Novější";
                e.ReceivedAt = InboxFixture.Now.AddHours(-1);
                e.ApplicationId = application.Id;
                e.CampId = _f.CampId;
                e.AssignmentSource = InboundAssignmentSource.Thread;
                e.SenderVerification = SenderVerificationStatus.Verified;
            },
            attachments:
            [
                InboxFixture.Attachment("a.pdf"),
                InboxFixture.Attachment("logo.png", "image/png", partIndex: 2, isInline: true)
            ]);

        var (response, _, status) = await List();

        Assert.That(status, Is.EqualTo(200));
        Assert.That(response!.Items.Select(i => i.Subject), Is.EqualTo(new[] { "Novější", "Starší" }));
        var first = response.Items[0];
        Assert.Multiple(() =>
        {
            Assert.That(first.Id, Is.EqualTo(newer.Id));
            Assert.That(first.AttachmentCount, Is.EqualTo(1), "an inline image is not an attachment");
            Assert.That(first.CampName, Is.EqualTo("Letní tábor"));
            Assert.That(first.ApplicationChildName, Is.EqualTo("Eliška Svobodová"));
            Assert.That(first.AssignmentSource, Is.EqualTo(InboundAssignmentSource.Thread));
            Assert.That(first.SenderVerification, Is.EqualTo(SenderVerificationStatus.Verified));
            Assert.That(first.IsRead, Is.False);
            Assert.That(response.TotalCount, Is.EqualTo(2));
        });
    }

    [Test]
    public async Task List_MailboxAndArchive_AreTwoLists()
    {
        await _f.AddEmailAsync(e => e.Subject = "V poště");
        await _f.AddEmailAsync(e => { e.Subject = "V archivu"; e.ArchivedAt = InboxFixture.Now.AddDays(-1); });

        var mailbox = (await List()).Response!;
        var archive = (await List(AllOfMailbox with { Archived = true })).Response!;

        Assert.That(mailbox.Items.Select(i => i.Subject), Is.EqualTo(new[] { "V poště" }));
        Assert.That(archive.Items.Select(i => i.Subject), Is.EqualTo(new[] { "V archivu" }));
        Assert.That(archive.Items[0].IsArchived, Is.True);
    }

    [Test]
    public async Task List_Filters_ByUnreadCampApplicationAndUnassigned()
    {
        var application = await _f.AddApplicationAsync("jana@example.test");
        var otherCamp = await _f.AddCampAsync(name: "Jiný tábor");
        await _f.AddEmailAsync(e => { e.Subject = "Nepřiřazená nepřečtená"; });
        await _f.AddEmailAsync(e => { e.Subject = "Nepřiřazená přečtená"; e.ReadAt = InboxFixture.Now; });
        await _f.AddEmailAsync(e => { e.Subject = "K přihlášce"; e.ApplicationId = application.Id; e.CampId = _f.CampId; });
        await _f.AddEmailAsync(e => { e.Subject = "K jinému táboru"; e.CampId = otherCamp.Id; });

        async Task<string[]> Subjects(InboxFilter filter) =>
            [.. (await List(filter)).Response!.Items.Select(i => i.Subject).Order(StringComparer.Ordinal)];

        await Assert.MultipleAsync(async () =>
        {
            Assert.That(await Subjects(AllOfMailbox with { UnreadOnly = true }),
                Is.EqualTo(new[] { "K jinému táboru", "K přihlášce", "Nepřiřazená nepřečtená" }));
            Assert.That(await Subjects(AllOfMailbox with { Unassigned = true }),
                Is.EqualTo(new[] { "Nepřiřazená nepřečtená", "Nepřiřazená přečtená" }));
            Assert.That(await Subjects(AllOfMailbox with { CampId = _f.CampId }), Is.EqualTo(new[] { "K přihlášce" }));
            Assert.That(await Subjects(AllOfMailbox with { CampId = otherCamp.Id }), Is.EqualTo(new[] { "K jinému táboru" }));
            Assert.That(await Subjects(AllOfMailbox with { ApplicationId = application.Id }), Is.EqualTo(new[] { "K přihlášce" }));
            Assert.That(await Subjects(AllOfMailbox with { Unassigned = true, UnreadOnly = true }), Is.EqualTo(new[] { "Nepřiřazená nepřečtená" }));
        });
    }

    [TestCase("tabor", "Dotaz na tábor")]
    [TestCase("TÁBOR", "Dotaz na tábor")]
    [TestCase("novakova", "Od Nováková")]
    [TestCase("pepa@firma", "Od Pepy")]
    [TestCase("  tabor  ", "Dotaz na tábor")]
    public async Task List_Search_LooksIntoSubjectAndSender_WithoutCaseAndDiacritics(string search, string expectedSubject)
    {
        await _f.AddEmailAsync(e => { e.Subject = "Dotaz na tábor"; e.FromAddress = "x@example.test"; e.FromName = "Někdo"; });
        await _f.AddEmailAsync(e => { e.Subject = "Od Nováková"; e.FromAddress = "y@example.test"; e.FromName = "Jana Nováková"; });
        await _f.AddEmailAsync(e => { e.Subject = "Od Pepy"; e.FromAddress = "pepa@firma.example"; e.FromName = "Pepa"; });

        var (response, _, _) = await List(AllOfMailbox with { Search = search });

        Assert.That(response!.Items.Select(i => i.Subject), Is.EqualTo(new[] { expectedSubject }));
    }

    [Test]
    public async Task List_Paging_SplitsTheNewestFirst()
    {
        for (var i = 0; i < 5; i++)
        {
            var hours = i;
            await _f.AddEmailAsync(e => { e.Subject = $"Zpráva {hours}"; e.ReceivedAt = InboxFixture.Now.AddHours(-hours); });
        }

        var (second, _, _) = await List(page: 2, pageSize: 2);

        Assert.That(second!.Items.Select(i => i.Subject), Is.EqualTo(new[] { "Zpráva 2", "Zpráva 3" }));
        Assert.That(second.TotalCount, Is.EqualTo(5));
        Assert.That(second.TotalPages, Is.EqualTo(3));
    }

    [Test]
    public async Task UnreadCount_CountsOnlyUnreadOnesOutsideTheArchive_OfThisMailbox()
    {
        var (foreign, _) = await _f.AddForeignOrganizerAsync();
        await _f.AddEmailAsync();
        await _f.AddEmailAsync();
        await _f.AddEmailAsync(e => e.ReadAt = InboxFixture.Now);
        await _f.AddEmailAsync(e => e.ArchivedAt = InboxFixture.Now);
        await _f.AddEmailAsync(organizerId: foreign.Id);

        var (response, _, status) = await _service.GetUnreadCountAsync(_f.OrganizerId, _f.OwnerUserId, false);

        Assert.That(status, Is.EqualTo(200));
        Assert.That(response!.UnreadCount, Is.EqualTo(2));
    }

    [Test]
    public async Task UnreadCount_WithACamp_CountsOnlyTheUnreadEmailsOfThatCamp()
    {
        var otherCamp = await _f.AddCampAsync(name: "Jiný tábor");
        await _f.AddEmailAsync(e => e.CampId = _f.CampId);
        await _f.AddEmailAsync(e => e.CampId = _f.CampId);
        await _f.AddEmailAsync(e => { e.CampId = _f.CampId; e.ReadAt = InboxFixture.Now; });
        await _f.AddEmailAsync(e => { e.CampId = _f.CampId; e.ArchivedAt = InboxFixture.Now; });
        await _f.AddEmailAsync(e => e.CampId = otherCamp.Id);
        await _f.AddEmailAsync();

        var ofCamp = (await _service.GetUnreadCountAsync(_f.OrganizerId, _f.OwnerUserId, false, _f.CampId)).Response!;
        var ofOther = (await _service.GetUnreadCountAsync(_f.OrganizerId, _f.OwnerUserId, false, otherCamp.Id)).Response!;
        var ofAll = (await _service.GetUnreadCountAsync(_f.OrganizerId, _f.OwnerUserId, false)).Response!;

        Assert.Multiple(() =>
        {
            Assert.That(ofCamp.UnreadCount, Is.EqualTo(2));
            Assert.That(ofOther.UnreadCount, Is.EqualTo(1));
            Assert.That(ofAll.UnreadCount, Is.EqualTo(4), "without a camp the whole mailbox");
        });
    }

    [Test]
    public async Task UnreadCount_OfACampOfAnotherOrganizer_CountsNothing()
    {
        var (foreign, foreignCamp) = await _f.AddForeignOrganizerAsync();
        await _f.AddEmailAsync(organizerId: foreign.Id, configure: e => e.CampId = foreignCamp.Id);
        await _f.AddEmailAsync();

        var (response, _, status) = await _service.GetUnreadCountAsync(_f.OrganizerId, _f.OwnerUserId, false, foreignCamp.Id);

        Assert.That(status, Is.EqualTo(200));
        Assert.That(response!.UnreadCount, Is.Zero, "the mail of the other organizer is not this mailbox's");
    }

    [Test]
    public async Task List_ShowsThePreview_AndWhichEmailsWereAnswered()
    {
        await _f.AddEmailAsync(e => { e.Subject = "Bez odpovědi"; e.Preview = "Dobrý den, ptám se."; e.ReceivedAt = InboxFixture.Now.AddHours(-3); });
        var answered = await _f.AddEmailAsync(e => { e.Subject = "Odpovězená"; e.Preview = "Přijdeme."; e.ReceivedAt = InboxFixture.Now.AddHours(-2); });
        var failedOnly = await _f.AddEmailAsync(e => { e.Subject = "Odpověď nedošla"; e.ReceivedAt = InboxFixture.Now.AddHours(-1); });
        await _f.AddReplyAsync(answered);
        await _f.AddReplyAsync(failedOnly, r => r.DeliveryStatus = EmailDeliveryStatus.Failed);

        var items = (await List()).Response!.Items.ToDictionary(i => i.Subject);

        Assert.Multiple(() =>
        {
            Assert.That(items["Bez odpovědi"].Preview, Is.EqualTo("Dobrý den, ptám se."));
            Assert.That(items["Odpovězená"].Preview, Is.EqualTo("Přijdeme."));
            Assert.That(items["Bez odpovědi"].IsReplied, Is.False);
            Assert.That(items["Odpovězená"].IsReplied, Is.True);
            Assert.That(items["Odpověď nedošla"].IsReplied, Is.False, "an answer that did not leave does not make the e-mail answered");
        });
    }

    // ---- detail -----------------------------------------------------------------------------------------------------------------------

    [Test]
    public async Task Detail_ShowsTheAnswersSentToTheEmail_OldestFirst_WithTheirAttachmentsAndStatus()
    {
        var email = await _f.AddEmailAsync();
        var other = await _f.AddEmailAsync();
        await _f.AddReplyAsync(email, r => { r.SentAt = InboxFixture.Now.AddMinutes(-10); r.Body = "Druhá odpověď"; r.DeliveryStatus = EmailDeliveryStatus.Failed; });
        await _f.AddReplyAsync(
            email,
            r => { r.SentAt = InboxFixture.Now.AddMinutes(-30); r.Body = "První odpověď"; r.Recipient = "jana@example.test"; r.Subject = "Re: Dotaz k táboru"; },
            ("plán.pdf", 2048), ("a.png", 10));
        await _f.AddReplyAsync(other, r => r.Body = "Odpověď na jinou zprávu");

        var (response, _, status) = await Detail(email.Id);

        Assert.That(status, Is.EqualTo(200));
        var replies = response!.Replies;
        Assert.That(replies.Select(r => r.Body), Is.EqualTo(new[] { "První odpověď", "Druhá odpověď" }));
        Assert.Multiple(() =>
        {
            Assert.That(replies[0].Recipient, Is.EqualTo("jana@example.test"));
            Assert.That(replies[0].Subject, Is.EqualTo("Re: Dotaz k táboru"));
            Assert.That(replies[0].SentAt, Is.EqualTo(InboxFixture.Now.AddMinutes(-30)));
            Assert.That(replies[0].DeliveryStatus, Is.EqualTo(EmailDeliveryStatus.Sent));
            Assert.That(replies[0].Attachments.Select(a => (a.FileName, a.Size)), Is.EqualTo(new[] { ("a.png", 10L), ("plán.pdf", 2048L) }));
            Assert.That(replies[1].DeliveryStatus, Is.EqualTo(EmailDeliveryStatus.Failed));
            Assert.That(replies[1].Attachments, Is.Empty);
        });
    }

    [Test]
    public async Task Detail_OfAnEmailNobodyAnswered_HasNoAnswers()
    {
        var email = await _f.AddEmailAsync();

        var (response, _, _) = await Detail(email.Id);

        Assert.That(response!.Replies, Is.Empty);
    }

    [Test]
    public async Task Detail_ShowsTheMessage_WithSanitizedHtmlAndItsAttachments()
    {
        var email = await _f.AddEmailAsync(
            e =>
            {
                e.HtmlBody = "<p>Dobrý den</p><script>alert(1)</script><img src=\"https://tracker.example/p.gif\"><a href=\"https://example.test\">odkaz</a>";
                e.Cc = "ucetni@example.test";
                e.SentDate = InboxFixture.Now.AddHours(-3);
            },
            attachments:
            [
                InboxFixture.Attachment("druha.pdf", partIndex: 3, size: 20),
                InboxFixture.Attachment("prvni.pdf", partIndex: 1, size: 10)
            ]);

        var (detail, _, status) = await Detail(email.Id);

        Assert.That(status, Is.EqualTo(200));
        Assert.Multiple(() =>
        {
            Assert.That(detail!.TextBody, Is.EqualTo("Dobrý den, ptám se na tábor."));
            Assert.That(detail.SafeHtml,
                Is.EqualTo("<p>Dobrý den</p><a href=\"https://example.test\" target=\"_blank\" rel=\"noopener noreferrer\">odkaz</a>"));
            Assert.That(detail.Cc, Is.EqualTo("ucetni@example.test"));
            Assert.That(detail.SentDate, Is.EqualTo(InboxFixture.Now.AddHours(-3)));
            Assert.That(detail.Attachments.Select(a => a.FileName), Is.EqualTo(new[] { "prvni.pdf", "druha.pdf" }), "in the order of the message");
            Assert.That(detail.IsRead, Is.False, "opening the e-mail does not read it: PATCH does");
        });
        Assert.That((await _f.Db.ReadAsync(c => c.InboundEmails.SingleAsync())).ReadAt, Is.Null);
    }

    [TestCase("")]
    [TestCase("   ")]
    [TestCase("<script>alert(1)</script>")]
    public async Task Detail_WithoutUsableHtml_HasNoSafeHtml(string html)
    {
        var email = await _f.AddEmailAsync(e => e.HtmlBody = html);

        Assert.That((await Detail(email.Id)).Response!.SafeHtml, Is.Null);
    }

    [Test]
    public async Task Detail_ReadsTheReasonOfTheVerification_FromItsJson()
    {
        var email = await _f.AddEmailAsync(e =>
        {
            e.SenderVerification = SenderVerificationStatus.Unverified;
            e.SenderVerificationDetail = "{\"Status\":\"Unverified\",\"Reason\":\"Odesílatel nebyl ověřen: doména example.test nepublikuje politiku DMARC.\"}";
        });

        var detail = (await Detail(email.Id)).Response!;

        Assert.That(detail.SenderVerification, Is.EqualTo(SenderVerificationStatus.Unverified));
        Assert.That(detail.SenderVerificationReason, Is.EqualTo("Odesílatel nebyl ověřen: doména example.test nepublikuje politiku DMARC."));
    }

    [TestCase(null)]
    [TestCase("not json")]
    [TestCase("[1,2]")]
    [TestCase("{\"Status\":\"Unknown\"}")]
    [TestCase("{\"Reason\":42}")]
    public async Task Detail_WithoutAReadableReason_HasNone(string? detail)
    {
        var email = await _f.AddEmailAsync(e => e.SenderVerificationDetail = detail);

        Assert.That((await Detail(email.Id)).Response!.SenderVerificationReason, Is.Null);
    }

    [Test]
    public async Task Detail_WarnsAboutADuplicatedMessageId()
    {
        var conflicting = await _f.AddEmailAsync();
        await _f.Db.ReadAsync(async c =>
        {
            var message = await c.InboundMessages.SingleAsync(m => m.Id == conflicting.InboundMessageId);
            message.LastError = InboundMailFailure.MessageIdConflict;
            await c.SaveChangesAsync();
            return 0;
        });
        var plain = await _f.AddEmailAsync();

        Assert.That((await Detail(conflicting.Id)).Response!.HasMessageIdConflict, Is.True);
        Assert.That((await Detail(plain.Id)).Response!.HasMessageIdConflict, Is.False);
    }

    [Test]
    public async Task Detail_ReplyAddress_IsTheReplyToOtherwiseTheSender_AndAnAutomaticMessageCannotBeAnswered()
    {
        var withReplyTo = await _f.AddEmailAsync(e => e.ReplyTo = "Kancelář <kancelar@example.test>");
        var plain = await _f.AddEmailAsync();
        var automatic = await _f.AddEmailAsync(e => e.IsAutomatic = true);
        var noAddress = await _f.AddEmailAsync(e => e.FromAddress = string.Empty);

        var first = (await Detail(withReplyTo.Id)).Response!;
        var second = (await Detail(plain.Id)).Response!;
        var third = (await Detail(automatic.Id)).Response!;
        var fourth = (await Detail(noAddress.Id)).Response!;

        Assert.Multiple(() =>
        {
            Assert.That(first.ReplyAddress, Is.EqualTo("kancelar@example.test"));
            Assert.That(first.CanReply, Is.True);
            Assert.That(second.ReplyAddress, Is.EqualTo("jana@example.test"));
            Assert.That(second.CanReply, Is.True);
            Assert.That(third.IsAutomatic, Is.True);
            Assert.That(third.CanReply, Is.False);
            Assert.That(fourth.ReplyAddress, Is.Null);
            Assert.That(fourth.CanReply, Is.False);
        });
    }

    // ---- suggestions ------------------------------------------------------------------------------------------------------------------

    [Test]
    public async Task Detail_SuggestsTheApplicationsOfTheSender_ByTheParentAndByTheGuardians_WithoutCase()
    {
        var byParent = await _f.AddApplicationAsync("Jana@Example.test", "Adam", "Dvořák");
        var byGuardian = await _f.AddApplicationAsync("otec@example.test", "Barbora", "Dvořáková", guardianEmail: "JANA@example.TEST");
        var bySecondGuardian = await _f.AddApplicationAsync("x@example.test", "Cyril", "Dvořák", secondGuardianEmail: "jana@example.test");
        await _f.AddApplicationAsync("jiny@example.test", "Dana", "Jiná");
        var email = await _f.AddEmailAsync();

        var suggestions = (await Detail(email.Id)).Response!.Suggestions;

        Assert.That(suggestions.Select(s => s.ApplicationId), Is.EquivalentTo(new[] { byParent.Id, byGuardian.Id, bySecondGuardian.Id }));
        Assert.Multiple(() =>
        {
            Assert.That(suggestions.Single(s => s.ApplicationId == byParent.Id).SenderMatch, Is.EqualTo(InboxSenderMatch.Parent));
            Assert.That(suggestions.Single(s => s.ApplicationId == byGuardian.Id).SenderMatch, Is.EqualTo(InboxSenderMatch.PrimaryGuardian));
            Assert.That(suggestions.Single(s => s.ApplicationId == bySecondGuardian.Id).SenderMatch, Is.EqualTo(InboxSenderMatch.SecondaryGuardian));
            Assert.That(suggestions.Single(s => s.ApplicationId == byParent.Id).ChildName, Is.EqualTo("Adam Dvořák"));
            Assert.That(suggestions.Single(s => s.ApplicationId == byParent.Id).CampName, Is.EqualTo("Letní tábor"));
            Assert.That(suggestions.Single(s => s.ApplicationId == byParent.Id).Status, Is.EqualTo(ApplicationStatus.New));
        });
    }

    // D-121: the address of a guardian is a text the parent wrote, so an application that only names the address of the sender as a guardian's never stands before the application of his own
    // account, however new it is: the organizer sees the family's first, and the picker starts with it.
    [Test]
    public async Task Detail_PutsTheApplicationOfTheAccountFirst_AlthoughAnApplicationThatNamesTheAddressAsAGuardianIsNewer()
    {
        var ofTheFamily = await _f.AddApplicationAsync("jana@example.test", "Adam", "Dvořák", submittedAt: InboxFixture.Now.AddDays(-30));
        var byPrimary = await _f.AddApplicationAsync("utocnik1@example.test", "Barbora", "Cizí", guardianEmail: "jana@example.test", submittedAt: InboxFixture.Now.AddDays(-1));
        var bySecond = await _f.AddApplicationAsync("utocnik2@example.test", "Cyril", "Cizí", secondGuardianEmail: "JANA@example.test", submittedAt: InboxFixture.Now.AddDays(-2));
        var email = await _f.AddEmailAsync();

        var suggestions = (await Detail(email.Id)).Response!.Suggestions;

        Assert.That(suggestions.Select(s => s.ApplicationId), Is.EqualTo(new[] { ofTheFamily.Id, byPrimary.Id, bySecond.Id }));
        Assert.That(suggestions.Select(s => s.SenderMatch), Is.EqualTo(new[] { InboxSenderMatch.Parent, InboxSenderMatch.PrimaryGuardian, InboxSenderMatch.SecondaryGuardian }));
    }

    // The limit is applied after the order: a parent who makes a dozen applications that name the address as his guardian does not push the family's own application out of the list.
    [Test]
    public async Task Detail_KeepsTheApplicationOfTheAccountAmongTheSuggestions_WhenManyNewerOnesNameTheAddressAsAGuardian()
    {
        var ofTheFamily = await _f.AddApplicationAsync("jana@example.test", "Adam", "Dvořák", submittedAt: InboxFixture.Now.AddDays(-60));
        for (var i = 0; i < 12; i++)
        {
            await _f.AddApplicationAsync($"utocnik{i}@example.test", "Dítě", $"Cizí{i}", secondGuardianEmail: "jana@example.test", submittedAt: InboxFixture.Now.AddDays(-1).AddMinutes(i));
        }

        var email = await _f.AddEmailAsync();

        var suggestions = (await Detail(email.Id)).Response!.Suggestions;

        Assert.That(suggestions[0].ApplicationId, Is.EqualTo(ofTheFamily.Id));
        Assert.That(suggestions[0].SenderMatch, Is.EqualTo(InboxSenderMatch.Parent));
    }

    [Test]
    public async Task CandidatesOfAnEmail_PutTheApplicationOfTheAccountFirst_AlthoughAnApplicationThatNamesTheAddressAsAGuardianIsNewer()
    {
        var ofTheFamily = await _f.AddApplicationAsync("jana@example.test", "Adam", "Dvořák", submittedAt: InboxFixture.Now.AddDays(-30));
        var bySecond = await _f.AddApplicationAsync("utocnik@example.test", "Cyril", "Cizí", secondGuardianEmail: "jana@example.test", submittedAt: InboxFixture.Now.AddDays(-1));
        var email = await _f.AddEmailAsync();

        var (response, _, _) = await _service.FindApplicationCandidatesAsync(_f.OrganizerId, _f.OwnerUserId, false, email.Id, null);

        Assert.That(response!.Select(c => c.ApplicationId), Is.EqualTo(new[] { ofTheFamily.Id, bySecond.Id }));
    }

    [Test]
    public async Task Detail_NeverSuggests_ADraft_AnApplicationOfADeletedCamp_OrOfAnotherOrganizer()
    {
        var (_, foreignCamp) = await _f.AddForeignOrganizerAsync();
        var deletedCamp = await _f.AddCampAsync(name: "Smazaný", deletedAt: InboxFixture.Now.AddDays(-1));
        await _f.AddApplicationAsync("jana@example.test", submitted: false);
        await _f.AddApplicationAsync("jana@example.test", campId: deletedCamp.Id);
        await _f.AddApplicationAsync("jana@example.test", campId: foreignCamp.Id);
        var valid = await _f.AddApplicationAsync("jana@example.test", "Platná", "Přihláška");
        var email = await _f.AddEmailAsync();

        var suggestions = (await Detail(email.Id)).Response!.Suggestions;

        Assert.That(suggestions.Select(s => s.ApplicationId), Is.EqualTo(new[] { valid.Id }));
    }

    [Test]
    public async Task Detail_PutsTheAssignedApplicationFirst_EvenWhenTheSenderIsNotItsParent()
    {
        var assigned = await _f.AddApplicationAsync("jina@example.test", "Přiřazená", "Přihláška");
        var bySender = await _f.AddApplicationAsync("jana@example.test", "Podle", "Odesílatele");
        var email = await _f.AddEmailAsync(e => { e.ApplicationId = assigned.Id; e.CampId = _f.CampId; });

        var detail = (await Detail(email.Id)).Response!;

        Assert.That(detail.Suggestions.Select(s => s.ApplicationId), Is.EqualTo(new[] { assigned.Id, bySender.Id }));
        Assert.That(detail.Suggestions[0].SenderMatch, Is.EqualTo(InboxSenderMatch.None));
        Assert.That(detail.ApplicationId, Is.EqualTo(assigned.Id));
        Assert.That(detail.ApplicationChildName, Is.EqualTo("Přiřazená Přihláška"));
        Assert.That(detail.CampName, Is.EqualTo("Letní tábor"));
    }

    [Test]
    public async Task Detail_OfAMessageWithoutAnAddress_SuggestsNothing()
    {
        await _f.AddApplicationAsync("jana@example.test");
        var email = await _f.AddEmailAsync(e => e.FromAddress = string.Empty);

        Assert.That((await Detail(email.Id)).Response!.Suggestions, Is.Empty);
    }

    [Test]
    public async Task Candidates_WithASearch_FindByTheChildTheGuardianOrTheParent_NotBySender()
    {
        var byChild = await _f.AddApplicationAsync("a@example.test", "Šimon", "Král");
        var byGuardian = await _f.AddApplicationAsync("b@example.test", "Tereza", "Malá", guardianEmail: "kral.otec@example.test");
        var byParent = await _f.AddApplicationAsync("kralova@example.test", "Uršula", "Černá");
        await _f.AddApplicationAsync("jana@example.test", "Jana", "Odesílatelka");
        await _f.AddApplicationAsync("zzz@example.test", "Zdeněk", "Zelený");
        var email = await _f.AddEmailAsync();

        var (response, _, status) = await _service.FindApplicationCandidatesAsync(_f.OrganizerId, _f.OwnerUserId, false, email.Id, "KRAL");

        Assert.That(status, Is.EqualTo(200));
        Assert.That(response!.Select(c => c.ApplicationId), Is.EquivalentTo(new[] { byChild.Id, byGuardian.Id, byParent.Id }));
    }

    [Test]
    public async Task Candidates_WithoutASearch_AreTheSuggestions()
    {
        var bySender = await _f.AddApplicationAsync("jana@example.test");
        await _f.AddApplicationAsync("jiny@example.test");
        var email = await _f.AddEmailAsync();

        var (response, _, _) = await _service.FindApplicationCandidatesAsync(_f.OrganizerId, _f.OwnerUserId, false, email.Id, "  ");

        Assert.That(response!.Select(c => c.ApplicationId), Is.EqualTo(new[] { bySender.Id }));
    }

    [Test]
    public async Task Candidates_AreLimitedToTwenty_NewestSubmittedFirst()
    {
        for (var i = 0; i < InboxService.CandidateLimit + 5; i++)
        {
            await _f.AddApplicationAsync($"rodic{i}@example.test", "Dítě", $"Číslo{i}");
        }

        var email = await _f.AddEmailAsync();
        var (response, _, _) = await _service.FindApplicationCandidatesAsync(_f.OrganizerId, _f.OwnerUserId, false, email.Id, "Dítě");

        Assert.That(response!, Has.Count.EqualTo(InboxService.CandidateLimit));
    }

    [Test]
    public async Task CandidatesBySenders_AreThoseOfEachSender_AsTheSuggestionsOfAnEmailOfThatSenderWould_InOneCall()
    {
        var byParent = await _f.AddApplicationAsync("Jana@Example.test", "Adam", "Dvořák");
        var byGuardian = await _f.AddApplicationAsync("otec@example.test", "Barbora", "Dvořáková", guardianEmail: "JANA@example.TEST");
        var bySecondGuardian = await _f.AddApplicationAsync("x@example.test", "Cyril", "Dvořák", secondGuardianEmail: "jana@example.test");
        var ofPetr = await _f.AddApplicationAsync("petr@example.test", "Dana", "Petrová");
        await _f.AddApplicationAsync("jiny@example.test", "Emil", "Jiný");
        var forJana = await _f.AddEmailAsync();

        var (bySenders, error, status) = await _service.FindApplicationCandidatesBySendersAsync(
            _f.OrganizerId, _f.OwnerUserId, false, ["jana@example.test", "PETR@example.test", "nikdo@example.test"], 3);
        var single = (await _service.FindApplicationCandidatesAsync(_f.OrganizerId, _f.OwnerUserId, false, forJana.Id, null)).Response!;

        Assert.That(status, Is.EqualTo(200), error);
        Assert.That(bySenders!.Keys, Is.EquivalentTo(new[] { "jana@example.test", "PETR@example.test", "nikdo@example.test" }));
        Assert.Multiple(() =>
        {
            Assert.That(bySenders["jana@example.test"].Select(c => c.ApplicationId), Is.EquivalentTo(new[] { byParent.Id, byGuardian.Id, bySecondGuardian.Id }));
            Assert.That(bySenders["jana@example.test"].Select(c => (c.ApplicationId, c.SenderMatch)), Is.EquivalentTo(single.Select(c => (c.ApplicationId, c.SenderMatch))),
                "the same answer as the one query per e-mail gave");
            Assert.That(bySenders["jana@example.test"].Single(c => c.ApplicationId == byGuardian.Id).SenderMatch, Is.EqualTo(InboxSenderMatch.PrimaryGuardian));
            Assert.That(bySenders["PETR@example.test"].Select(c => c.ApplicationId), Is.EqualTo(new[] { ofPetr.Id }), "the address is found without regard to case");
            Assert.That(bySenders["PETR@example.test"][0].SenderMatch, Is.EqualTo(InboxSenderMatch.Parent));
            Assert.That(bySenders["nikdo@example.test"], Is.Empty, "an address that is nobody's has an empty list, not a missing one");
        });
    }

    [Test]
    public async Task CandidatesBySenders_PutTheApplicationOfTheAccountFirst_AlsoWhenOnlyOneIsTaken()
    {
        var ofTheFamily = await _f.AddApplicationAsync("jana@example.test", "Adam", "Dvořák", submittedAt: InboxFixture.Now.AddDays(-30));
        await _f.AddApplicationAsync("utocnik@example.test", "Cyril", "Cizí", secondGuardianEmail: "jana@example.test", submittedAt: InboxFixture.Now.AddDays(-1));

        var (bySenders, _, _) = await _service.FindApplicationCandidatesBySendersAsync(_f.OrganizerId, _f.OwnerUserId, false, ["jana@example.test"], 1);

        Assert.That(bySenders!["jana@example.test"].Select(c => c.ApplicationId), Is.EqualTo(new[] { ofTheFamily.Id }));
    }

    [Test]
    public async Task CandidatesBySenders_AreLimitedPerSender_NewestFirst_AndNeverASenderTakesTheOthersPlace()
    {
        var oldest = await _f.AddApplicationAsync("jana@example.test", "Dítě", "Nejstarší", submittedAt: InboxFixture.Now.AddDays(-10));
        await _f.AddApplicationAsync("jana@example.test", "Dítě", "Druhé", submittedAt: InboxFixture.Now.AddDays(-9));
        var third = await _f.AddApplicationAsync("jana@example.test", "Dítě", "Třetí", submittedAt: InboxFixture.Now.AddDays(-8));
        var newest = await _f.AddApplicationAsync("jana@example.test", "Dítě", "Nejnovější", submittedAt: InboxFixture.Now.AddDays(-7));
        var ofPetr = await _f.AddApplicationAsync("petr@example.test", "Dítě", "Petrovo", submittedAt: InboxFixture.Now.AddDays(-11));

        var (bySenders, _, _) = await _service.FindApplicationCandidatesBySendersAsync(
            _f.OrganizerId, _f.OwnerUserId, false, ["jana@example.test", "petr@example.test"], 2);

        Assert.That(bySenders!["jana@example.test"], Has.Count.EqualTo(2));
        Assert.That(bySenders["jana@example.test"].Select(c => c.ApplicationId), Is.EqualTo(new[] { newest.Id, third.Id }), "the newest submitted first, two of them");
        Assert.That(bySenders["jana@example.test"].Select(c => c.ApplicationId), Does.Not.Contain(oldest.Id));
        Assert.That(bySenders["petr@example.test"].Select(c => c.ApplicationId), Is.EqualTo(new[] { ofPetr.Id }));
    }

    [Test]
    public async Task CandidatesBySenders_NeverOffer_ADraft_AnApplicationOfADeletedCamp_OrOfAnotherOrganizer()
    {
        var (_, foreignCamp) = await _f.AddForeignOrganizerAsync();
        var deletedCamp = await _f.AddCampAsync(name: "Smazaný", deletedAt: InboxFixture.Now.AddDays(-1));
        await _f.AddApplicationAsync("jana@example.test", submitted: false);
        await _f.AddApplicationAsync("jana@example.test", campId: deletedCamp.Id);
        await _f.AddApplicationAsync("jana@example.test", campId: foreignCamp.Id);
        var valid = await _f.AddApplicationAsync("jana@example.test", "Platná", "Přihláška");

        var (bySenders, _, _) = await _service.FindApplicationCandidatesBySendersAsync(_f.OrganizerId, _f.OwnerUserId, false, ["jana@example.test"], 3);

        Assert.That(bySenders!["jana@example.test"].Select(c => c.ApplicationId), Is.EqualTo(new[] { valid.Id }));
    }

    [Test]
    public async Task CandidatesBySenders_IgnoreBlankAddresses_AndAskForEachAddressOnce()
    {
        var application = await _f.AddApplicationAsync("jana@example.test");

        var (bySenders, _, status) = await _service.FindApplicationCandidatesBySendersAsync(
            _f.OrganizerId, _f.OwnerUserId, false, ["", "  ", "jana@example.test", "JANA@example.test", " jana@example.test "], 3);
        var (none, _, noneStatus) = await _service.FindApplicationCandidatesBySendersAsync(_f.OrganizerId, _f.OwnerUserId, false, [], 3);

        Assert.That(status, Is.EqualTo(200));
        Assert.That(bySenders!.Keys, Is.EqualTo(new[] { "jana@example.test" }), "blank ones are no senders, the same address in another case or with spaces is one");
        Assert.That(bySenders["jana@example.test"].Select(c => c.ApplicationId), Is.EqualTo(new[] { application.Id }));
        Assert.That(noneStatus, Is.EqualTo(200));
        Assert.That(none, Is.Empty);
    }

    // ---- search of applications for the AI assistant ----------------------------------------------------------------------------------

    [Test]
    public async Task Search_FindsByTheChildTheGuardiansAndTheParent_NewestFirst()
    {
        var byChild = await _f.AddApplicationAsync("a@example.test", "Šimon", "Král", submittedAt: InboxFixture.Now.AddDays(-5));
        var byGuardian = await _f.AddApplicationAsync("b@example.test", "Tereza", "Malá", guardianEmail: "kral.otec@example.test", submittedAt: InboxFixture.Now.AddDays(-4));
        var byParent = await _f.AddApplicationAsync("kralova@example.test", "Uršula", "Černá", submittedAt: InboxFixture.Now.AddDays(-3));
        var bySecondGuardianEmail = await _f.AddApplicationAsync("c@example.test", "Viktor", "Nový", secondGuardianEmail: "kral.strycek@example.test", submittedAt: InboxFixture.Now.AddDays(-2));
        await _f.AddApplicationAsync("zzz@example.test", "Zdeněk", "Zelený");

        var (response, _, status) = await _service.SearchApplicationsAsync(_f.OrganizerId, _f.OwnerUserId, false, "KRAL", null, 10);

        Assert.That(status, Is.EqualTo(200));
        Assert.That(response!.Select(c => c.ApplicationId), Is.EqualTo(new[] { bySecondGuardianEmail.Id, byParent.Id, byGuardian.Id, byChild.Id }), "newest submitted first");
    }

    [Test]
    public async Task Search_FindsTheSecondGuardian_ByTheName()
    {
        var application = await _f.AddApplicationAsync("a@example.test", "Viktor", "Nový", secondGuardianEmail: "x@example.test");
        await _f.AddApplicationAsync("b@example.test", "Zdeněk", "Zelený");

        // The fixture names the second guardian "Petr <child's last name>".
        var (response, _, _) = await _service.SearchApplicationsAsync(_f.OrganizerId, _f.OwnerUserId, false, "petr nov", null, 10);

        Assert.That(response!.Select(c => c.ApplicationId), Is.EqualTo(new[] { application.Id }));
    }

    [Test]
    public async Task Search_AppliesTheEventAndTheLimitBeforeTheCut_SoAMatchOfTheEventIsNotLostBehindNewerOnes()
    {
        var other = await _f.AddCampAsync(name: "Jiný tábor");
        var ofTheEvent = await _f.AddApplicationAsync("a@example.test", "Dítě", "Starší", submittedAt: InboxFixture.Now.AddDays(-20));
        for (var i = 0; i < InboxService.CandidateLimit + 5; i++)
        {
            await _f.AddApplicationAsync($"rodic{i}@example.test", "Dítě", $"Novější{i}", campId: other.Id, submittedAt: InboxFixture.Now.AddDays(-1).AddMinutes(-i));
        }

        var (inTheEvent, _, _) = await _service.SearchApplicationsAsync(_f.OrganizerId, _f.OwnerUserId, false, "Dítě", _f.CampId, 10);
        var (withoutTheEvent, _, _) = await _service.SearchApplicationsAsync(_f.OrganizerId, _f.OwnerUserId, false, "Dítě", null, 10);

        Assert.That(inTheEvent!.Select(c => c.ApplicationId), Is.EqualTo(new[] { ofTheEvent.Id }), "newer matches of another event do not push it out of the first 20");
        Assert.That(withoutTheEvent!, Has.Count.EqualTo(10), "and the limit is what the caller asked for");
        Assert.That(withoutTheEvent.Select(c => c.ApplicationId), Does.Not.Contain(ofTheEvent.Id));
    }

    [TestCase(0, 1)]
    [TestCase(-5, 1)]
    [TestCase(3, 3)]
    [TestCase(500, InboxService.CandidateLimit)]
    public async Task Search_ClampsTheLimit_ToOneToTwenty(int asked, int expected)
    {
        for (var i = 0; i < InboxService.CandidateLimit + 5; i++)
        {
            await _f.AddApplicationAsync($"rodic{i}@example.test", "Dítě", $"Číslo{i}");
        }

        var (response, _, _) = await _service.SearchApplicationsAsync(_f.OrganizerId, _f.OwnerUserId, false, "Dítě", null, asked);

        Assert.That(response!, Has.Count.EqualTo(expected));
    }

    [Test]
    public async Task Search_EqualTimesAreOrderedById_SoTwoCallsGiveTheSameOrder()
    {
        for (var i = 0; i < 6; i++)
        {
            await _f.AddApplicationAsync($"rodic{i}@example.test", "Dítě", $"Stejné{i}");
        }

        var first = (await _service.SearchApplicationsAsync(_f.OrganizerId, _f.OwnerUserId, false, "Dítě", null, 10)).Response!.Select(c => c.ApplicationId).ToList();
        var second = (await _service.SearchApplicationsAsync(_f.OrganizerId, _f.OwnerUserId, false, "Dítě", null, 10)).Response!.Select(c => c.ApplicationId).ToList();

        Assert.That(second, Is.EqualTo(first));
        Assert.That(first, Is.EqualTo(first.OrderBy(id => id)), "the same submission time: the id breaks the tie");
    }

    [TestCase("")]
    [TestCase("   ")]
    public async Task Search_WithoutAText_Is400(string text)
    {
        var (response, error, status) = await _service.SearchApplicationsAsync(_f.OrganizerId, _f.OwnerUserId, false, text, null, 10);

        Assert.That(status, Is.EqualTo(400));
        Assert.That(error, Is.EqualTo("Zadejte hledaný text."));
        Assert.That(response, Is.Null);
    }

    [Test]
    public async Task Search_NeverFinds_ADraft_AnApplicationOfADeletedCamp_OrOfAnotherOrganizer()
    {
        var (_, foreignCamp) = await _f.AddForeignOrganizerAsync();
        var deletedCamp = await _f.AddCampAsync(name: "Smazaný", deletedAt: InboxFixture.Now.AddDays(-1));
        await _f.AddApplicationAsync("a@example.test", "Dítě", "Koncept", submitted: false);
        await _f.AddApplicationAsync("b@example.test", "Dítě", "Smazaný", campId: deletedCamp.Id);
        await _f.AddApplicationAsync("c@example.test", "Dítě", "Cizí", campId: foreignCamp.Id);
        var valid = await _f.AddApplicationAsync("d@example.test", "Dítě", "Platná");

        var (response, _, _) = await _service.SearchApplicationsAsync(_f.OrganizerId, _f.OwnerUserId, false, "Dítě", null, 10);
        var (foreignEvent, _, _) = await _service.SearchApplicationsAsync(_f.OrganizerId, _f.OwnerUserId, false, "Dítě", foreignCamp.Id, 10);

        Assert.That(response!.Select(c => c.ApplicationId), Is.EqualTo(new[] { valid.Id }));
        Assert.That(foreignEvent, Is.Empty, "the id of the event of another organizer finds nothing of his");
    }

    // ---- what the senders wrote, for the classifier ----------------------------------------------------------------------------------

    [Test]
    public async Task OwnTexts_ReachPastThePreviewOfTheList_AndSkipQuotationsAndTheSignature()
    {
        var padded = new string('a', 300) + " má alergii na ořechy.";
        var withQuote = await _f.AddEmailAsync(e => e.TextBody = "> citace s alergií\nNapsal jsem nový text.\n-- \nPodpis s lékařem");
        var past = await _f.AddEmailAsync(e => e.TextBody = padded);

        var (texts, error, status) = await _service.GetOwnTextsAsync(_f.OrganizerId, _f.OwnerUserId, false, [withQuote.Id, past.Id], 2000);

        Assert.That(status, Is.EqualTo(200), error);
        Assert.That(texts![withQuote.Id], Is.EqualTo("Napsal jsem nový text."), "the quoted line and the signature are not the sender's own text");
        Assert.That(texts[past.Id], Does.EndWith("alergii na ořechy."), "the list preview would have cut it at 140 characters");
        Assert.That(texts[past.Id], Has.Length.GreaterThan(140));
    }

    [Test]
    public async Task OwnTexts_AreCutAtTheLength_AndAnEmailWithoutATextBodyHasAnEmptyText()
    {
        var big = await _f.AddEmailAsync(e => e.TextBody = string.Concat(Enumerable.Repeat("slovo ", 1000)));
        var htmlOnly = await _f.AddEmailAsync(e => { e.TextBody = string.Empty; e.HtmlBody = "<p>jen html</p>"; });

        var (texts, _, _) = await _service.GetOwnTextsAsync(_f.OrganizerId, _f.OwnerUserId, false, [big.Id, htmlOnly.Id], 100);

        Assert.That(texts![big.Id].Length, Is.LessThanOrEqualTo(100 + InboundPreview.Ellipsis.Length));
        Assert.That(texts[htmlOnly.Id], Is.Empty);
    }

    [Test]
    public async Task OwnTexts_AreOnlyOfTheMailboxOfTheOrganizer()
    {
        var (foreign, _) = await _f.AddForeignOrganizerAsync();
        var foreignEmail = await _f.AddEmailAsync(e => e.TextBody = "cizí text", organizerId: foreign.Id);
        var own = await _f.AddEmailAsync(e => e.TextBody = "vlastní text");

        var (texts, _, _) = await _service.GetOwnTextsAsync(_f.OrganizerId, _f.OwnerUserId, false, [foreignEmail.Id, own.Id, Guid.NewGuid()], 2000);

        Assert.That(texts!.Keys, Is.EqualTo(new[] { own.Id }), "an e-mail of another organizer and an unknown id are simply not there");
    }

    // ---- read, archive, spam ----------------------------------------------------------------------------------------------------------

    [Test]
    public async Task Update_MarksReadAndArchived_AndTakesThemBack()
    {
        var email = await _f.AddEmailAsync();

        var (read, _, _) = await _service.UpdateAsync(_f.OrganizerId, _f.OwnerUserId, false, email.Id, new UpdateInboxMessageRequest { IsRead = true });
        var stored = await _f.Db.ReadAsync(c => c.InboundEmails.SingleAsync());

        Assert.Multiple(() =>
        {
            Assert.That(read!.IsRead, Is.True);
            Assert.That(read.IsArchived, Is.False);
            Assert.That(stored.ReadAt, Is.EqualTo(InboxFixture.Now));
            Assert.That(stored.ArchivedAt, Is.Null);
        });

        var (archived, _, _) = await _service.UpdateAsync(_f.OrganizerId, _f.OwnerUserId, false, email.Id, new UpdateInboxMessageRequest { IsArchived = true });
        Assert.That(archived!.IsRead, Is.True, "a member that is missing stays as it is");
        Assert.That(archived.IsArchived, Is.True);

        var (back, _, _) = await _service.UpdateAsync(
            _f.OrganizerId, _f.OwnerUserId, false, email.Id, new UpdateInboxMessageRequest { IsRead = false, IsArchived = false });
        var restored = await _f.Db.ReadAsync(c => c.InboundEmails.SingleAsync());
        Assert.Multiple(() =>
        {
            Assert.That(back!.IsRead, Is.False);
            Assert.That(back.IsArchived, Is.False);
            Assert.That(restored.ReadAt, Is.Null);
            Assert.That(restored.ArchivedAt, Is.Null);
        });
    }

    [Test]
    public async Task Update_ReadingAnAlreadyReadEmail_KeepsTheFirstTimeOfReading()
    {
        var email = await _f.AddEmailAsync(e => e.ReadAt = InboxFixture.Now.AddDays(-1));
        _f.Time.Advance(TimeSpan.FromHours(5));

        await _service.UpdateAsync(_f.OrganizerId, _f.OwnerUserId, false, email.Id, new UpdateInboxMessageRequest { IsRead = true });

        Assert.That((await _f.Db.ReadAsync(c => c.InboundEmails.SingleAsync())).ReadAt, Is.EqualTo(InboxFixture.Now.AddDays(-1)));
    }

    [Test]
    public async Task Update_Spam_DeletesTheEmailAtOnce_WithItsRawFile()
    {
        var email = await _f.AddEmailAsync(raw: InboundMailTestData.Simple(), attachments: [InboxFixture.Attachment()]);
        var rawPath = email.RawPath;

        var (state, _, status) = await _service.UpdateAsync(_f.OrganizerId, _f.OwnerUserId, false, email.Id, new UpdateInboxMessageRequest { IsSpam = true });

        Assert.That(status, Is.EqualTo(200));
        Assert.That(state!.Deleted, Is.True);
        Assert.That(state.Id, Is.EqualTo(email.Id));
        await Assert.MultipleAsync(async () =>
        {
            Assert.That(await _f.Db.ReadAsync(c => c.InboundEmails.CountAsync()), Is.Zero);
            Assert.That(await _f.Db.ReadAsync(c => c.InboundEmailAttachments.CountAsync()), Is.Zero);
            Assert.That(await _f.Db.ReadAsync(c => c.InboundMessages.CountAsync()), Is.Zero);
            Assert.That(_f.Files.ContainsKey(rawPath), Is.False);
        });
    }

    // Spam, the delete of one message and of many go through one method; what the organizer wrote in the answers leaves the history of the application with the message.
    [TestCase(true)]
    [TestCase(false)]
    public async Task DeletingAMessage_TakesTheTextOfItsAnswersFromTheHistoryOfTheApplication_AndLeavesTheOtherEmails(bool spam)
    {
        var application = await _f.AddApplicationAsync("jana@example.test");
        var email = await _f.AddEmailAsync(e => e.ApplicationId = application.Id);
        var reply = await _f.AddReplyAsync(email);
        var answer = await _f.AddSentEmailAsync(application, l => { l.EmailMessageId = reply.EmailMessageId; l.BodyText = reply.Body; });
        var other = await _f.AddSentEmailAsync(application);

        await _service.UpdateAsync(_f.OrganizerId, _f.OwnerUserId, false, (await _f.AddEmailAsync()).Id, new UpdateInboxMessageRequest { IsSpam = true });
        Assert.That((await _f.Db.ReadAsync(c => c.ApplicationEmailLogs.SingleAsync(l => l.Id == answer.Id))).BodyText, Is.EqualTo(reply.Body), "another message was deleted");

        if (spam)
        {
            await _service.UpdateAsync(_f.OrganizerId, _f.OwnerUserId, false, email.Id, new UpdateInboxMessageRequest { IsSpam = true });
        }
        else
        {
            await Bulk(InboxBulkAction.Delete, email.Id);
        }

        var logs = await _f.Db.ReadAsync(c => c.ApplicationEmailLogs.ToDictionaryAsync(l => l.Id, l => l.BodyText));
        Assert.Multiple(() =>
        {
            Assert.That(logs, Has.Count.EqualTo(2), "the history still says that the answer was sent");
            Assert.That(logs[answer.Id], Is.Null);
            Assert.That(logs[other.Id], Is.EqualTo("Dobrý den, posíláme fakturu."));
        });
    }

    [Test]
    public async Task Update_NotSpam_IsRefused_AndChangesNothing()
    {
        var email = await _f.AddEmailAsync();

        var (_, error, status) = await _service.UpdateAsync(
            _f.OrganizerId, _f.OwnerUserId, false, email.Id, new UpdateInboxMessageRequest { IsSpam = false, IsRead = true });

        Assert.That(status, Is.EqualTo(400));
        Assert.That(error, Is.EqualTo(InboxService.NotSpamError));
        Assert.That((await _f.Db.ReadAsync(c => c.InboundEmails.SingleAsync())).ReadAt, Is.Null);
    }

    // ---- bulk (B-283) -----------------------------------------------------------------------------------------------------------------

    private Task<(InboxBulkResponse? Response, string? Error, int StatusCode)> Bulk(InboxBulkAction? action, params Guid[] ids) =>
        _service.BulkAsync(_f.OrganizerId, _f.OwnerUserId, false, new InboxBulkRequest { Ids = [.. ids], Action = action });

    [Test]
    public async Task Bulk_ReadAndUnread_ChangeOnlyTheNamedEmails_AndKeepTheFirstTimeOfReading()
    {
        var first = await _f.AddEmailAsync();
        var second = await _f.AddEmailAsync();
        var untouched = await _f.AddEmailAsync();
        var alreadyRead = await _f.AddEmailAsync(e => e.ReadAt = InboxFixture.Now.AddDays(-1));

        var (read, _, readStatus) = await Bulk(InboxBulkAction.Read, first.Id, second.Id, alreadyRead.Id);
        var readAt = (await _f.Db.ReadAsync(c => c.InboundEmails.ToListAsync())).ToDictionary(e => e.Id, e => e.ReadAt);

        Assert.Multiple(() =>
        {
            Assert.That(readStatus, Is.EqualTo(200));
            Assert.That(read!.Affected, Is.EqualTo(3));
            Assert.That(readAt[first.Id], Is.EqualTo(InboxFixture.Now));
            Assert.That(readAt[second.Id], Is.EqualTo(InboxFixture.Now));
            Assert.That(readAt[alreadyRead.Id], Is.EqualTo(InboxFixture.Now.AddDays(-1)), "the first time of reading stays");
            Assert.That(readAt[untouched.Id], Is.Null);
        });

        var (unread, _, unreadStatus) = await Bulk(InboxBulkAction.Unread, first.Id, alreadyRead.Id);
        var afterUnread = (await _f.Db.ReadAsync(c => c.InboundEmails.ToListAsync())).ToDictionary(e => e.Id, e => e.ReadAt);

        Assert.Multiple(() =>
        {
            Assert.That(unreadStatus, Is.EqualTo(200));
            Assert.That(unread!.Affected, Is.EqualTo(2));
            Assert.That(afterUnread[first.Id], Is.Null);
            Assert.That(afterUnread[alreadyRead.Id], Is.Null);
            Assert.That(afterUnread[second.Id], Is.EqualTo(InboxFixture.Now));
        });
    }

    [Test]
    public async Task Bulk_ArchiveAndUnarchive_MoveTheNamedEmailsBetweenTheMailboxAndTheArchive()
    {
        var first = await _f.AddEmailAsync(e => e.Subject = "První");
        var second = await _f.AddEmailAsync(e => e.Subject = "Druhá");
        await _f.AddEmailAsync(e => e.Subject = "Zůstane");

        await Bulk(InboxBulkAction.Archive, first.Id, second.Id);
        var archive = (await List(AllOfMailbox with { Archived = true })).Response!;
        var mailbox = (await List()).Response!;

        Assert.Multiple(() =>
        {
            Assert.That(archive.Items.Select(i => i.Subject), Is.EquivalentTo(new[] { "První", "Druhá" }));
            Assert.That(mailbox.Items.Select(i => i.Subject), Is.EqualTo(new[] { "Zůstane" }));
        });

        var (response, _, _) = await Bulk(InboxBulkAction.Unarchive, first.Id);

        Assert.That(response!.Affected, Is.EqualTo(1));
        Assert.That((await List()).Response!.Items.Select(i => i.Subject), Is.EquivalentTo(new[] { "První", "Zůstane" }));
    }

    [TestCase(InboxBulkAction.Delete)]
    [TestCase(InboxBulkAction.Spam)]
    public async Task Bulk_DeleteAndSpam_DeleteAtOnce_WithTheQueueRowsAndTheRawFiles_AndNothingElse(InboxBulkAction action)
    {
        // The attachments and the answers go by the cascade of the database, which this InMemory database does not do for rows nobody loaded:
        // the integration tests on PostgreSQL look at them.
        var kept = await _f.AddEmailAsync(raw: InboundMailTestData.Simple(messageId: "<keep@mail.example.test>"));
        var first = await _f.AddEmailAsync(raw: InboundMailTestData.Simple());
        var second = await _f.AddEmailAsync(raw: InboundMailTestData.Simple(messageId: "<second@mail.example.test>"));
        var firstPath = first.RawPath;
        var secondPath = second.RawPath;

        var (response, _, status) = await Bulk(action, first.Id, second.Id);

        Assert.That(status, Is.EqualTo(200));
        Assert.That(response!.Affected, Is.EqualTo(2));
        await Assert.MultipleAsync(async () =>
        {
            Assert.That(await _f.Db.ReadAsync(c => c.InboundEmails.Select(e => e.Id).ToListAsync()), Is.EqualTo(new[] { kept.Id }));
            Assert.That(await _f.Db.ReadAsync(c => c.InboundMessages.Select(m => m.Id).ToListAsync()), Is.EqualTo(new[] { kept.InboundMessageId }));
            Assert.That(_f.Files.ContainsKey(firstPath), Is.False);
            Assert.That(_f.Files.ContainsKey(secondPath), Is.False);
            Assert.That(_f.Files.Keys, Is.EqualTo(new[] { kept.RawPath }));
        });
    }

    [Test]
    public async Task Bulk_Delete_KeepsARawFileThatAnotherMessageStillPointsTo()
    {
        var email = await _f.AddEmailAsync(raw: InboundMailTestData.Simple());
        await _f.Db.SeedAsync(new InboundMessage
        {
            Id = Guid.NewGuid(), OrganizerId = _f.OrganizerId, Source = InboundMessageSource.Imap, Size = 10, RawPath = email.RawPath,
            ReceivedAt = InboxFixture.Now, Status = InboundMessageStatus.Duplicate
        });

        var (_, _, status) = await Bulk(InboxBulkAction.Delete, email.Id);

        Assert.That(status, Is.EqualTo(200));
        Assert.That(_f.Files.ContainsKey(email.RawPath), Is.True);
        Assert.That(await _f.Db.ReadAsync(c => c.InboundEmails.CountAsync()), Is.Zero);
    }

    [Test]
    public async Task Bulk_Delete_WhenAFileCannotBeDeleted_StillDeletesTheRestAndSucceeds()
    {
        var locked = await _f.AddEmailAsync(raw: InboundMailTestData.Simple(messageId: "<locked@mail.example.test>"));
        var fine = await _f.AddEmailAsync(raw: InboundMailTestData.Simple());
        _f.Storage.Setup(s => s.DeleteFileAsync(locked.RawPath, It.IsAny<CancellationToken>())).ThrowsAsync(new IOException("locked"));

        var (response, _, status) = await Bulk(InboxBulkAction.Delete, locked.Id, fine.Id);

        Assert.That(status, Is.EqualTo(200));
        Assert.That(response!.Affected, Is.EqualTo(2));
        Assert.That(await _f.Db.ReadAsync(c => c.InboundEmails.CountAsync()), Is.Zero);
        Assert.That(_f.Files.ContainsKey(fine.RawPath), Is.False, "the file after the failing one is still deleted");
    }

    [Test]
    public async Task Bulk_SkipsTheEmailsOfAnotherMailbox_TheUnknownOnesAndRepeatedIds_WithoutTouchingThem()
    {
        var (foreign, _) = await _f.AddForeignOrganizerAsync();
        var own = await _f.AddEmailAsync();
        var foreignEmail = await _f.AddEmailAsync(organizerId: foreign.Id);

        var (response, error, status) = await Bulk(InboxBulkAction.Delete, own.Id, own.Id, foreignEmail.Id, Guid.NewGuid());

        Assert.Multiple(() =>
        {
            Assert.That(status, Is.EqualTo(200));
            Assert.That(error, Is.Null);
            Assert.That(response!.Affected, Is.EqualTo(1), "only the own e-mail, once");
        });
        Assert.That(await _f.Db.ReadAsync(c => c.InboundEmails.Select(e => e.Id).ToListAsync()), Is.EqualTo(new[] { foreignEmail.Id }));
    }

    [Test]
    public async Task Bulk_OfOnlyForeignIds_TouchesNothing_AndCountsZero()
    {
        var (foreign, _) = await _f.AddForeignOrganizerAsync();
        var foreignEmail = await _f.AddEmailAsync(organizerId: foreign.Id);

        var (response, _, status) = await Bulk(InboxBulkAction.Read, foreignEmail.Id);

        Assert.That(status, Is.EqualTo(200));
        Assert.That(response!.Affected, Is.Zero);
        Assert.That((await _f.Db.ReadAsync(c => c.InboundEmails.SingleAsync())).ReadAt, Is.Null);
    }

    [Test]
    public async Task Bulk_WithoutIds_WithoutAnAction_OrWithTooManyIds_IsRefused_AndChangesNothing()
    {
        var email = await _f.AddEmailAsync();
        var tooMany = Enumerable.Range(0, InboxBulkRequest.MaxIds + 1).Select(_ => Guid.NewGuid()).Append(email.Id).ToArray();

        var none = await Bulk(InboxBulkAction.Delete);
        var noAction = await Bulk(null, email.Id);
        var many = await Bulk(InboxBulkAction.Delete, tooMany);
        var atTheLimit = await Bulk(InboxBulkAction.Read, Enumerable.Range(0, InboxBulkRequest.MaxIds - 1).Select(_ => Guid.NewGuid()).Append(email.Id).ToArray());

        Assert.Multiple(() =>
        {
            Assert.That((none.StatusCode, none.Error), Is.EqualTo((400, InboxService.BulkNoMessagesError)));
            Assert.That((noAction.StatusCode, noAction.Error), Is.EqualTo((400, InboxService.BulkActionMissingError)));
            Assert.That((many.StatusCode, many.Error), Is.EqualTo((400, InboxService.BulkTooManyError)));
            Assert.That(atTheLimit.StatusCode, Is.EqualTo(200), "exactly the limit is allowed");
            Assert.That(atTheLimit.Response!.Affected, Is.EqualTo(1));
        });
        Assert.That(await _f.Db.ReadAsync(c => c.InboundEmails.CountAsync()), Is.EqualTo(1), "nothing was deleted");
    }

    // ---- assignment -------------------------------------------------------------------------------------------------------------------

    [Test]
    public async Task Assign_ToAnApplication_TakesItsCamp_AndIsManual()
    {
        var application = await _f.AddApplicationAsync("a@example.test", "Eva", "Nová");
        var email = await _f.AddEmailAsync(e => { e.AssignmentSource = InboundAssignmentSource.None; });

        var (detail, _, status) = await _service.AssignAsync(
            _f.OrganizerId, _f.OwnerUserId, false, email.Id, new AssignInboxMessageRequest { ApplicationId = application.Id });

        Assert.That(status, Is.EqualTo(200));
        var stored = await _f.Db.ReadAsync(c => c.InboundEmails.SingleAsync());
        Assert.Multiple(() =>
        {
            Assert.That(stored.ApplicationId, Is.EqualTo(application.Id));
            Assert.That(stored.CampId, Is.EqualTo(_f.CampId));
            Assert.That(stored.AssignmentSource, Is.EqualTo(InboundAssignmentSource.Manual));
            Assert.That(detail!.ApplicationId, Is.EqualTo(application.Id));
            Assert.That(detail.CampName, Is.EqualTo("Letní tábor"));
            Assert.That(detail.ApplicationChildName, Is.EqualTo("Eva Nová"));
            Assert.That(detail.AssignmentSource, Is.EqualTo(InboundAssignmentSource.Manual));
        });
    }

    [Test]
    public async Task Assign_ToAnApplicationAndItsCamp_IsAccepted_ButNotToAnotherCamp()
    {
        var application = await _f.AddApplicationAsync("a@example.test");
        var otherCamp = await _f.AddCampAsync(name: "Jiný tábor");
        var email = await _f.AddEmailAsync();

        var (_, _, okStatus) = await _service.AssignAsync(
            _f.OrganizerId, _f.OwnerUserId, false, email.Id, new AssignInboxMessageRequest { ApplicationId = application.Id, CampId = _f.CampId });
        var (_, error, badStatus) = await _service.AssignAsync(
            _f.OrganizerId, _f.OwnerUserId, false, email.Id, new AssignInboxMessageRequest { ApplicationId = application.Id, CampId = otherCamp.Id });

        Assert.That(okStatus, Is.EqualTo(200));
        Assert.That(badStatus, Is.EqualTo(400));
        Assert.That(error, Is.EqualTo(InboxService.ApplicationOfOtherCampError));
        Assert.That((await _f.Db.ReadAsync(c => c.InboundEmails.SingleAsync())).CampId, Is.EqualTo(_f.CampId));
    }

    [Test]
    public async Task Assign_ToAnApplicationOfAnotherOrganizer_ADraft_OrAnUnknownOne_IsNotFound()
    {
        var (_, foreignCamp) = await _f.AddForeignOrganizerAsync();
        var foreignApplication = await _f.AddApplicationAsync("a@example.test", campId: foreignCamp.Id);
        var draft = await _f.AddApplicationAsync("b@example.test", submitted: false);
        var email = await _f.AddEmailAsync();

        foreach (var applicationId in new[] { foreignApplication.Id, draft.Id, Guid.NewGuid() })
        {
            var (_, error, status) = await _service.AssignAsync(
                _f.OrganizerId, _f.OwnerUserId, false, email.Id, new AssignInboxMessageRequest { ApplicationId = applicationId });

            Assert.That(status, Is.EqualTo(404), applicationId.ToString());
            Assert.That(error, Is.EqualTo(ResourceAccess.ApplicationNotFound));
        }

        var stored = await _f.Db.ReadAsync(c => c.InboundEmails.SingleAsync());
        Assert.That(stored.ApplicationId, Is.Null);
        Assert.That(stored.AssignmentSource, Is.EqualTo(InboundAssignmentSource.None));
    }

    [Test]
    public async Task Assign_ToACampOnly_DropsTheApplication()
    {
        var application = await _f.AddApplicationAsync("a@example.test");
        var otherCamp = await _f.AddCampAsync(name: "Jiný tábor");
        var email = await _f.AddEmailAsync(e => { e.ApplicationId = application.Id; e.CampId = _f.CampId; e.AssignmentSource = InboundAssignmentSource.Thread; });

        var (detail, _, status) = await _service.AssignAsync(
            _f.OrganizerId, _f.OwnerUserId, false, email.Id, new AssignInboxMessageRequest { CampId = otherCamp.Id });

        Assert.That(status, Is.EqualTo(200));
        var stored = await _f.Db.ReadAsync(c => c.InboundEmails.SingleAsync());
        Assert.Multiple(() =>
        {
            Assert.That(stored.ApplicationId, Is.Null);
            Assert.That(stored.CampId, Is.EqualTo(otherCamp.Id));
            Assert.That(stored.AssignmentSource, Is.EqualTo(InboundAssignmentSource.Manual));
            Assert.That(detail!.CampName, Is.EqualTo("Jiný tábor"));
            Assert.That(detail.ApplicationId, Is.Null);
        });
    }

    [Test]
    public async Task Assign_ToACampOfAnotherOrganizerOrADeletedOne_IsNotFound()
    {
        var (_, foreignCamp) = await _f.AddForeignOrganizerAsync();
        var deleted = await _f.AddCampAsync(deletedAt: InboxFixture.Now.AddDays(-1));
        var email = await _f.AddEmailAsync();

        foreach (var campId in new[] { foreignCamp.Id, deleted.Id, Guid.NewGuid() })
        {
            var (_, error, status) = await _service.AssignAsync(
                _f.OrganizerId, _f.OwnerUserId, false, email.Id, new AssignInboxMessageRequest { CampId = campId });

            Assert.That(status, Is.EqualTo(404), campId.ToString());
            Assert.That(error, Is.EqualTo(InboxService.CampNotFound));
        }

        Assert.That((await _f.Db.ReadAsync(c => c.InboundEmails.SingleAsync())).CampId, Is.Null);
    }

    [Test]
    public async Task Assign_ToNothing_UnassignsTheEmail()
    {
        var application = await _f.AddApplicationAsync("a@example.test");
        var email = await _f.AddEmailAsync(e => { e.ApplicationId = application.Id; e.CampId = _f.CampId; e.AssignmentSource = InboundAssignmentSource.Thread; });

        var (detail, _, status) = await _service.AssignAsync(_f.OrganizerId, _f.OwnerUserId, false, email.Id, new AssignInboxMessageRequest());

        Assert.That(status, Is.EqualTo(200));
        var stored = await _f.Db.ReadAsync(c => c.InboundEmails.SingleAsync());
        Assert.Multiple(() =>
        {
            Assert.That(stored.ApplicationId, Is.Null);
            Assert.That(stored.CampId, Is.Null);
            Assert.That(stored.AssignmentSource, Is.EqualTo(InboundAssignmentSource.None));
            Assert.That(detail!.CampName, Is.Null);
        });
        Assert.That((await List(AllOfMailbox with { Unassigned = true })).Response!.Items, Has.Count.EqualTo(1));
    }

    // ---- download ---------------------------------------------------------------------------------------------------------------------

    private static readonly byte[] PdfBytes = [.. "%PDF-1.4\n"u8.ToArray(), .. Enumerable.Range(0, 250).Select(i => (byte)i)];

    private async Task<(InboundEmail Email, Guid AttachmentId)> EmailWithAttachment(string contentType = "application/pdf", string fileName = "faktura.pdf")
    {
        var raw = InboundMailTestData.Multipart(
            "mixed",
            [InboundMailTestData.TextPart("plain", "Posílám fakturu."), InboundMailTestData.FilePart(contentType, fileName, PdfBytes)]);
        var email = await _f.AddEmailAsync(raw: raw, attachments: [InboxFixture.Attachment(fileName, contentType, PdfBytes.Length, partIndex: 1)]);
        return (email, await _f.Db.ReadAsync(c => c.InboundEmailAttachments.Select(a => a.Id).SingleAsync()));
    }

    [Test]
    public async Task Attachment_IsDecodedFromTheRawMessage_ByteForByte()
    {
        var (email, attachmentId) = await EmailWithAttachment();

        var (download, _, status) = await _service.GetAttachmentAsync(_f.OrganizerId, _f.OwnerUserId, false, email.Id, attachmentId);

        Assert.That(status, Is.EqualTo(200));
        Assert.That(download!.Content, Is.EqualTo(PdfBytes));
        Assert.That(download.FileName, Is.EqualTo("faktura.pdf"));
        Assert.That(download.ContentType, Is.EqualTo("application/pdf"));
    }

    [TestCase("text/html", "stranka.html")]
    [TestCase("image/svg+xml", "obrazek.svg")]
    [TestCase("application/xhtml+xml", "x.xhtml")]
    [TestCase("application/xml", "x.xml")]
    [TestCase("application/atom+xml", "x.atom")]
    [TestCase("text/javascript", "x.js")]
    public async Task Attachment_OfATypeABrowserWouldRun_IsSentAsPlainBytes(string declaredType, string fileName)
    {
        var (email, attachmentId) = await EmailWithAttachment(declaredType, fileName);

        var (download, _, _) = await _service.GetAttachmentAsync(_f.OrganizerId, _f.OwnerUserId, false, email.Id, attachmentId);

        Assert.That(download!.ContentType, Is.EqualTo("application/octet-stream"));
    }

    [Test]
    public async Task Attachment_ThatIsNotOfThisEmail_IsNotFound()
    {
        var (email, _) = await EmailWithAttachment();
        var other = await _f.AddEmailAsync(attachments: [InboxFixture.Attachment("jina.pdf")]);
        var otherAttachmentId = await _f.Db.ReadAsync(c => c.InboundEmailAttachments.Where(a => a.InboundEmailId == other.Id).Select(a => a.Id).SingleAsync());

        var (_, error, status) = await _service.GetAttachmentAsync(_f.OrganizerId, _f.OwnerUserId, false, email.Id, otherAttachmentId);

        Assert.That(status, Is.EqualTo(404));
        Assert.That(error, Is.EqualTo(InboxService.AttachmentNotFound));
    }

    [Test]
    public async Task Attachment_WhoseRawFileIsGone_IsNotFound_WithAMessage()
    {
        var (email, attachmentId) = await EmailWithAttachment();
        _f.Files.Remove(email.RawPath);

        var (download, error, status) = await _service.GetAttachmentAsync(_f.OrganizerId, _f.OwnerUserId, false, email.Id, attachmentId);

        Assert.That(download, Is.Null);
        Assert.That(status, Is.EqualTo(404));
        Assert.That(error, Is.EqualTo(InboxAttachmentReader.RawMissingError));
    }

    [Test]
    public async Task Attachment_WhosePartIsNotInTheRawMessage_IsNotFound()
    {
        var email = await _f.AddEmailAsync(raw: InboundMailTestData.Simple(), attachments: [InboxFixture.Attachment(partIndex: 5)]);
        var attachmentId = await _f.Db.ReadAsync(c => c.InboundEmailAttachments.Select(a => a.Id).SingleAsync());

        var (_, error, status) = await _service.GetAttachmentAsync(_f.OrganizerId, _f.OwnerUserId, false, email.Id, attachmentId);

        Assert.That(status, Is.EqualTo(404));
        Assert.That(error, Is.EqualTo(InboxAttachmentReader.AttachmentMissingError));
    }

    [Test]
    public async Task Source_IsTheRawMessage_NamedByTheDayAndNotBySubject()
    {
        var raw = InboundMailTestData.Simple(subject: "../../etc/passwd");
        var email = await _f.AddEmailAsync(e => e.Subject = "../../etc/passwd", raw: raw);

        var (download, _, status) = await _service.GetSourceAsync(_f.OrganizerId, _f.OwnerUserId, false, email.Id);

        Assert.That(status, Is.EqualTo(200));
        Assert.That(download!.Content, Is.EqualTo(raw));
        Assert.That(download.ContentType, Is.EqualTo("message/rfc822"));
        Assert.That(download.FileName, Is.EqualTo("zprava-20261202-0800.eml"));
    }

    [Test]
    public async Task Source_WhoseRawFileIsGone_IsNotFound()
    {
        var email = await _f.AddEmailAsync();

        var (_, error, status) = await _service.GetSourceAsync(_f.OrganizerId, _f.OwnerUserId, false, email.Id);

        Assert.That(status, Is.EqualTo(404));
        Assert.That(error, Is.EqualTo(InboxAttachmentReader.RawMissingError));
    }

    // ---- delete -----------------------------------------------------------------------------------------------------------------------

    [Test]
    public async Task Delete_RemovesTheEmailItsAttachmentsItsQueueRowAndItsRawFile_AndNothingElse()
    {
        var kept = await _f.AddEmailAsync(raw: InboundMailTestData.Simple(messageId: "<keep@mail.example.test>"));
        var deleted = await _f.AddEmailAsync(raw: InboundMailTestData.Simple(), attachments: [InboxFixture.Attachment(), InboxFixture.Attachment("b.pdf", partIndex: 2)]);

        var (error, status) = await _service.DeleteAsync(_f.OrganizerId, _f.OwnerUserId, false, deleted.Id);

        Assert.That(status, Is.EqualTo(204));
        Assert.That(error, Is.Null);
        await Assert.MultipleAsync(async () =>
        {
            Assert.That(await _f.Db.ReadAsync(c => c.InboundEmails.Select(e => e.Id).ToListAsync()), Is.EqualTo(new[] { kept.Id }));
            Assert.That(await _f.Db.ReadAsync(c => c.InboundMessages.Select(m => m.Id).ToListAsync()), Is.EqualTo(new[] { kept.InboundMessageId }));
            Assert.That(await _f.Db.ReadAsync(c => c.InboundEmailAttachments.CountAsync()), Is.Zero);
            Assert.That(_f.Files.Keys, Is.EqualTo(new[] { kept.RawPath }));
        });
    }

    [Test]
    public async Task Delete_KeepsTheRawFile_WhenAnotherMessageStillPointsToIt()
    {
        var email = await _f.AddEmailAsync(raw: InboundMailTestData.Simple());
        await _f.Db.SeedAsync(new InboundMessage
        {
            Id = Guid.NewGuid(), OrganizerId = _f.OrganizerId, Source = InboundMessageSource.Imap, Size = 10, RawPath = email.RawPath,
            ReceivedAt = InboxFixture.Now, Status = InboundMessageStatus.Duplicate
        });

        var (_, status) = await _service.DeleteAsync(_f.OrganizerId, _f.OwnerUserId, false, email.Id);

        Assert.That(status, Is.EqualTo(204));
        Assert.That(_f.Files.ContainsKey(email.RawPath), Is.True);
        Assert.That(await _f.Db.ReadAsync(c => c.InboundEmails.CountAsync()), Is.Zero);
    }

    [Test]
    public async Task Delete_OfAnEmailWhoseRawFileIsAlreadyGone_Succeeds()
    {
        var email = await _f.AddEmailAsync();

        var (_, status) = await _service.DeleteAsync(_f.OrganizerId, _f.OwnerUserId, false, email.Id);

        Assert.That(status, Is.EqualTo(204));
        Assert.That(await _f.Db.ReadAsync(c => c.InboundEmails.CountAsync()), Is.Zero);
    }

    [Test]
    public async Task Delete_WhenTheFileCannotBeDeleted_StillSucceeds_TheRetentionCleansItLater()
    {
        var email = await _f.AddEmailAsync(raw: InboundMailTestData.Simple());
        _f.Storage.Setup(s => s.DeleteFileAsync(email.RawPath, It.IsAny<CancellationToken>())).ThrowsAsync(new IOException("locked"));

        var (_, status) = await _service.DeleteAsync(_f.OrganizerId, _f.OwnerUserId, false, email.Id);

        Assert.That(status, Is.EqualTo(204));
        Assert.That(await _f.Db.ReadAsync(c => c.InboundEmails.CountAsync()), Is.Zero);
    }

    // ---- sender match ----------------------------------------------------------------------------------------------------------------

    [TestCase("jana@example.test", InboxSenderMatch.Parent)]
    [TestCase(" JANA@EXAMPLE.TEST ", InboxSenderMatch.Parent)]
    [TestCase("otec@example.test", InboxSenderMatch.PrimaryGuardian)]
    [TestCase("matka@example.test", InboxSenderMatch.SecondaryGuardian)]
    [TestCase("cizi@example.test", InboxSenderMatch.None)]
    [TestCase("", InboxSenderMatch.None)]
    [TestCase(null, InboxSenderMatch.None)]
    public void MatchSender_ComparesTheAddressWithoutCase(string? sender, InboxSenderMatch expected)
    {
        var row = new InboxApplicationRow(
            Guid.NewGuid(), Guid.NewGuid(), "Tábor", "Jan Novák", ApplicationStatus.New, Guid.NewGuid(),
            "jana@example.test", "otec@example.test", "matka@example.test");

        Assert.That(InboxService.MatchSender(row, sender), Is.EqualTo(expected));
    }

    // D-121: the one address of a family that nobody writes freely is the e-mail of the parent's account.
    [TestCase("jana@example.test", true)]
    [TestCase("  JANA@Example.TEST ", true)]
    [TestCase("otec@example.test", false)]
    [TestCase("matka@example.test", false)]
    [TestCase("cizi@example.test", false)]
    [TestCase("", false)]
    [TestCase("   ", false)]
    [TestCase(null, false)]
    public void IsAccountAddress_IsTheAddressOfTheAccountOnly_NotOfAGuardian(string? sender, bool expected)
    {
        var row = new InboxApplicationRow(
            Guid.NewGuid(), Guid.NewGuid(), "Tábor", "Jan Novák", ApplicationStatus.New, Guid.NewGuid(),
            "jana@example.test", "otec@example.test", "matka@example.test");

        Assert.That(InboxService.IsAccountAddress(row, sender), Is.EqualTo(expected));
    }

    [Test]
    public void IsAccountAddress_NeverMatchesAnEmptyAddressOfTheAccount()
    {
        var row = new InboxApplicationRow(Guid.NewGuid(), Guid.NewGuid(), "Tábor", "Jan Novák", ApplicationStatus.New, Guid.NewGuid(), " ", null, null);

        Assert.That(InboxService.IsAccountAddress(row, "   "), Is.False);
        Assert.That(InboxService.IsAccountAddress(row, null), Is.False);
    }

    [TestCase("jana@example.test", SenderVerificationStatus.Verified, true)]
    [TestCase(" JANA@example.test ", SenderVerificationStatus.Verified, true)]
    [TestCase("jana@example.test", SenderVerificationStatus.Unverified, false)]
    [TestCase("jana@example.test", SenderVerificationStatus.Unknown, false)]
    [TestCase("jana@example.test", SenderVerificationStatus.Failed, false)]
    [TestCase("otec@example.test", SenderVerificationStatus.Verified, false)]
    [TestCase("matka@example.test", SenderVerificationStatus.Verified, false)]
    [TestCase("cizi@example.test", SenderVerificationStatus.Verified, false)]
    public void IsVerifiedFamilySender_NeedsTheCheckOfTheSenderAndTheAddressOfTheAccount(string sender, SenderVerificationStatus verification, bool expected)
    {
        var row = new InboxApplicationRow(
            Guid.NewGuid(), Guid.NewGuid(), "Tábor", "Jan Novák", ApplicationStatus.New, Guid.NewGuid(),
            "jana@example.test", "otec@example.test", "matka@example.test");

        Assert.That(InboxService.IsVerifiedFamilySender(row, sender, verification), Is.EqualTo(expected));
    }

    [Test]
    public void MatchSender_NeverMatchesAnEmptyAddressOfTheApplication()
    {
        var row = new InboxApplicationRow(Guid.NewGuid(), Guid.NewGuid(), "Tábor", "Jan Novák", ApplicationStatus.New, Guid.NewGuid(), "", null, " ");

        Assert.That(InboxService.MatchSender(row, "   "), Is.EqualTo(InboxSenderMatch.None));
        Assert.That(InboxService.MatchSender(row, "x@example.test"), Is.EqualTo(InboxSenderMatch.None));
    }

    // ---- reply address ---------------------------------------------------------------------------------------------------------------

    [TestCase("Kancelář <kancelar@example.test>", "jana@example.test", "kancelar@example.test")]
    [TestCase("neplatne, druha@example.test", "jana@example.test", "druha@example.test")]
    [TestCase("not an address", "jana@example.test", "jana@example.test")]
    [TestCase(null, "jana@example.test", "jana@example.test")]
    [TestCase("", "jana@example.test", "jana@example.test")]
    [TestCase("\"Čech, Jan\" <jan@example.test>", "jana@example.test", "jan@example.test")]
    [TestCase(null, "", null)]
    [TestCase(null, "not-an-address", null)]
    public void ReplyAddress_IsTheFirstUsableReplyToOtherwiseTheSender(string? replyTo, string from, string? expected)
    {
        Assert.That(InboxReplyAddress.Resolve(replyTo, from), Is.EqualTo(expected));
    }
}
