using System.Net;
using System.Net.Http.Json;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using MimeKit;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Application.Authorization;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Application.Services;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.MailProcessing;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests;

/// <summary>
/// The mailbox of an organizer end to end (E3a, D-098): a message downloaded from the organizer's own mailbox is processed into an e-mail, and the inbox API shows it,
/// hands out its attachment byte for byte, marks it read, assigns it to the application of its sender and deletes it with its raw file. The
/// admin is refused the content and sees only the summary. The authorization of every endpoint is in the matrix (<c>AuthzMatrix</c>).
/// </summary>
public class InboxApiTests
{
    private readonly ScriptedSenderVerifier _verifier = new();

    private string _root = null!;
    private TabormatApiFactory _factory = null!;
    private ApiSession _organizer = null!;
    private ApiSession _other = null!;
    private ApiSession _admin = null!;
    private ApiSession _parent = null!;
    // The address of the organizer's own mailbox the messages were sent to (the download keeps no envelope, only the headers).
    private const string OwnMailbox = "tabor@poradatel.example.test";

    private Guid _campId;
    private Guid _applicationId;

    private string Uploads => Path.Combine(_root, "uploads");

    private string InboxUrl => $"/api/organizers/{_organizer.OrganizerId}/inbox";

    [OneTimeSetUp]
    public async Task SetUp()
    {
        _root = InboundMailTestDelivery.NewRoot();
        _factory = new TabormatApiFactory(
            InboundMailTestDelivery.Config(_root),
            configureServices: services =>
            {
                services.Replace(ServiceDescriptor.Singleton<ISenderVerifier>(_verifier));
                // The real notifier, except while a test makes it fail.
                services.RemoveAll<IInboxNotificationService>();
                services.AddScoped<InboxNotificationService>();
                services.AddScoped<IInboxNotificationService>(
                    provider => new FlakyNotifier(provider.GetRequiredService<InboxNotificationService>(), () => _notifierFails));
            });

        // The queue of the shared database may hold what other fixtures left; their raw files are gone with their folders.
        await _factory.WithDbAsync(db => db.InboundMessages
            .Where(m => m.Status == InboundMessageStatus.Received || m.Status == InboundMessageStatus.Processing)
            .ExecuteUpdateAsync(set => set.SetProperty(m => m.Status, InboundMessageStatus.Failed).SetProperty(m => m.LastError, "TestLeftover")));

        _organizer = await _factory.RegisterReadyOrganizerAsync();
        _other = await _factory.RegisterReadyOrganizerAsync();
        _admin = await _factory.LoginAdminAsync();
        _campId = await _organizer.CreateOpenCampAsync();
        _parent = await _factory.RegisterParentAsync();
        _applicationId = await _parent.SubmitNewApplicationAsync(_campId, "Matyáš");
    }

    [OneTimeTearDown]
    public void TearDown()
    {
        _factory.Dispose();
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [SetUp]
    public async Task EmptyQueue() => await DrainAsync();

    // ---------- helpers ----------

    private Task DrainAsync() => _factory.DrainInboundAsync();

    private static string RawMessage(
        string from, string to, string subject, string html, byte[]? attachment = null, string fileName = "doklad.pdf", Action<MimeMessage>? configure = null)
    {
        var message = new MimeMessage();
        message.From.Add(MailboxAddress.Parse($"Jana Nováková <{from}>"));
        message.To.Add(MailboxAddress.Parse(to));
        message.Subject = subject;
        message.Date = new DateTimeOffset(2026, 12, 2, 10, 0, 0, TimeSpan.FromHours(1));
        message.MessageId = $"{Guid.NewGuid():N}@mail.example.test";
        configure?.Invoke(message);
        var builder = new BodyBuilder { TextBody = "Dobrý den, posílám doklad.", HtmlBody = html };
        if (attachment is not null)
        {
            builder.Attachments.Add(fileName, attachment, ContentType.Parse("application/pdf"));
        }

        message.Body = builder.ToMessageBody();
        message.Prepare(EncodingConstraint.SevenBit);
        var options = FormatOptions.Default.Clone();
        options.NewLineFormat = NewLineFormat.Dos;
        using var stream = new MemoryStream();
        message.WriteTo(options, stream);
        return Encoding.UTF8.GetString(stream.ToArray());
    }

    /// <summary>Stores a message as the download of the mailbox does, processes it and returns the e-mail of the mailbox as the database has it.</summary>
    private async Task<InboundEmail> DeliverAsync(
        string html = "<p>Dobrý den</p>", byte[]? attachment = null, string? from = null, Action<MimeMessage>? configure = null)
    {
        var subject = $"Doklad {Guid.NewGuid():N}";
        var sender = from ?? _parent.Email;
        await _factory.StoreInboundAsync(_organizer.OrganizerId!.Value, RawMessage(sender, OwnMailbox, subject, html, attachment, configure: configure));

        await DrainAsync();
        return await _factory.WithDbAsync(db => db.InboundEmails.AsNoTracking().Include(e => e.Attachments).SingleAsync(e => e.Subject == subject));
    }

    private static readonly byte[] Pdf = [.. "%PDF-1.4\n"u8.ToArray(), .. Enumerable.Range(0, 200).Select(i => (byte)(i * 7))];

    private Task<T?> GetAsync<T>(string url) => _organizer.Client.GetFromJsonAsync<T>(url);

    private bool RawExists(InboundEmail email) => File.Exists(Path.Combine(Uploads, email.RawPath));

    // ---------- reading the mailbox ----------

    [Test]
    public async Task DeliveredMessage_IsInTheList_NewestFirst_AndInTheBadge()
    {
        var first = await DeliverAsync();
        var second = await DeliverAsync();

        var list = await GetAsync<PaginatedResponse<InboxListItemResponse>>($"{InboxUrl}?pageSize=100");
        var unread = await GetAsync<InboxUnreadCountResponse>($"{InboxUrl}/unread-count");

        var ids = list!.Items.Select(i => i.Id).ToList();
        Assert.That(ids.IndexOf(second.Id), Is.LessThan(ids.IndexOf(first.Id)), "newest first");
        Assert.That(ids, Does.Contain(first.Id));
        Assert.That(unread!.UnreadCount, Is.GreaterThanOrEqualTo(2));
        var item = list.Items.Single(i => i.Id == first.Id);
        Assert.Multiple(() =>
        {
            Assert.That(item.Subject, Is.EqualTo(first.Subject));
            Assert.That(item.FromAddress, Is.EqualTo(_parent.Email));
            Assert.That(item.IsRead, Is.False);
            Assert.That(item.SenderVerification, Is.EqualTo(SenderVerificationStatus.Verified));
        });
    }

    [Test]
    public async Task Detail_ShowsSanitizedHtml_TheAttachment_AndTheApplicationOfTheSender()
    {
        var email = await DeliverAsync(
            "<p>Dobrý <b>den</b></p><script>alert(document.cookie)</script><img src=\"https://tracker.example/p.gif\"><a href=\"javascript:alert(1)\">klik</a>",
            Pdf);

        var detail = await GetAsync<InboxMessageDetailResponse>($"{InboxUrl}/{email.Id}");

        Assert.Multiple(() =>
        {
            Assert.That(detail!.SafeHtml, Does.Contain("<b>den</b>"));
            Assert.That(detail.SafeHtml, Does.Not.Contain("script").And.Not.Contain("tracker.example").And.Not.Contain("javascript"));
            Assert.That(detail.TextBody, Does.Contain("posílám doklad"));
            Assert.That(detail.Attachments.Select(a => a.FileName), Is.EqualTo(new[] { "doklad.pdf" }));
            Assert.That(detail.Attachments[0].Size, Is.EqualTo(Pdf.Length));
            Assert.That(detail.SenderVerification, Is.EqualTo(SenderVerificationStatus.Verified));
            Assert.That(detail.SenderVerificationReason, Does.StartWith("Odesílatel ověřen"));
            Assert.That(detail.HasMessageIdConflict, Is.False);
            Assert.That(detail.CanReply, Is.True);
            Assert.That(detail.ReplyAddress, Is.EqualTo(_parent.Email));
            Assert.That(detail.IsRead, Is.False, "GET does not read the e-mail");
            var suggestion = detail.Suggestions.Single(s => s.ApplicationId == _applicationId);
            Assert.That(suggestion.SenderMatch, Is.EqualTo(InboxSenderMatch.Parent));
            Assert.That(suggestion.ChildName, Does.StartWith("Matyáš"));
        });
    }

    [Test]
    public async Task Attachment_IsDownloadedByteForByte_AsAnAttachment_WithNosniff()
    {
        var email = await DeliverAsync(attachment: Pdf);
        var attachmentId = email.Attachments.Single().Id;

        using var response = await _organizer.Client.GetAsync($"{InboxUrl}/{email.Id}/attachments/{attachmentId}");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(await response.Content.ReadAsByteArrayAsync(), Is.EqualTo(Pdf));
        Assert.Multiple(() =>
        {
            Assert.That(response.Content.Headers.ContentDisposition!.DispositionType, Is.EqualTo("attachment"));
            Assert.That(response.Content.Headers.ContentDisposition.FileNameStar ?? response.Content.Headers.ContentDisposition.FileName, Is.EqualTo("doklad.pdf"));
            Assert.That(response.Content.Headers.ContentType!.MediaType, Is.EqualTo("application/pdf"));
            Assert.That(response.Headers.GetValues("X-Content-Type-Options"), Is.EqualTo(new[] { "nosniff" }));
        });
    }

    [Test]
    public async Task Source_IsTheRawMessageFromTheStorage()
    {
        var email = await DeliverAsync(attachment: Pdf);

        using var response = await _organizer.Client.GetAsync($"{InboxUrl}/{email.Id}/source");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(await response.Content.ReadAsByteArrayAsync(), Is.EqualTo(await File.ReadAllBytesAsync(Path.Combine(Uploads, email.RawPath))));
        Assert.That(response.Content.Headers.ContentType!.MediaType, Is.EqualTo("message/rfc822"));
        Assert.That(response.Content.Headers.ContentDisposition!.DispositionType, Is.EqualTo("attachment"));
        Assert.That(response.Headers.GetValues("X-Content-Type-Options"), Is.EqualTo(new[] { "nosniff" }));
    }

    [Test]
    public async Task UnknownAttachment_IsNotFound()
    {
        var email = await DeliverAsync(attachment: Pdf);

        using var response = await _organizer.Client.GetAsync($"{InboxUrl}/{email.Id}/attachments/{Guid.NewGuid()}");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
    }

    // ---------- read, archive, assign ----------

    [Test]
    public async Task Patch_ReadAndArchive_MoveTheEmailBetweenTheListsAndOutOfTheBadge()
    {
        var email = await DeliverAsync();
        var before = (await GetAsync<InboxUnreadCountResponse>($"{InboxUrl}/unread-count"))!.UnreadCount;

        using var read = await _organizer.Client.PatchAsJsonAsync($"{InboxUrl}/{email.Id}", new UpdateInboxMessageRequest { IsRead = true });
        var afterRead = (await GetAsync<InboxUnreadCountResponse>($"{InboxUrl}/unread-count"))!.UnreadCount;
        var unreadList = await GetAsync<PaginatedResponse<InboxListItemResponse>>($"{InboxUrl}?unread=true&pageSize=100");

        Assert.That(read.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That((await read.Content.ReadFromJsonAsync<InboxMessageStateResponse>())!.IsRead, Is.True);
        Assert.That(afterRead, Is.EqualTo(before - 1));
        Assert.That(unreadList!.Items.Select(i => i.Id), Does.Not.Contain(email.Id));

        using var archive = await _organizer.Client.PatchAsJsonAsync($"{InboxUrl}/{email.Id}", new UpdateInboxMessageRequest { IsArchived = true });
        var mailbox = await GetAsync<PaginatedResponse<InboxListItemResponse>>($"{InboxUrl}?pageSize=100");
        var archiveList = await GetAsync<PaginatedResponse<InboxListItemResponse>>($"{InboxUrl}?archived=true&pageSize=100");

        Assert.That(archive.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(mailbox!.Items.Select(i => i.Id), Does.Not.Contain(email.Id));
        Assert.That(archiveList!.Items.Select(i => i.Id), Does.Contain(email.Id));
    }

    [Test]
    public async Task Assignment_ToTheApplicationOfTheSender_ThenToACampThenToNothing()
    {
        var email = await DeliverAsync();

        using var toApplication = await _organizer.Client.PutAsJsonAsync(
            $"{InboxUrl}/{email.Id}/assignment", new AssignInboxMessageRequest { ApplicationId = _applicationId });
        var assigned = await toApplication.Content.ReadFromJsonAsync<InboxMessageDetailResponse>();
        var ofApplication = await GetAsync<PaginatedResponse<InboxListItemResponse>>($"{InboxUrl}?applicationId={_applicationId}&pageSize=100");

        Assert.That(toApplication.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(assigned!.ApplicationId, Is.EqualTo(_applicationId));
        Assert.That(assigned.CampId, Is.EqualTo(_campId));
        Assert.That(assigned.AssignmentSource, Is.EqualTo(InboundAssignmentSource.Manual));
        Assert.That(ofApplication!.Items.Select(i => i.Id), Does.Contain(email.Id));

        using var toCamp = await _organizer.Client.PutAsJsonAsync(
            $"{InboxUrl}/{email.Id}/assignment", new AssignInboxMessageRequest { CampId = _campId });
        var ofCamp = await GetAsync<PaginatedResponse<InboxListItemResponse>>($"{InboxUrl}?campId={_campId}&pageSize=100");
        Assert.That(toCamp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That((await toCamp.Content.ReadFromJsonAsync<InboxMessageDetailResponse>())!.ApplicationId, Is.Null);
        Assert.That(ofCamp!.Items.Select(i => i.Id), Does.Contain(email.Id));

        using var toNothing = await _organizer.Client.PutAsJsonAsync($"{InboxUrl}/{email.Id}/assignment", new AssignInboxMessageRequest());
        var unassigned = await GetAsync<PaginatedResponse<InboxListItemResponse>>($"{InboxUrl}?unassigned=true&pageSize=100");
        Assert.That(toNothing.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(unassigned!.Items.Select(i => i.Id), Does.Contain(email.Id));
    }

    [Test]
    public async Task Assignment_ToAnApplicationOfAnotherOrganizer_IsNotFound()
    {
        var email = await DeliverAsync();
        var foreignCamp = await _other.CreateOpenCampAsync();
        var foreignParent = await _factory.RegisterParentAsync();
        var foreignApplication = await foreignParent.SubmitNewApplicationAsync(foreignCamp);

        using var response = await _organizer.Client.PutAsJsonAsync(
            $"{InboxUrl}/{email.Id}/assignment", new AssignInboxMessageRequest { ApplicationId = foreignApplication });

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        Assert.That(await response.Content.ReadAsStringAsync(), Does.Contain(ResourceAccess.ApplicationNotFound));
    }

    [Test]
    public async Task ApplicationCandidates_FindByTheSender_AndBySearch()
    {
        var email = await DeliverAsync();

        var bySender = await GetAsync<List<InboxApplicationCandidateResponse>>($"{InboxUrl}/{email.Id}/application-candidates");
        var bySearch = await GetAsync<List<InboxApplicationCandidateResponse>>($"{InboxUrl}/{email.Id}/application-candidates?search=matyas");
        var nothing = await GetAsync<List<InboxApplicationCandidateResponse>>($"{InboxUrl}/{email.Id}/application-candidates?search=neexistujici-jmeno");

        Assert.That(bySender!.Select(c => c.ApplicationId), Does.Contain(_applicationId));
        Assert.That(bySearch!.Select(c => c.ApplicationId), Does.Contain(_applicationId));
        Assert.That(nothing, Is.Empty);
    }

    // ---------- delete ----------

    [Test]
    public async Task Delete_RemovesTheEmailAndItsRawFile()
    {
        var email = await DeliverAsync(attachment: Pdf);
        Assert.That(RawExists(email), Is.True);

        using var response = await _organizer.Client.DeleteAsync($"{InboxUrl}/{email.Id}");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
        Assert.That(RawExists(email), Is.False);
        await _factory.WithDbAsync(async db =>
        {
            Assert.That(await db.InboundEmails.AnyAsync(e => e.Id == email.Id), Is.False);
            Assert.That(await db.InboundEmailAttachments.AnyAsync(a => a.InboundEmailId == email.Id), Is.False);
            Assert.That(await db.InboundMessages.AnyAsync(m => m.Id == email.InboundMessageId), Is.False);
        });
        using var again = await _organizer.Client.GetAsync($"{InboxUrl}/{email.Id}");
        Assert.That(again.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
    }

    [Test]
    public async Task Spam_DeletesTheEmailAtOnce_AndNotSpamIsRefused()
    {
        var email = await DeliverAsync();

        using var notSpam = await _organizer.Client.PatchAsJsonAsync($"{InboxUrl}/{email.Id}", new UpdateInboxMessageRequest { IsSpam = false });
        Assert.That(notSpam.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(RawExists(email), Is.True);

        using var spam = await _organizer.Client.PatchAsJsonAsync($"{InboxUrl}/{email.Id}", new UpdateInboxMessageRequest { IsSpam = true });

        Assert.That(spam.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That((await spam.Content.ReadFromJsonAsync<InboxMessageStateResponse>())!.Deleted, Is.True);
        Assert.That(RawExists(email), Is.False);
        Assert.That(await _factory.WithDbAsync(db => db.InboundEmails.AnyAsync(e => e.Id == email.Id)), Is.False);
    }

    // ---------- the preview and the answers (B-280, B-282, D-103) ----------

    private Task<PaginatedResponse<InboxListItemResponse>?> ListAsync(string query = "") =>
        GetAsync<PaginatedResponse<InboxListItemResponse>>($"{InboxUrl}?pageSize=100{query}");

    private Task<Guid[]> AnswerIdsOfAsync(Guid emailId) =>
        _factory.WithDbAsync(db => db.InboundEmailReplies.AsNoTracking().Where(r => r.InboundEmailId == emailId).Select(r => r.Id).ToArrayAsync());

    // D-107: an answer from the mailbox leaves with the signature of the organizer; the mailbox keeps only what the organizer wrote.
    [Test]
    public async Task Reply_CarriesTheSignatureOfTheOrganizer_AndTheMailboxKeepsOnlyTheText()
    {
        var email = await DeliverAsync();

        using var response = await ReplyAsync(email);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Accepted));
        var queued = (await response.Content.ReadFromJsonAsync<InboxReplyResponse>())!;
        var message = _factory.EmailQueue.Emails.Single(e => e.MessageId == queued.MessageId);
        var stored = await _factory.WithDbAsync(db => db.InboundEmailReplies.AsNoTracking().SingleAsync(r => r.InboundEmailId == email.Id));
        Assert.Multiple(() =>
        {
            Assert.That(message.Body, Does.StartWith("Dobrý den, na tábor máme ještě volná místa.<br>\n<br>\n"));
            Assert.That(message.Body, Does.Contain(">IT Tábory z.s.</strong>"), "the signature of the organizer: the name from the profile");
            Assert.That(message.Body, Does.Contain("Testovací 1, 110 00 Praha"), "and the address from the billing details");
            Assert.That(message.Body, Does.Contain("<hr"));
            Assert.That(message.Body, Does.Not.Contain("Termín:"), "a message that is assigned to no event has no block of an event");
            Assert.That(stored.Body, Is.EqualTo("Dobrý den, na tábor máme ještě volná místa."));
        });
    }

    [Test]
    public async Task Reply_ToAMessageAssignedToAnApplication_CarriesTheBlockOfItsEventOnceAboveTheSignature()
    {
        var email = await DeliverAsync();
        using var assigned = await _organizer.Client.PutAsJsonAsync(
            $"{InboxUrl}/{email.Id}/assignment", new AssignInboxMessageRequest { ApplicationId = _applicationId });
        Assert.That(assigned.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        using var response = await ReplyAsync(email);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Accepted));
        var queued = (await response.Content.ReadFromJsonAsync<InboxReplyResponse>())!;
        var message = _factory.EmailQueue.Emails.Single(e => e.MessageId == queued.MessageId);
        var block = System.Text.RegularExpressions.Regex.Matches(message.Body, "Termín:");
        Assert.Multiple(() =>
        {
            Assert.That(block, Has.Count.EqualTo(1), "the block of the event the message is assigned to, once");
            Assert.That(message.Body.IndexOf("Termín:", StringComparison.Ordinal), Is.LessThan(message.Body.IndexOf(">IT Tábory z.s.</strong>", StringComparison.Ordinal)),
                "above the signature");
            Assert.That(message.Body, Does.StartWith("Dobrý den, na tábor máme ještě volná místa.<br>\n<br>\n"));
        });
    }

    [Test]
    public async Task List_ShowsThePreviewOfTheText_AndTheAnswerMakesTheEmailAnswered_AndShowsUnderIt()
    {
        var email = await DeliverAsync(attachment: Pdf);
        var before = (await ListAsync())!.Items.Single(i => i.Id == email.Id);
        Assert.Multiple(() =>
        {
            Assert.That(before.Preview, Is.EqualTo("Dobrý den, posílám doklad."));
            Assert.That(before.IsReplied, Is.False);
        });

        using var response = await ReplyAsync(email, attachments: 1);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Accepted));
        var queued = (await response.Content.ReadFromJsonAsync<InboxReplyResponse>())!;
        var after = (await ListAsync())!.Items.Single(i => i.Id == email.Id);
        var detail = await GetAsync<InboxMessageDetailResponse>($"{InboxUrl}/{email.Id}");
        var stored = await _factory.WithDbAsync(db => db.InboundEmailReplies.AsNoTracking().SingleAsync(r => r.InboundEmailId == email.Id));
        Assert.That(after.IsReplied, Is.True);
        var reply = detail!.Replies.Single();
        Assert.Multiple(() =>
        {
            Assert.That(reply.Body, Is.EqualTo("Dobrý den, na tábor máme ještě volná místa."));
            Assert.That(reply.Recipient, Is.EqualTo(_parent.Email));
            Assert.That(reply.Subject, Is.EqualTo($"Re: {email.Subject}"));
            Assert.That(reply.SentAt, Is.EqualTo(DateTime.UtcNow).Within(TimeSpan.FromMinutes(5)));
            Assert.That(reply.Attachments.Select(a => (a.FileName, a.Size)), Is.EqualTo(new[] { ("informace0.pdf", (long)Pdf.Length) }));
            Assert.That(reply.DeliveryStatus, Is.EqualTo(EmailDeliveryStatus.Queued));
            Assert.That(stored.EmailMessageId, Is.EqualTo(queued.MessageId), "the delivery report of the worker finds the answer by it");
            Assert.That(stored.SentByUserId, Is.EqualTo(_organizer.UserId));
        });
    }

    [Test]
    public async Task AnAnswerThatWasRefused_IsNotKept()
    {
        var email = await DeliverAsync();

        using var empty = await ReplyAsync(email, body: "   ");

        Assert.That(empty.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await AnswerIdsOfAsync(email.Id), Is.Empty);
        Assert.That((await ListAsync())!.Items.Single(i => i.Id == email.Id).IsReplied, Is.False);
    }

    [TestCase("delete")]
    [TestCase("spam")]
    [TestCase("bulk-delete")]
    [TestCase("bulk-spam")]
    public async Task TheAnswersAndTheAttachmentsOfAnEmail_GoWithIt_WhateverWayItIsDeleted(string way)
    {
        var email = await DeliverAsync(attachment: Pdf);
        using var sent = await ReplyAsync(email, attachments: 1);
        Assert.That(sent.StatusCode, Is.EqualTo(HttpStatusCode.Accepted));
        var answerIds = await AnswerIdsOfAsync(email.Id);
        Assert.That(answerIds, Has.Length.EqualTo(1));

        using var response = way switch
        {
            "delete" => await _organizer.Client.DeleteAsync($"{InboxUrl}/{email.Id}"),
            "spam" => await _organizer.Client.PatchAsJsonAsync($"{InboxUrl}/{email.Id}", new UpdateInboxMessageRequest { IsSpam = true }),
            "bulk-delete" => await _organizer.Client.PostAsJsonAsync($"{InboxUrl}/bulk", new InboxBulkRequest { Ids = [email.Id], Action = InboxBulkAction.Delete }),
            _ => await _organizer.Client.PostAsJsonAsync($"{InboxUrl}/bulk", new InboxBulkRequest { Ids = [email.Id], Action = InboxBulkAction.Spam }),
        };

        Assert.That(response.IsSuccessStatusCode, Is.True, way);
        Assert.That(RawExists(email), Is.False);
        await _factory.WithDbAsync(async db =>
        {
            Assert.That(await db.InboundEmails.AnyAsync(e => e.Id == email.Id), Is.False);
            Assert.That(await db.InboundEmailAttachments.AnyAsync(a => a.InboundEmailId == email.Id), Is.False);
            Assert.That(await db.InboundEmailReplies.AnyAsync(r => answerIds.Contains(r.Id)), Is.False);
            Assert.That(await db.InboundEmailReplyAttachments.AnyAsync(a => answerIds.Contains(a.InboundEmailReplyId)), Is.False);
            Assert.That(await db.InboundMessages.AnyAsync(m => m.Id == email.InboundMessageId), Is.False);
        });
    }

    // ---------- several e-mails at once (B-283, D-103) ----------

    private Task<HttpResponseMessage> BulkAsync(InboxBulkAction action, IEnumerable<Guid> ids, ApiSession? caller = null) =>
        (caller ?? _organizer).Client.PostAsJsonAsync(
            $"/api/organizers/{(caller ?? _organizer).OrganizerId}/inbox/bulk", new InboxBulkRequest { Ids = [.. ids], Action = action });

    [Test]
    public async Task Bulk_ReadArchiveAndTakeThemBack_ActOnTheNamedEmailsOnly()
    {
        var first = await DeliverAsync();
        var second = await DeliverAsync();
        var third = await DeliverAsync();

        using var read = await BulkAsync(InboxBulkAction.Read, [first.Id, second.Id]);
        var afterRead = (await ListAsync())!.Items.ToDictionary(i => i.Id, i => i.IsRead);

        Assert.That(read.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That((await read.Content.ReadFromJsonAsync<InboxBulkResponse>())!.Affected, Is.EqualTo(2));
        Assert.That((afterRead[first.Id], afterRead[second.Id], afterRead[third.Id]), Is.EqualTo((true, true, false)));

        using var unread = await BulkAsync(InboxBulkAction.Unread, [first.Id]);
        using var archive = await BulkAsync(InboxBulkAction.Archive, [second.Id, third.Id]);
        var mailbox = (await ListAsync())!.Items.Select(i => i.Id).ToList();
        var archived = (await ListAsync("&archived=true"))!.Items.Select(i => i.Id).ToList();

        Assert.That(unread.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(archive.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(mailbox, Does.Contain(first.Id).And.Not.Contain(second.Id).And.Not.Contain(third.Id));
        Assert.That(archived, Does.Contain(second.Id).And.Contain(third.Id).And.Not.Contain(first.Id));

        using var back = await BulkAsync(InboxBulkAction.Unarchive, [third.Id]);

        Assert.That((await back.Content.ReadFromJsonAsync<InboxBulkResponse>())!.Affected, Is.EqualTo(1));
        Assert.That((await ListAsync())!.Items.Select(i => i.Id), Does.Contain(third.Id));
    }

    [Test]
    public async Task Bulk_DeleteAndSpam_DeleteAtOnce_WithTheRawFiles()
    {
        var kept = await DeliverAsync();
        var deleted = await DeliverAsync(attachment: Pdf);
        var spam = await DeliverAsync();

        using var one = await BulkAsync(InboxBulkAction.Delete, [deleted.Id]);
        using var two = await BulkAsync(InboxBulkAction.Spam, [spam.Id]);

        Assert.That(one.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(two.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(new[] { RawExists(deleted), RawExists(spam), RawExists(kept) }, Is.EqualTo(new[] { false, false, true }));
        var ids = (await ListAsync())!.Items.Select(i => i.Id).ToList();
        Assert.That(ids, Does.Contain(kept.Id).And.Not.Contain(deleted.Id).And.Not.Contain(spam.Id));
    }

    [Test]
    public async Task Bulk_WithTheIdsOfAnotherOrganizersEmails_TouchesNothing_AndCountsZero()
    {
        var mine = await DeliverAsync();

        // The other organizer names the e-mail of the first in his own mailbox: it is not there for him, so it is skipped, not refused.
        using var response = await BulkAsync(InboxBulkAction.Delete, [mine.Id, Guid.NewGuid()], _other);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That((await response.Content.ReadFromJsonAsync<InboxBulkResponse>())!.Affected, Is.Zero);
        Assert.That(await _factory.WithDbAsync(db => db.InboundEmails.AnyAsync(e => e.Id == mine.Id)), Is.True);
        Assert.That(RawExists(mine), Is.True);

        // And naming the first organizer's mailbox is refused for him as for any other call.
        using var foreign = await _other.Client.PostAsJsonAsync(
            $"{InboxUrl}/bulk", new InboxBulkRequest { Ids = [mine.Id], Action = InboxBulkAction.Delete });
        Assert.That(foreign.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
        Assert.That(await _factory.WithDbAsync(db => db.InboundEmails.AnyAsync(e => e.Id == mine.Id)), Is.True);
    }

    [Test]
    public async Task Bulk_WithoutIds_WithTooManyOfThem_OrWithAnUnknownOrMissingAction_IsRefused()
    {
        var email = await DeliverAsync();
        var url = $"{InboxUrl}/bulk";
        var tooMany = Enumerable.Range(0, InboxBulkRequest.MaxIds + 1).Select(_ => Guid.NewGuid()).ToList();

        using var none = await _organizer.Client.PostAsJsonAsync(url, new { ids = Array.Empty<Guid>(), action = "Read" });
        using var many = await _organizer.Client.PostAsJsonAsync(url, new { ids = tooMany, action = "Delete" });
        using var unknown = await _organizer.Client.PostAsJsonAsync(url, new { ids = new[] { email.Id }, action = "Explode" });
        using var missing = await _organizer.Client.PostAsJsonAsync(url, new { ids = new[] { email.Id } });
        using var noBody = await _organizer.Client.PostAsync(url, null);
        using var atTheLimit = await BulkAsync(InboxBulkAction.Read, tooMany.Take(InboxBulkRequest.MaxIds));

        Assert.Multiple(() =>
        {
            Assert.That(none.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(many.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(unknown.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(missing.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That((int)noBody.StatusCode, Is.GreaterThanOrEqualTo(400).And.LessThan(500));
            Assert.That(atTheLimit.StatusCode, Is.EqualTo(HttpStatusCode.OK), "exactly the limit is allowed");
        });
        Assert.That(await _factory.WithDbAsync(db => db.InboundEmails.AnyAsync(e => e.Id == email.Id)), Is.True, "nothing was deleted");
    }

    /// <summary>
    /// E-mails of the mailbox written straight to the database (no SMTP, no raw file): enough for the list and for marking as read. Their queue rows
    /// go with them when <see cref="RemoveAsync"/> is called.
    /// </summary>
    private async Task<List<Guid>> SeedEmailsAsync(int count, Guid campId, bool archived = false)
    {
        var emailIds = new List<Guid>();
        await _factory.WithDbAsync(async db =>
        {
            var now = DateTime.UtcNow.AddDays(-5);
            for (var i = 0; i < count; i++)
            {
                var rawPath = $"mail/raw/seed/{Guid.NewGuid():N}.eml";
                var message = new InboundMessage
                {
                    Id = Guid.NewGuid(), OrganizerId = _organizer.OrganizerId!.Value, Source = InboundMessageSource.Imap, Size = 10, RawPath = rawPath,
                    ReceivedAt = now, Status = InboundMessageStatus.Processed, ProcessedAt = now
                };
                var email = new InboundEmail
                {
                    Id = Guid.NewGuid(), OrganizerId = _organizer.OrganizerId!.Value, CampId = campId, InboundMessageId = message.Id,
                    Source = InboundMessageSource.Imap, FromAddress = "jana@example.test", FromName = "Jana", To = OwnMailbox,
                    Subject = $"Seed {i}", ReceivedAt = now.AddMinutes(i), RawPath = rawPath, Size = 10,
                    RawSha256 = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N"), ArchivedAt = archived ? now : null
                };
                db.InboundMessages.Add(message);
                db.InboundEmails.Add(email);
                emailIds.Add(email.Id);
            }

            await db.SaveChangesAsync();
        });
        return emailIds;
    }

    private Task RemoveAsync(IEnumerable<Guid> emailIds) =>
        _factory.WithDbAsync(db => db.InboundMessages.Where(m => db.InboundEmails.Any(e => e.InboundMessageId == m.Id && emailIds.Contains(e.Id))).ExecuteDeleteAsync());

    private async Task<InboxBulkResponse> MarkAllReadAsync(InboxMarkAllReadRequest request, ApiSession? caller = null)
    {
        using var response = await (caller ?? _organizer).Client.PostAsJsonAsync($"/api/organizers/{(caller ?? _organizer).OrganizerId}/inbox/mark-all-read", request);
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        return (await response.Content.ReadFromJsonAsync<InboxBulkResponse>())!;
    }

    [Test]
    public async Task MarkAllRead_MarksEveryUnreadEmailOfTheFilter_NotOnlyThePageOnTheScreen()
    {
        var camp = await _organizer.CreateOpenCampAsync();
        var seeded = await SeedEmailsAsync(45, camp);
        var archivedSeed = await SeedEmailsAsync(2, camp, archived: true);
        var outside = await DeliverAsync();
        try
        {
            var page = await GetAsync<PaginatedResponse<InboxListItemResponse>>($"{InboxUrl}?campId={camp}&pageSize=20");
            Assert.That(page!.TotalCount, Is.EqualTo(45), "more than a page of 20 is unread");

            var marked = await MarkAllReadAsync(new InboxMarkAllReadRequest { CampId = camp });

            Assert.That(marked.Affected, Is.EqualTo(45));
            Assert.That((await GetAsync<InboxUnreadCountResponse>($"{InboxUrl}/unread-count?campId={camp}"))!.UnreadCount, Is.Zero);
            var unread = await ListAsync("&unread=true");
            Assert.That(unread!.Items.Select(i => i.Id), Does.Contain(outside.Id), "an e-mail outside the filter stays unread");
            Assert.That(unread.Items.Select(i => i.Id).Intersect(seeded), Is.Empty);

            var again = await MarkAllReadAsync(new InboxMarkAllReadRequest { CampId = camp });
            Assert.That(again.Affected, Is.Zero, "nothing is left to mark");
            var archivedUnread = await _factory.WithDbAsync(db => db.InboundEmails.CountAsync(e => archivedSeed.Contains(e.Id) && e.ReadAt == null));
            Assert.That(archivedUnread, Is.EqualTo(2), "the archive is a list of its own: the mailbox is marked, not the archive");

            var archive = await MarkAllReadAsync(new InboxMarkAllReadRequest { CampId = camp, Archived = true });
            Assert.That(archive.Affected, Is.EqualTo(2));
        }
        finally
        {
            await RemoveAsync([.. seeded, .. archivedSeed]);
        }
    }

    [Test]
    public async Task MarkAllRead_WithTheFiltersOfTheList_MarksWhatTheListWouldShow()
    {
        var first = await DeliverAsync();
        var second = await DeliverAsync();
        using var assigned = await _organizer.Client.PutAsJsonAsync(
            $"{InboxUrl}/{second.Id}/assignment", new AssignInboxMessageRequest { ApplicationId = _applicationId });
        Assert.That(assigned.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        var bySearch = await MarkAllReadAsync(new InboxMarkAllReadRequest { Unassigned = true, Search = first.Subject });
        var states = (await ListAsync())!.Items.ToDictionary(i => i.Id, i => i.IsRead);

        Assert.That(bySearch.Affected, Is.EqualTo(1));
        Assert.That((states[first.Id], states[second.Id]), Is.EqualTo((true, false)), "only the unassigned e-mail the search finds");

        var byApplication = await MarkAllReadAsync(new InboxMarkAllReadRequest { ApplicationId = _applicationId });
        states = (await ListAsync())!.Items.ToDictionary(i => i.Id, i => i.IsRead);

        Assert.That(byApplication.Affected, Is.GreaterThanOrEqualTo(1));
        Assert.That(states[second.Id], Is.True);
    }

    [Test]
    public async Task MarkAllRead_OfAnotherOrganizer_NeverReachesThisMailbox()
    {
        var email = await DeliverAsync();

        var marked = await MarkAllReadAsync(new InboxMarkAllReadRequest(), _other);

        Assert.That(marked.Affected, Is.Zero, "the other organizer has no mail of his own");
        Assert.That((await ListAsync())!.Items.Single(i => i.Id == email.Id).IsRead, Is.False);
    }

    // ---------- the unread count of one camp (B-284, D-103) ----------

    [Test]
    public async Task UnreadCount_OfACamp_CountsTheUnreadEmailsAssignedToIt()
    {
        var camp = await _organizer.CreateOpenCampAsync();
        var first = await DeliverAsync();
        var second = await DeliverAsync();
        await DeliverAsync();
        foreach (var email in new[] { first, second })
        {
            using var assigned = await _organizer.Client.PutAsJsonAsync(
                $"{InboxUrl}/{email.Id}/assignment", new AssignInboxMessageRequest { CampId = camp });
            Assert.That(assigned.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        }

        var count = async () => (await GetAsync<InboxUnreadCountResponse>($"{InboxUrl}/unread-count?campId={camp}"))!.UnreadCount;
        Assert.That(await count(), Is.EqualTo(2));

        using var read = await _organizer.Client.PatchAsJsonAsync($"{InboxUrl}/{first.Id}", new UpdateInboxMessageRequest { IsRead = true });
        Assert.That(read.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(await count(), Is.EqualTo(1));

        using var archive = await _organizer.Client.PatchAsJsonAsync($"{InboxUrl}/{second.Id}", new UpdateInboxMessageRequest { IsArchived = true });
        Assert.That(archive.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(await count(), Is.Zero, "an archived e-mail is not counted");

        var otherMailbox = await _other.Client.GetFromJsonAsync<InboxUnreadCountResponse>(
            $"/api/organizers/{_other.OrganizerId}/inbox/unread-count?campId={camp}");
        var unknownCamp = await GetAsync<InboxUnreadCountResponse>($"{InboxUrl}/unread-count?campId={Guid.NewGuid()}");
        Assert.That(otherMailbox!.UnreadCount, Is.Zero, "a camp of another organizer counts nothing in this mailbox");
        Assert.That(unknownCamp!.UnreadCount, Is.Zero);
    }

    // ---------- who may ----------

    [Test]
    public async Task Admin_IsRefusedTheContent()
    {
        var email = await DeliverAsync(attachment: Pdf);

        using var list = await _admin.Client.GetAsync(InboxUrl);
        using var detail = await _admin.Client.GetAsync($"{InboxUrl}/{email.Id}");
        using var attachment = await _admin.Client.GetAsync($"{InboxUrl}/{email.Id}/attachments/{email.Attachments.Single().Id}");

        Assert.Multiple(async () =>
        {
            Assert.That(list.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(await list.Content.ReadAsStringAsync(), Does.Contain(ResourceAccess.MailboxAdminDenied));
            Assert.That(detail.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(attachment.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
        });
    }

    // The organizer reads the summary of its own mail on the page of the mail settings (api/organizers/{id}/mail-status); it is not the way to anybody else's.
    [Test]
    public async Task Organizer_SeesTheSummaryOfItsOwnMail_WithoutTheContent_AnotherOrganizerDoesNot()
    {
        var email = await DeliverAsync(attachment: Pdf);
        var url = $"/api/organizers/{_organizer.OrganizerId}/mail-status";

        using var own = await _organizer.Client.GetAsync(url);
        using var foreign = await _other.Client.GetAsync(url);
        using var parent = await _parent.Client.GetAsync(url);
        var ownText = await own.Content.ReadAsStringAsync();

        Assert.Multiple(async () =>
        {
            Assert.That(own.StatusCode, Is.EqualTo(HttpStatusCode.OK), ownText);
            Assert.That(ownText, Does.Not.Contain(email.Subject).And.Not.Contain(_parent.Email).And.Not.Contain("doklad.pdf"));
            Assert.That(foreign.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(await foreign.Content.ReadAsStringAsync(), Does.Contain(ResourceAccess.AccessDenied));
            Assert.That(parent.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
        });
        var summary = (await own.Content.ReadFromJsonAsync<OrganizerMailStatusResponse>())!;
        Assert.Multiple(() =>
        {
            Assert.That(summary.MessageCount, Is.GreaterThanOrEqualTo(1));
            Assert.That(summary.UnreadCount, Is.GreaterThanOrEqualTo(1));
            Assert.That(summary.LastReceivedAt, Is.Not.Null);
            Assert.That(summary.PendingMessageCount, Is.Zero);
            Assert.That(summary.FailedMessageCount, Is.Zero);
            Assert.That(summary.FailedDeliveryCount, Is.Zero);
            Assert.That(summary.OwnSmtpActive, Is.False);
        });
    }

    [Test]
    public async Task AnotherOrganizer_CannotReadTheMailbox_AndDoesNotFindItsEmailsInItsOwn()
    {
        var email = await DeliverAsync();

        using var foreignMailbox = await _other.Client.GetAsync(InboxUrl);
        using var ownMailbox = await _other.Client.GetAsync($"/api/organizers/{_other.OrganizerId}/inbox/{email.Id}");
        using var ownList = await _other.Client.GetAsync($"/api/organizers/{_other.OrganizerId}/inbox?pageSize=100");

        Assert.That(foreignMailbox.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
        Assert.That(ownMailbox.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        Assert.That(await ownList.Content.ReadAsStringAsync(), Does.Not.Contain(email.Id.ToString()));
    }

    [Test]
    public async Task Parent_IsRefusedTheMailbox()
    {
        using var response = await _parent.Client.GetAsync(InboxUrl);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
    }

    // ---------- attachments into the application (D-098) ----------

    private string ApplicationUrl => $"/api/applications/{_applicationId}";

    private async Task<Guid> NewRequiredDocumentAsync() =>
        await _organizer.CreateRequiredDocumentAsync(_campId, submissionRequired: false, $"Doklad {Guid.NewGuid():N}");

    private Task<HttpResponseMessage> SaveAsDocumentAsync(InboundEmail email, Guid requiredDocumentId, bool approve = false, ApiSession? caller = null) =>
        (caller ?? _organizer).Client.PostAsJsonAsync(
            $"{InboxUrl}/{email.Id}/attachments/{email.Attachments.Single().Id}/save-as-document",
            new SaveInboxAttachmentAsDocumentRequest { ApplicationId = _applicationId, RequiredDocumentId = requiredDocumentId, Approve = approve });

    private Task<HttpResponseMessage> SaveAsFileAsync(InboundEmail email, string? note = null, ApiSession? caller = null) =>
        (caller ?? _organizer).Client.PostAsJsonAsync(
            $"{InboxUrl}/{email.Id}/attachments/{email.Attachments.Single().Id}/save-as-file",
            new SaveInboxAttachmentAsFileRequest { ApplicationId = _applicationId, Note = note });

    private Task<List<ApplicationDocumentListItemResponse>?> DocumentsOfAsync(ApiSession caller) =>
        caller.Client.GetFromJsonAsync<List<ApplicationDocumentListItemResponse>>($"{ApplicationUrl}/documents");

    private bool StoredFileExists(string storagePath) => File.Exists(Path.Combine(Uploads, storagePath));

    private Task<int> ApprovalEmailsAsync() =>
        _factory.WithDbAsync(db => db.ApplicationEmailLogs.CountAsync(l => l.ApplicationId == _applicationId && l.TemplateCode == "document_approved"));

    [Test]
    public async Task SaveAsDocument_StoresTheAttachmentInTheNameOfTheParent_AndTheParentSeesItWithTheSameBytes()
    {
        var email = await DeliverAsync(attachment: Pdf);
        var requiredDocumentId = await NewRequiredDocumentAsync();
        var approvalEmailsBefore = await ApprovalEmailsAsync();

        using var response = await SaveAsDocumentAsync(email, requiredDocumentId);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        var saved = (await response.Content.ReadFromJsonAsync<SaveInboxAttachmentAsDocumentResponse>())!;
        Assert.Multiple(() =>
        {
            Assert.That(saved.Status, Is.EqualTo(ApplicationDocumentStatus.PendingReview));
            Assert.That(saved.SenderMatchesApplication, Is.True);
            Assert.That(saved.Warning, Is.Null);
        });
        var document = (await DocumentsOfAsync(_parent))!.Single(d => d.Id == saved.DocumentId);
        Assert.Multiple(() =>
        {
            Assert.That(document.UploadedByOrganizer, Is.True);
            Assert.That(document.Status, Is.EqualTo(ApplicationDocumentStatus.PendingReview));
            Assert.That(document.FileName, Is.EqualTo("doklad.pdf"));
        });
        using var file = await _parent.Client.GetAsync($"{ApplicationUrl}/documents/{saved.DocumentId}/file");
        Assert.That(await file.Content.ReadAsByteArrayAsync(), Is.EqualTo(Pdf), "the parent reads the bytes of the attachment");
        var row = await _factory.WithDbAsync(db => db.ApplicationDocuments.AsNoTracking().SingleAsync(d => d.Id == saved.DocumentId));
        Assert.That(row.UploadedByUserId, Is.EqualTo(_organizer.UserId));
        Assert.That(await ApprovalEmailsAsync(), Is.EqualTo(approvalEmailsBefore), "saving without approval sends the parent nothing");
        using var stillThere = await _organizer.Client.GetAsync($"{InboxUrl}/{email.Id}");
        Assert.That(stillThere.StatusCode, Is.EqualTo(HttpStatusCode.OK), "the e-mail stays in the mailbox");
    }

    [Test]
    public async Task SaveAsDocument_WithApprove_ApprovesAtOnce_AndTheParentIsToldOnce()
    {
        var email = await DeliverAsync(attachment: Pdf);
        var requiredDocumentId = await NewRequiredDocumentAsync();
        var approvalEmailsBefore = await ApprovalEmailsAsync();

        using var response = await SaveAsDocumentAsync(email, requiredDocumentId, approve: true);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        var saved = (await response.Content.ReadFromJsonAsync<SaveInboxAttachmentAsDocumentResponse>())!;
        Assert.That(saved.Status, Is.EqualTo(ApplicationDocumentStatus.Approved));
        Assert.That((await DocumentsOfAsync(_parent))!.Single(d => d.Id == saved.DocumentId).Status, Is.EqualTo(ApplicationDocumentStatus.Approved));
        Assert.That(await ApprovalEmailsAsync(), Is.EqualTo(approvalEmailsBefore + 1));

        // An approved document is not replaced: the second save is refused and nothing more happens.
        using var again = await SaveAsDocumentAsync(email, requiredDocumentId, approve: true);
        Assert.That(again.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await again.Content.ReadAsStringAsync(), Does.Contain("Opětovné nahrání je možné pouze u zamítnutých dokumentů"));
        Assert.That(await ApprovalEmailsAsync(), Is.EqualTo(approvalEmailsBefore + 1));
        Assert.That((await DocumentsOfAsync(_parent))!.Count(d => d.RequiredDocumentId == requiredDocumentId), Is.EqualTo(1));
    }

    [Test]
    public async Task SaveAsDocument_ReplacesARejectedDocument()
    {
        var email = await DeliverAsync(attachment: Pdf);
        var requiredDocumentId = await NewRequiredDocumentAsync();
        using var first = await SaveAsDocumentAsync(email, requiredDocumentId);
        var firstId = (await first.Content.ReadFromJsonAsync<SaveInboxAttachmentAsDocumentResponse>())!.DocumentId;
        using var rejected = await _organizer.Client.PatchAsJsonAsync($"{ApplicationUrl}/documents/{firstId}/review",
            new ReviewDocumentRequest { NewStatus = ApplicationDocumentStatus.Rejected, Comment = "Nečitelné." });
        Assert.That(rejected.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        using var second = await SaveAsDocumentAsync(email, requiredDocumentId);

        Assert.That(second.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        var secondId = (await second.Content.ReadFromJsonAsync<SaveInboxAttachmentAsDocumentResponse>())!.DocumentId;
        var documents = (await DocumentsOfAsync(_parent))!.Where(d => d.RequiredDocumentId == requiredDocumentId).ToList();
        Assert.That(documents.Select(d => d.Id), Does.Contain(secondId));
        Assert.That(documents.Single(d => d.Id == secondId).Status, Is.EqualTo(ApplicationDocumentStatus.PendingReview));
    }

    [Test]
    public async Task SaveAsDocument_OfAnotherSender_CarriesAWarning_AndMayNotBeApprovedAtOnce()
    {
        var email = await DeliverAsync(attachment: Pdf, from: "kamaradka@example.test");
        var requiredDocumentId = await NewRequiredDocumentAsync();
        var approvalEmailsBefore = await ApprovalEmailsAsync();

        using var approve = await SaveAsDocumentAsync(email, requiredDocumentId, approve: true);

        Assert.That(approve.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That((await DocumentsOfAsync(_parent))!.Any(d => d.RequiredDocumentId == requiredDocumentId), Is.False, "nothing is saved");
        Assert.That(await ApprovalEmailsAsync(), Is.EqualTo(approvalEmailsBefore));

        using var save = await SaveAsDocumentAsync(email, requiredDocumentId);

        Assert.That(save.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        var saved = (await save.Content.ReadFromJsonAsync<SaveInboxAttachmentAsDocumentResponse>())!;
        Assert.Multiple(() =>
        {
            Assert.That(saved.SenderMatchesApplication, Is.False);
            Assert.That(saved.Warning, Is.Not.Null.And.Not.Empty);
            Assert.That(saved.Status, Is.EqualTo(ApplicationDocumentStatus.PendingReview));
        });
    }

    [Test]
    public async Task SaveAsDocument_OfAFailedVerification_MayNotBeApprovedAtOnce()
    {
        var email = await DeliverAsyncVerifiedAs(SenderVerificationStatus.Failed);
        var requiredDocumentId = await NewRequiredDocumentAsync();

        using var approve = await SaveAsDocumentAsync(email, requiredDocumentId, approve: true);
        using var save = await SaveAsDocumentAsync(email, requiredDocumentId);

        Assert.That(approve.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(save.StatusCode, Is.EqualTo(HttpStatusCode.Created), "saving for the organizer to look at stays possible");
    }

    private async Task<InboundEmail> DeliverAsyncVerifiedAs(SenderVerificationStatus status)
    {
        _verifier.Handler = (_, _, _) => Task.FromResult(ScriptedSenderVerifier.WithStatus(status));
        try
        {
            return await DeliverAsync(attachment: Pdf);
        }
        finally
        {
            _verifier.Handler = null;
        }
    }

    [Test]
    public async Task SaveAsDocument_OfARenamedWebPage_IsRefused_AndNothingIsStored()
    {
        var email = await DeliverAsync(attachment: "<html><script>alert(document.cookie)</script></html>"u8.ToArray());
        var requiredDocumentId = await NewRequiredDocumentAsync();

        using var response = await SaveAsDocumentAsync(email, requiredDocumentId);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await response.Content.ReadAsStringAsync(), Does.Contain("Obsah souboru neodpovídá"));
        Assert.That((await DocumentsOfAsync(_parent))!.Any(d => d.RequiredDocumentId == requiredDocumentId), Is.False);
    }

    [Test]
    public async Task SaveAsDocument_ToARequiredDocumentOfAnotherCamp_IsRefused()
    {
        var email = await DeliverAsync(attachment: Pdf);
        var otherCamp = await _organizer.CreateCampAsync();
        var foreignRequiredDocument = await _organizer.CreateRequiredDocumentAsync(otherCamp, submissionRequired: false, $"Doklad {Guid.NewGuid():N}");

        using var response = await SaveAsDocumentAsync(email, foreignRequiredDocument);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await response.Content.ReadAsStringAsync(), Does.Contain("nepatří"));
    }

    [Test]
    public async Task OrganizerDeletesADocumentSavedInTheNameOfTheParent_ButNotOneTheParentUploaded()
    {
        var email = await DeliverAsync(attachment: Pdf);
        var onBehalfRequirement = await NewRequiredDocumentAsync();
        using var saved = await SaveAsDocumentAsync(email, onBehalfRequirement);
        var onBehalfId = (await saved.Content.ReadFromJsonAsync<SaveInboxAttachmentAsDocumentResponse>())!.DocumentId;
        var storagePath = (await _factory.WithDbAsync(db => db.ApplicationDocuments.AsNoTracking().SingleAsync(d => d.Id == onBehalfId))).StoragePath;
        Assert.That(StoredFileExists(storagePath), Is.True);

        var parentRequirement = await NewRequiredDocumentAsync();
        using var upload = new MultipartFormDataContent();
        upload.Add(new StringContent(parentRequirement.ToString()), "requiredDocumentId");
        var pdfPart = new ByteArrayContent(Pdf);
        pdfPart.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/pdf");
        upload.Add(pdfPart, "file", "rodic.pdf");
        using var parentUpload = await _parent.Client.PostAsync($"{ApplicationUrl}/documents", upload);
        Assert.That(parentUpload.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        var parentDocumentId = (await parentUpload.Content.ReadFromJsonAsync<UploadApplicationDocumentResponse>())!.DocumentId;

        using var refused = await _organizer.Client.DeleteAsync($"{ApplicationUrl}/documents/{parentDocumentId}/uploaded-by-organizer");
        using var asParent = await _parent.Client.DeleteAsync($"{ApplicationUrl}/documents/{onBehalfId}/uploaded-by-organizer");
        using var asAdmin = await _admin.Client.DeleteAsync($"{ApplicationUrl}/documents/{onBehalfId}/uploaded-by-organizer");
        using var deleted = await _organizer.Client.DeleteAsync($"{ApplicationUrl}/documents/{onBehalfId}/uploaded-by-organizer");

        Assert.Multiple(() =>
        {
            Assert.That(refused.StatusCode, Is.EqualTo(HttpStatusCode.Conflict), "the parent's own document stays his");
            Assert.That(asParent.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(asAdmin.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(deleted.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
            Assert.That(StoredFileExists(storagePath), Is.False, "the file is gone with the row");
        });
        var left = (await DocumentsOfAsync(_parent))!.Select(d => d.Id).ToList();
        Assert.That(left, Does.Not.Contain(onBehalfId));
        Assert.That(left, Does.Contain(parentDocumentId));
    }

    [Test]
    public async Task SaveAsFile_KeepsACopy_ParentReadsItWithoutTheNote_AndOnlyTheOrganizerDeletesIt()
    {
        var email = await DeliverAsync(attachment: Pdf);

        using var response = await SaveAsFileAsync(email, note: "  Od babičky, vyřídit s rodiči.  ");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        var saved = (await response.Content.ReadFromJsonAsync<ApplicationFileResponse>())!;
        Assert.Multiple(() =>
        {
            Assert.That(saved.FileName, Is.EqualTo("doklad.pdf"));
            Assert.That(saved.ContentType, Is.EqualTo("application/pdf"));
            Assert.That(saved.Size, Is.EqualTo(Pdf.Length));
            Assert.That(saved.Note, Is.EqualTo("Od babičky, vyřídit s rodiči."));
        });

        var organizerSees = await _organizer.Client.GetFromJsonAsync<List<ApplicationFileResponse>>($"{ApplicationUrl}/files");
        var parentSees = await _parent.Client.GetFromJsonAsync<List<ApplicationFileResponse>>($"{ApplicationUrl}/files");
        var adminSees = await _admin.Client.GetFromJsonAsync<List<ApplicationFileResponse>>($"{ApplicationUrl}/files");
        Assert.Multiple(() =>
        {
            Assert.That(organizerSees!.Single(f => f.Id == saved.Id).Note, Is.EqualTo("Od babičky, vyřídit s rodiči."));
            Assert.That(parentSees!.Single(f => f.Id == saved.Id).Note, Is.Null, "the note is for the organizer side");
            Assert.That(adminSees!.Single(f => f.Id == saved.Id).Note, Is.Null);
        });

        using var download = await _parent.Client.GetAsync($"{ApplicationUrl}/files/{saved.Id}/file");
        Assert.That(download.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(await download.Content.ReadAsByteArrayAsync(), Is.EqualTo(Pdf));
        Assert.Multiple(() =>
        {
            Assert.That(download.Content.Headers.ContentDisposition!.DispositionType, Is.EqualTo("attachment"));
            Assert.That(download.Content.Headers.ContentType!.MediaType, Is.EqualTo("application/pdf"));
            Assert.That(download.Headers.GetValues("X-Content-Type-Options"), Is.EqualTo(new[] { "nosniff" }));
        });

        using var asParent = await _parent.Client.DeleteAsync($"{ApplicationUrl}/files/{saved.Id}");
        using var asAdmin = await _admin.Client.DeleteAsync($"{ApplicationUrl}/files/{saved.Id}");
        var storagePath = (await _factory.WithDbAsync(db => db.ApplicationFiles.AsNoTracking().SingleAsync(f => f.Id == saved.Id))).StoragePath;
        Assert.Multiple(() =>
        {
            Assert.That(asParent.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden), "the parent only reads");
            Assert.That(asAdmin.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(StoredFileExists(storagePath), Is.True);
        });

        using var deleted = await _organizer.Client.DeleteAsync($"{ApplicationUrl}/files/{saved.Id}");
        Assert.That(deleted.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
        Assert.That(StoredFileExists(storagePath), Is.False);
        using var gone = await _parent.Client.GetAsync($"{ApplicationUrl}/files/{saved.Id}/file");
        Assert.That(gone.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
    }

    [Test]
    public async Task SavedFile_SurvivesTheDeletionOfItsEmail()
    {
        var email = await DeliverAsync(attachment: Pdf);
        using var response = await SaveAsFileAsync(email);
        var saved = (await response.Content.ReadFromJsonAsync<ApplicationFileResponse>())!;

        using var deleted = await _organizer.Client.DeleteAsync($"{InboxUrl}/{email.Id}");

        Assert.That(deleted.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
        using var download = await _parent.Client.GetAsync($"{ApplicationUrl}/files/{saved.Id}/file");
        Assert.That(download.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(await download.Content.ReadAsByteArrayAsync(), Is.EqualTo(Pdf));
        var row = await _factory.WithDbAsync(db => db.ApplicationFiles.AsNoTracking().SingleAsync(f => f.Id == saved.Id));
        Assert.That(row.SourceInboundEmailId, Is.Null, "the link to the deleted e-mail is cut");
    }

    [Test]
    public async Task SaveAsFile_OfARenamedWebPage_IsRefused()
    {
        var web = await DeliverAsync(attachment: "<html><script>alert(1)</script></html>"u8.ToArray());

        using var renamed = await SaveAsFileAsync(web);

        Assert.That(renamed.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await renamed.Content.ReadAsStringAsync(), Does.Contain("Obsah souboru neodpovídá"));
        var files = await _organizer.Client.GetFromJsonAsync<List<ApplicationFileResponse>>($"{ApplicationUrl}/files");
        Assert.That(files!.Any(f => f.FileName == "doklad.pdf" && f.Size != Pdf.Length), Is.False, "nothing is stored");
    }

    [Test]
    public async Task SavingFromTheMailbox_IsRefusedToTheAdmin_AndAnotherParentDoesNotSeeTheFiles()
    {
        var email = await DeliverAsync(attachment: Pdf);
        var requiredDocumentId = await NewRequiredDocumentAsync();
        var otherParent = await _factory.RegisterParentAsync();

        using var asDocument = await SaveAsDocumentAsync(email, requiredDocumentId, caller: _admin);
        using var asFile = await SaveAsFileAsync(email, caller: _admin);
        using var foreignFiles = await otherParent.Client.GetAsync($"{ApplicationUrl}/files");

        Assert.Multiple(async () =>
        {
            Assert.That(asDocument.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(await asDocument.Content.ReadAsStringAsync(), Does.Contain(ResourceAccess.MailboxAdminDenied));
            Assert.That(asFile.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(foreignFiles.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
        });
        Assert.That((await DocumentsOfAsync(_parent))!.Any(d => d.RequiredDocumentId == requiredDocumentId), Is.False);
    }

    // ---------- the reply (D-098) ----------

    private async Task<HttpResponseMessage> ReplyAsync(
        InboundEmail email, string? body = "Dobrý den, na tábor máme ještě volná místa.", int attachments = 0, ApiSession? caller = null, Guid? organizerId = null)
    {
        using var form = new MultipartFormDataContent();
        if (body is not null)
        {
            form.Add(new StringContent(body), "Body");
        }

        for (var i = 0; i < attachments; i++)
        {
            var part = new ByteArrayContent(Pdf);
            part.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/pdf");
            form.Add(part, "attachments", $"informace{i}.pdf");
        }

        return await (caller ?? _organizer).Client.PostAsync($"/api/organizers/{organizerId ?? _organizer.OrganizerId}/inbox/{email.Id}/reply", form);
    }

    private int RepliesQueued() => _factory.EmailQueue.Emails.Count(e => e.TemplateCode == InboxReplyService.TemplateCode);

    [Test]
    public async Task Reply_GoesForTheOrganizer_WithTheThreadHeaders_AndTheAnswerOfTheParentIsAssignedToTheApplication()
    {
        var email = await DeliverAsync();
        using var assigned = await _organizer.Client.PutAsJsonAsync(
            $"{InboxUrl}/{email.Id}/assignment", new AssignInboxMessageRequest { ApplicationId = _applicationId });
        Assert.That(assigned.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        using var response = await ReplyAsync(email, attachments: 1);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Accepted));
        var reply = (await response.Content.ReadFromJsonAsync<InboxReplyResponse>())!;
        Assert.That(reply.LoggedToApplication, Is.True);
        Assert.That(reply.Recipient, Is.EqualTo(_parent.Email));
        var sent = _factory.EmailQueue.Emails.Single(e => e.MessageId == reply.MessageId);
        var contact = await ContactEmailAsync();
        Assert.Multiple(() =>
        {
            Assert.That(sent.To, Is.EqualTo(_parent.Email));
            Assert.That(sent.Subject, Is.EqualTo($"Re: {email.Subject}"));
            Assert.That(sent.Body, Does.Contain("na tábor máme ještě volná místa"));
            Assert.That(sent.OrganizerId, Is.EqualTo(_organizer.OrganizerId), "the dispatcher sends it as the organizer's mail");
            Assert.That(sent.ReplyTo, Is.EqualTo(contact), "the replies go to the contact e-mail of the organizer");
            Assert.That(sent.InReplyTo, Is.EqualTo(email.MessageIdHeader));
            Assert.That(sent.References, Does.Contain(email.MessageIdHeader));
            Assert.That(sent.Attachments.Select(a => a.FileName), Is.EqualTo(new[] { "informace0.pdf" }));
            Assert.That(Convert.FromBase64String(sent.Attachments.Single().Base64Content), Is.EqualTo(Pdf));
        });
        var log = await _factory.WithDbAsync(db => db.ApplicationEmailLogs.AsNoTracking().SingleAsync(l => l.EmailMessageId == reply.MessageId));
        Assert.Multiple(() =>
        {
            Assert.That(log.ApplicationId, Is.EqualTo(_applicationId));
            Assert.That(log.EmailType, Is.EqualTo(ApplicationEmailType.Custom));
            Assert.That(log.SentByUserId, Is.EqualTo(_organizer.UserId));
        });

        // The parent answers with In-Reply-To of our e-mail (its Message-Id is the id of the e-mail at the domain of the sender): the thread assigns it.
        var answer = await DeliverAsync(configure: m => m.InReplyTo = $"{reply.MessageId:N}@smtp.tabormat.test");

        Assert.Multiple(() =>
        {
            Assert.That(answer.ApplicationId, Is.EqualTo(_applicationId));
            Assert.That(answer.AssignmentSource, Is.EqualTo(InboundAssignmentSource.Thread));
        });
    }

    [Test]
    public async Task Reply_ToAMessageThatNamesAStrangerInReplyTo_GivesHimNoLineOfTheHistoryOfTheApplication()
    {
        // The From is the parent's (forged), the Reply-To the attacker's: the reply goes where the sender asked, but it is no line of the application.
        var email = await DeliverAsync(configure: m => m.ReplyTo.Add(MailboxAddress.Parse("utocnik@example.test")));
        using var assigned = await _organizer.Client.PutAsJsonAsync(
            $"{InboxUrl}/{email.Id}/assignment", new AssignInboxMessageRequest { ApplicationId = _applicationId });
        Assert.That(assigned.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        using var response = await ReplyAsync(email);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Accepted));
        var reply = (await response.Content.ReadFromJsonAsync<InboxReplyResponse>())!;
        var sent = _factory.EmailQueue.Emails.Single(e => e.MessageId == reply.MessageId);
        Assert.Multiple(() =>
        {
            Assert.That(reply.Recipient, Is.EqualTo("utocnik@example.test"));
            Assert.That(reply.LoggedToApplication, Is.False);
            Assert.That(sent.To, Is.EqualTo("utocnik@example.test"));
        });
        Assert.That(await _factory.WithDbAsync(db => db.ApplicationEmailLogs.AnyAsync(l => l.EmailMessageId == reply.MessageId)), Is.False);

        // The stranger answers the thread: nothing ties his message to the application.
        var answer = await DeliverAsync(from: "utocnik@example.test", configure: m => m.InReplyTo = $"{reply.MessageId:N}@smtp.tabormat.test");
        Assert.That(answer.ApplicationId, Is.Null);
    }

    [Test]
    public async Task Reply_ToAnUnassignedEmail_GoesForTheOrganizer_AndIsNoLineOfAnyApplication()
    {
        var email = await DeliverAsync(from: "kamaradka@example.test");

        using var response = await ReplyAsync(email);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Accepted));
        var reply = (await response.Content.ReadFromJsonAsync<InboxReplyResponse>())!;
        Assert.That(reply.LoggedToApplication, Is.False);
        var sent = _factory.EmailQueue.Emails.Single(e => e.MessageId == reply.MessageId);
        var contact = await ContactEmailAsync();
        Assert.Multiple(() =>
        {
            Assert.That(sent.To, Is.EqualTo("kamaradka@example.test"));
            Assert.That(sent.OrganizerId, Is.EqualTo(_organizer.OrganizerId));
            Assert.That(sent.ReplyTo, Is.EqualTo(contact), "the replies go to the contact e-mail of the organizer");
        });
        Assert.That(await _factory.WithDbAsync(db => db.ApplicationEmailLogs.AnyAsync(l => l.EmailMessageId == reply.MessageId)), Is.False);
    }

    [Test]
    public async Task Reply_ToAnAutomaticMessage_IsRefused()
    {
        var email = await DeliverAsync(configure: m => m.Headers.Add("Auto-Submitted", "auto-replied"));
        var before = RepliesQueued();

        using var response = await ReplyAsync(email);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await response.Content.ReadAsStringAsync(), Does.Contain(InboxReplyService.AutomaticMessageError));
        Assert.That(RepliesQueued(), Is.EqualTo(before));
    }

    [Test]
    public async Task Reply_IsRefusedForAnEmptyText_TooManyAttachments_TheAdmin_AParent_AndAnotherOrganizer()
    {
        var email = await DeliverAsync();
        var before = RepliesQueued();

        using var noText = await ReplyAsync(email, body: null);
        using var blank = await ReplyAsync(email, body: "   ");
        using var tooMany = await ReplyAsync(email, attachments: BulkEmailAttachments.MaxCount + 1);
        using var asAdmin = await ReplyAsync(email, caller: _admin);
        using var asParent = await ReplyAsync(email, caller: _parent);
        using var asOther = await ReplyAsync(email, caller: _other);
        using var underOwnId = await ReplyAsync(email, caller: _other, organizerId: _other.OrganizerId);

        Assert.Multiple(async () =>
        {
            Assert.That(noText.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(blank.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(tooMany.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(await tooMany.Content.ReadAsStringAsync(), Does.Contain("Maximální počet příloh"));
            Assert.That(asAdmin.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(await asAdmin.Content.ReadAsStringAsync(), Does.Contain(ResourceAccess.MailboxAdminDenied));
            Assert.That(asParent.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(asOther.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That(underOwnId.StatusCode, Is.EqualTo(HttpStatusCode.NotFound), "the e-mail is not in the mailbox of the other organizer");
        });
        Assert.That(RepliesQueued(), Is.EqualTo(before));
    }

    // ---------- the notification about new mail (D-098) ----------

    private bool _notifierFails;

    // The real notifier, unless a test makes it fail: the processing of a message must not depend on the courtesy that follows it.
    private sealed class FlakyNotifier(IInboxNotificationService inner, Func<bool> fails) : IInboxNotificationService
    {
        public Task<InboxNotificationOutcome> NotifyNewMailAsync(InboundEmail email, CancellationToken cancellationToken = default) =>
            fails() ? throw new InvalidOperationException("the notification broke") : inner.NotifyNewMailAsync(email, cancellationToken);
    }

    private async Task<string> ContactEmailAsync() =>
        await _factory.WithDbAsync(db => db.Organizers.AsNoTracking().Where(o => o.Id == _organizer.OrganizerId).Select(o => o.ContactEmail).SingleAsync());

    private async Task ForgetNotificationsAsync(bool dropTheRow = false)
    {
        await _factory.WithDbAsync(async db =>
        {
            var rows = db.OrganizerMailSettings.Where(s => s.OrganizerId == _organizer.OrganizerId);
            if (dropTheRow)
            {
                await rows.ExecuteDeleteAsync();
            }
            else
            {
                await rows.ExecuteUpdateAsync(set => set.SetProperty(s => s.LastNewMailNotifiedAt, (DateTime?)null).SetProperty(s => s.NotifyOnNewMail, true));
            }
        });
    }

    private async Task<List<EmailMessage>> NotificationsAsync() =>
        _factory.EmailQueue.EmailsTo(await ContactEmailAsync()).Where(e => e.TemplateCode == InboxNotificationService.TemplateCode).ToList();

    [Test]
    public async Task NewMail_NotifiesTheContactEmail_OnceInThirtyMinutes_WithoutAnythingOfTheMessage()
    {
        await ForgetNotificationsAsync(dropTheRow: true);
        var before = (await NotificationsAsync()).Count;

        var contact = await ContactEmailAsync();
        var first = await DeliverAsync();
        var afterFirst = await NotificationsAsync();
        await DeliverAsync();
        var afterSecond = await NotificationsAsync();

        Assert.That(afterFirst, Has.Count.EqualTo(before + 1));
        Assert.That(afterSecond, Has.Count.EqualTo(before + 1), "the second message came within the interval");
        var sent = afterFirst.Last();
        Assert.Multiple(() =>
        {
            Assert.That(sent.To, Is.EqualTo(contact));
            Assert.That(sent.ReplyTo, Is.Null);
            Assert.That(sent.Transport, Is.Null);
            Assert.That(sent.Headers!["Auto-Submitted"], Is.EqualTo("auto-generated"));
            Assert.That(sent.Headers["X-Tabormat-Notification"], Is.EqualTo("inbox-new-mail"));
            Assert.That(sent.Subject + sent.Body, Does.Not.Contain(first.Subject).And.Not.Contain(first.FromAddress).And.Not.Contain("Jana Nováková"));
            Assert.That(sent.Body, Does.Contain("/organizer/inbox").And.Contain("/organizer/mail-settings"));
        });
        var row = await _factory.WithDbAsync(db => db.OrganizerMailSettings.AsNoTracking().SingleAsync(s => s.OrganizerId == _organizer.OrganizerId));
        Assert.Multiple(() =>
        {
            Assert.That(row.NotifyOnNewMail, Is.True);
            Assert.That(row.LastNewMailNotifiedAt, Is.Not.Null);
            Assert.That(row.Host, Is.Null, "the row an organizer without settings gets holds the defaults");
            Assert.That(row.ReplyMode, Is.EqualTo(MailReplyMode.ContactEmail));
        });

        // The interval is over: the next message notifies again.
        await _factory.WithDbAsync(db => db.OrganizerMailSettings
            .Where(s => s.OrganizerId == _organizer.OrganizerId)
            .ExecuteUpdateAsync(set => set.SetProperty(s => s.LastNewMailNotifiedAt, DateTime.UtcNow.AddMinutes(-31))));
        await DeliverAsync();
        Assert.That(await NotificationsAsync(), Has.Count.EqualTo(before + 2));
    }

    [Test]
    public async Task TheClaimOfTheInterval_IsWonByExactlyOneOfManyAtOnce_EvenWhenTheOrganizerHasNoRowYet()
    {
        await ForgetNotificationsAsync(dropTheRow: true);

        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(async _ =>
        {
            using var scope = _factory.Services.CreateScope();
            var settings = scope.ServiceProvider.GetRequiredService<IOrganizerMailSettingsRepository>();
            return await settings.TryClaimNewMailNotificationAsync(_organizer.OrganizerId!.Value, DateTime.UtcNow, InboxNotificationService.MinInterval);
        }));

        Assert.That(results.Count(won => won), Is.EqualTo(1));
        Assert.That(await _factory.WithDbAsync(db => db.OrganizerMailSettings.CountAsync(s => s.OrganizerId == _organizer.OrganizerId)), Is.EqualTo(1));
    }

    [Test]
    public async Task TheFirstSaveOfTheSettings_ThatMeetsTheRowTheClaimCreated_IsRefusedByTheIndexAndForgotten_NotAnException()
    {
        // The race behind a 500 (E3a review): the service reads no row, the claim of the notification inserts one, the service inserts its own.
        await ForgetNotificationsAsync(dropTheRow: true);
        var organizerId = _organizer.OrganizerId!.Value;
        using var scope = _factory.Services.CreateScope();
        var settings = scope.ServiceProvider.GetRequiredService<IOrganizerMailSettingsRepository>();
        Assert.That(await settings.TryClaimNewMailNotificationAsync(organizerId, DateTime.UtcNow, InboxNotificationService.MinInterval), Is.True);
        var mine = new OrganizerMailSettings { Id = Guid.NewGuid(), OrganizerId = organizerId, ReplyMode = MailReplyMode.OwnMailbox, UpdatedAt = DateTime.UtcNow };

        var added = await settings.TryAddAsync(mine);

        Assert.That(added, Is.False);
        Assert.That(async () => await settings.SaveChangesAsync(), Throws.Nothing, "nothing is left in the context to be inserted by a later save");
        var rows = await _factory.WithDbAsync(db => db.OrganizerMailSettings.AsNoTracking().Where(s => s.OrganizerId == organizerId).ToListAsync());
        Assert.Multiple(() =>
        {
            Assert.That(rows, Has.Count.EqualTo(1));
            Assert.That(rows[0].Id, Is.Not.EqualTo(mine.Id), "the row of the claim is the one that stays");
            Assert.That(rows[0].LastNewMailNotifiedAt, Is.Not.Null);
        });

        // Without a row it is added.
        await ForgetNotificationsAsync(dropTheRow: true);
        Assert.That(await settings.TryAddAsync(new OrganizerMailSettings { Id = Guid.NewGuid(), OrganizerId = organizerId, UpdatedAt = DateTime.UtcNow }), Is.True);
        Assert.That(await _factory.WithDbAsync(db => db.OrganizerMailSettings.CountAsync(s => s.OrganizerId == organizerId)), Is.EqualTo(1));
    }

    [Test]
    public async Task TheSwitchInTheMailSettings_StopsTheNotifications_AndSwitchingItOnStartsThemAgain()
    {
        await ForgetNotificationsAsync();
        var before = (await NotificationsAsync()).Count;
        var settingsUrl = $"/api/organizers/{_organizer.OrganizerId}/mail-settings";
        var current = (await _organizer.Client.GetFromJsonAsync<MailSettingsResponse>(settingsUrl))!;
        Assert.That(current.NotifyOnNewMail, Is.True, "on by default");

        using var off = await _organizer.Client.PutAsJsonAsync(settingsUrl, new UpdateMailSettingsRequest
        {
            ReplyMode = current.ReplyMode, Security = current.Security, NotifyOnNewMail = false
        });
        Assert.That(off.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That((await off.Content.ReadFromJsonAsync<MailSettingsResponse>())!.NotifyOnNewMail, Is.False);
        await DeliverAsync();
        Assert.That(await NotificationsAsync(), Has.Count.EqualTo(before));

        // A form that does not know the switch (NotifyOnNewMail missing) keeps what is stored.
        using var untouched = await _organizer.Client.PutAsJsonAsync(settingsUrl, new UpdateMailSettingsRequest
        {
            ReplyMode = current.ReplyMode, Security = current.Security
        });
        Assert.That((await untouched.Content.ReadFromJsonAsync<MailSettingsResponse>())!.NotifyOnNewMail, Is.False);

        using var on = await _organizer.Client.PutAsJsonAsync(settingsUrl, new UpdateMailSettingsRequest
        {
            ReplyMode = current.ReplyMode, Security = current.Security, NotifyOnNewMail = true
        });
        Assert.That((await on.Content.ReadFromJsonAsync<MailSettingsResponse>())!.NotifyOnNewMail, Is.True);
        await DeliverAsync();
        Assert.That(await NotificationsAsync(), Has.Count.EqualTo(before + 1));
    }

    [Test]
    public async Task AnAutomaticMessage_IsInTheMailbox_ButNobodyIsNotifiedAboutIt()
    {
        await ForgetNotificationsAsync();
        var before = (await NotificationsAsync()).Count;

        var email = await DeliverAsync(configure: m => m.Headers.Add("Auto-Submitted", "auto-replied"));

        Assert.That(email.IsAutomatic, Is.True);
        Assert.That(await NotificationsAsync(), Has.Count.EqualTo(before));
        var row = await _factory.WithDbAsync(db => db.OrganizerMailSettings.AsNoTracking().SingleOrDefaultAsync(s => s.OrganizerId == _organizer.OrganizerId));
        Assert.That(row?.LastNewMailNotifiedAt, Is.Null, "the automatic message did not use the interval up");
    }

    [Test]
    public async Task ANotificationThatBreaks_DoesNotTakeTheMessageBack()
    {
        await ForgetNotificationsAsync();
        _notifierFails = true;
        try
        {
            var email = await DeliverAsync();

            var message = await _factory.WithDbAsync(db => db.InboundMessages.AsNoTracking().SingleAsync(m => m.Id == email.InboundMessageId));
            Assert.That(message.Status, Is.EqualTo(InboundMessageStatus.Processed));
        }
        finally
        {
            _notifierFails = false;
        }
    }

    [Test]
    public async Task ADuplicateAndADroppedMessage_NotifyNobody()
    {
        await ForgetNotificationsAsync();
        var before = (await NotificationsAsync()).Count;
        var subject = $"Doklad {Guid.NewGuid():N}";
        var raw = RawMessage(_parent.Email, OwnMailbox, subject, "<p>Dobrý den</p>");
        for (var copy = 0; copy < 2; copy++)
        {
            await _factory.StoreInboundAsync(_organizer.OrganizerId!.Value, raw);
        }

        await DrainAsync();

        Assert.That(await NotificationsAsync(), Has.Count.EqualTo(before + 1), "the second copy is a duplicate");
        var loop = RawMessage(_parent.Email, OwnMailbox, $"Smyčka {Guid.NewGuid():N}", "<p>x</p>", configure: m => m.Headers.Add("X-Tabormat-Loop", "1"));
        await _factory.StoreInboundAsync(_organizer.OrganizerId!.Value, loop);

        await ForgetNotificationsAsync();
        await DrainAsync();
        Assert.That(await NotificationsAsync(), Has.Count.EqualTo(before + 1), "our own mail coming back is dropped, not announced");
    }
}
