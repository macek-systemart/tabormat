using Microsoft.EntityFrameworkCore;
using Moq;
using Tabormat.Application.Authorization;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Application.Services;
using Tabormat.Domain.Entities;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;
using Tabormat.Tests.TestDoubles;

using CampApplication = Tabormat.Domain.Entities.Application;

namespace Tabormat.Tests.Application;

/// <summary>
/// The answer to an e-mail of the mailbox (D-098): where it goes, what it leaves with (the Reply-To of the organizer, the thread headers), what it leaves
/// in the history of e-mails of the application, and what is not answered at all.
/// </summary>
[TestFixture]
public class InboxReplyServiceTests
{
    private const string ParentEmail = "rodic@example.test";

    private InboxFixture _f = null!;
    private InboxReplyService _service = null!;

    [SetUp]
    public async Task SetUp()
    {
        _f = new InboxFixture();
        await _f.InitializeAsync();
        _service = _f.CreateReplyService();
    }

    [TearDown]
    public void TearDown() => _f.Dispose();

    private Task<(InboxReplyResponse? Response, string? Error, int StatusCode)> ReplyAsync(
        Guid emailId, string body = "Dobrý den, děkujeme za zprávu.", List<EmailAttachment>? attachments = null,
        Guid? userId = null, bool isAdmin = false, Guid? organizerId = null, InboxReplyService? service = null) =>
        (service ?? _service).ReplyAsync(
            organizerId ?? _f.OrganizerId, userId ?? _f.OwnerUserId, isAdmin, emailId, new InboxReplyRequest { Body = body }, attachments);

    private async Task<(Guid EmailId, CampApplication Application)> AssignedEmailAsync(Action<InboundEmail>? configure = null)
    {
        var application = await _f.AddApplicationAsync(ParentEmail);
        var email = await _f.AddEmailAsync(e =>
        {
            e.FromAddress = ParentEmail;
            e.ApplicationId = application.Id;
            e.CampId = _f.CampId;
            e.AssignmentSource = InboundAssignmentSource.Thread;
            configure?.Invoke(e);
        });
        return (email.Id, application);
    }

    // ---------- where it goes and what it leaves with ----------

    [Test]
    public async Task Reply_ToAnAssignedEmail_GoesToTheSender_WithTheContactEmailOfTheOrganizerAsReplyTo()
    {
        var (emailId, _) = await AssignedEmailAsync(e => e.FromName = "Jana Nováková");

        var (response, error, status) = await ReplyAsync(emailId);

        Assert.Multiple(() =>
        {
            Assert.That(error, Is.Null);
            Assert.That(status, Is.EqualTo(202));
            Assert.That(response!.LoggedToApplication, Is.True);
            Assert.That(response.Recipient, Is.EqualTo(ParentEmail));
        });
        var message = _f.Queued.Single();
        Assert.Multiple(() =>
        {
            Assert.That(response!.MessageId, Is.EqualTo(message.MessageId));
            Assert.That(message.To, Is.EqualTo(ParentEmail));
            Assert.That(message.ToName, Is.EqualTo("Jana Nováková"));
            Assert.That(message.Subject, Is.EqualTo("Re: Dotaz k táboru"));
            Assert.That(message.ReplyTo, Is.EqualTo("info@orlici.example"));
            Assert.That(message.ReplyToName, Is.EqualTo("Orlíci Jihlava z. s."));
            Assert.That(message.OrganizerId, Is.EqualTo(_f.OrganizerId));
            Assert.That(message.TemplateCode, Is.EqualTo(InboxReplyService.TemplateCode));
            Assert.That(message.CorrelationId, Is.EqualTo(emailId));
            Assert.That(message.Transport, Is.Null);
            Assert.That(message.Headers, Is.Null.Or.Empty, "a person's answer is not an automatic message");
        });
    }

    // ---------- the answer is tied to the application only for its family ----------

    [Test]
    public async Task Reply_ToAForgedParentWithTheReplyToOfAStranger_IsNotTiedToTheApplication_AndLeavesNoHistoryLine()
    {
        // The sender of a message chooses its Reply-To: a stranger who got the answer tied to the application would have every message that answers it assigned to the application.
        var (emailId, _) = await AssignedEmailAsync(e => e.ReplyTo = "Útočník <utocnik@example.test>");

        var (response, error, status) = await ReplyAsync(emailId);

        Assert.Multiple(() =>
        {
            Assert.That(error, Is.Null);
            Assert.That(status, Is.EqualTo(202));
            Assert.That(response!.Recipient, Is.EqualTo("utocnik@example.test"));
            Assert.That(response.LoggedToApplication, Is.False);
        });
        var message = _f.Queued.Single();
        Assert.Multiple(() =>
        {
            Assert.That(message.To, Is.EqualTo("utocnik@example.test"));
            Assert.That(message.ReplyTo, Is.EqualTo("info@orlici.example"), "the reply-to of the organizer, as for a message without an application");
        });
        Assert.That(await _f.Db.Context.ApplicationEmailLogs.AnyAsync(), Is.False, "the stranger's replies are not tied to the application by the thread either");
    }

    [Test]
    public async Task Reply_ToAMessageAssignedByHandFromAStranger_IsNotTiedToTheApplicationEither()
    {
        var application = await _f.AddApplicationAsync(ParentEmail);
        var email = await _f.AddEmailAsync(e =>
        {
            e.FromAddress = "kamaradka@example.test";
            e.ApplicationId = application.Id;
            e.CampId = _f.CampId;
            e.AssignmentSource = InboundAssignmentSource.Manual;
        });

        var (response, _, status) = await ReplyAsync(email.Id);

        Assert.That(status, Is.EqualTo(202));
        Assert.That(response!.LoggedToApplication, Is.False);
        Assert.That(_f.Queued.Single().ReplyTo, Is.EqualTo("info@orlici.example"));
    }

    // D-121: the answer is tied to an application only when it goes to the e-mail of the parent's account. The address of a guardian is a text the parent wrote and nobody verified (the second guardian's one is
    // free), so a parent who names there the address of another family would have the answer tied to his application: every message of that family that answers it is assigned to him.
    [TestCase("Marie <Marie@Example.test>", TestName = "the_guardian_of_the_application")]
    [TestCase("PETR@example.test", TestName = "the_second_guardian_of_the_application")]
    public async Task Reply_ToTheAddressOfAGuardian_IsNotTiedToTheApplication_AndLeavesNoHistoryLine(string replyTo)
    {
        var application = await _f.AddApplicationAsync(
            ParentEmail, guardianEmail: "marie@example.test", secondGuardianEmail: "petr@example.test");
        var email = await _f.AddEmailAsync(e =>
        {
            e.FromAddress = ParentEmail;
            e.ReplyTo = replyTo;
            e.ApplicationId = application.Id;
            e.CampId = _f.CampId;
            e.AssignmentSource = InboundAssignmentSource.Thread;
        });

        var (response, _, status) = await ReplyAsync(email.Id);

        Assert.That(status, Is.EqualTo(202));
        Assert.That(response!.LoggedToApplication, Is.False);
        Assert.That(_f.Queued.Single().ReplyTo, Is.EqualTo("info@orlici.example"));
        Assert.That(await _f.Db.Context.ApplicationEmailLogs.CountAsync(), Is.Zero);
    }

    [Test]
    public async Task Reply_ToTheParentInAnotherCase_IsStillTiedToTheApplication()
    {
        var application = await _f.AddApplicationAsync(
            ParentEmail, guardianEmail: "marie@example.test", secondGuardianEmail: "petr@example.test");
        var parent = await _f.AddEmailAsync(e =>
        {
            e.FromAddress = "kdokoli@example.test";
            e.ReplyTo = "Rodic@Example.test";
            e.ApplicationId = application.Id;
            e.CampId = _f.CampId;
        });

        var (response, _, status) = await ReplyAsync(parent.Id);

        Assert.That(status, Is.EqualTo(202));
        Assert.That(response!.LoggedToApplication, Is.True);
        Assert.That(await _f.Db.Context.ApplicationEmailLogs.CountAsync(), Is.EqualTo(1));
    }

    [Test]
    public async Task Reply_ToAnEmailOfACampOnly_RepliesToTheContactEmail_AndLeavesNoHistoryLine()
    {
        var email = await _f.AddEmailAsync(e => { e.CampId = _f.CampId; e.AssignmentSource = InboundAssignmentSource.None; });

        var (response, _, status) = await ReplyAsync(email.Id);

        Assert.That(status, Is.EqualTo(202));
        Assert.That(response!.LoggedToApplication, Is.False);
        Assert.That(_f.Queued.Single().ReplyTo, Is.EqualTo("info@orlici.example"));
        Assert.That(await _f.Db.Context.ApplicationEmailLogs.AnyAsync(), Is.False);
    }

    [Test]
    public async Task Reply_ToAnUnassignedEmail_RepliesToTheContactEmailOfTheOrganizer()
    {
        var email = await _f.AddEmailAsync();

        var (_, _, status) = await ReplyAsync(email.Id);

        Assert.That(status, Is.EqualTo(202));
        var message = _f.Queued.Single();
        Assert.Multiple(() =>
        {
            Assert.That(message.ReplyTo, Is.EqualTo("info@orlici.example"));
            Assert.That(message.ReplyToName, Is.EqualTo("Orlíci Jihlava z. s."));
        });
    }

    // D-097: an organizer who chose the own mailbox for the replies has them go to the sender address of the own SMTP server, whether the e-mail is about a camp or not.
    [TestCase(false)]
    [TestCase(true)]
    public async Task Reply_WithTheRepliesToTheOwnMailbox_GoesToTheSenderAddressOfTheOwnServer(bool assigned)
    {
        var settings = new Mock<IOrganizerMailSettingsRepository>();
        settings.Setup(r => r.GetReadOnlyByOrganizerIdAsync(_f.OrganizerId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new OrganizerMailSettings { OrganizerId = _f.OrganizerId, ReplyMode = MailReplyMode.OwnMailbox, OwnFromEmail = "tabor@orlici.example" });
        var service = _f.CreateReplyService(new OrganizerMailIdentityService(settings.Object));
        var email = assigned ? (await AssignedEmailAsync()).EmailId : (await _f.AddEmailAsync()).Id;

        var (_, _, status) = await ReplyAsync(email, service: service);

        Assert.That(status, Is.EqualTo(202));
        Assert.That(_f.Queued.Single().ReplyTo, Is.EqualTo("tabor@orlici.example"));
    }

    [Test]
    public async Task Reply_CarriesTheOrganizer_WhoseOwnServerTheDispatcherUses()
    {
        var organizerId = Guid.NewGuid();
        var identity = new Mock<IOrganizerMailIdentityService>();
        identity.Setup(i => i.GetForOrganizerAsync(It.IsAny<Tabormat.Domain.Entities.Organizer>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new OrganizerMailIdentity("tabor@orlici.example", "Orlíci") { OrganizerId = organizerId });
        var email = await _f.AddEmailAsync();

        await ReplyAsync(email.Id, service: _f.CreateReplyService(identity.Object));

        var message = _f.Queued.Single();
        Assert.Multiple(() =>
        {
            Assert.That(message.OrganizerId, Is.EqualTo(organizerId));
            Assert.That(message.Transport, Is.Null, "the server is chosen when the e-mail is sent, nothing of it is stored");
            Assert.That(message.ReplyTo, Is.EqualTo("tabor@orlici.example"));
        });
    }

    [Test]
    public async Task Reply_GoesToTheReplyToOfTheEmail_AndNamesTheRecipientByAddress_WhenItIsNotTheSender()
    {
        var email = await _f.AddEmailAsync(e => e.ReplyTo = "Marie Nováková <marie@example.test>");

        await ReplyAsync(email.Id);

        var message = _f.Queued.Single();
        Assert.Multiple(() =>
        {
            Assert.That(message.To, Is.EqualTo("marie@example.test"));
            Assert.That(message.ToName, Is.EqualTo("marie@example.test"), "the name of the sender is not the name of another address");
        });
    }

    [Test]
    public async Task Reply_ToAnEmailWithoutAnyUsableAddress_IsRefused()
    {
        var email = await _f.AddEmailAsync(e => { e.FromAddress = "neni adresa"; e.ReplyTo = null; });

        var (response, error, status) = await ReplyAsync(email.Id);

        Assert.Multiple(() =>
        {
            Assert.That(response, Is.Null);
            Assert.That(status, Is.EqualTo(400));
            Assert.That(error, Is.EqualTo(InboxReplyService.NoReplyAddressError));
            Assert.That(_f.Queued, Is.Empty);
        });
    }

    // ---------- the thread ----------

    [Test]
    public async Task Reply_PointsToTheEmailAnswered_InReplyToAndReferences()
    {
        var email = await _f.AddEmailAsync(e =>
        {
            e.MessageIdHeader = "tri@parent.example";
            e.InReplyTo = "dva@parent.example";
            e.References = "jedna@parent.example dva@parent.example";
        });

        await ReplyAsync(email.Id);

        var message = _f.Queued.Single();
        Assert.Multiple(() =>
        {
            Assert.That(message.InReplyTo, Is.EqualTo("tri@parent.example"));
            Assert.That(message.References, Is.EqualTo(new[] { "jedna@parent.example", "dva@parent.example", "tri@parent.example" }));
        });
    }

    [Test]
    public async Task Reply_KeepsTheNewestReferencesOfALongThread()
    {
        var chain = Enumerable.Range(1, 15).Select(i => $"zprava{i}@parent.example").ToList();
        var email = await _f.AddEmailAsync(e => { e.MessageIdHeader = "nova@parent.example"; e.References = string.Join(' ', chain); });

        await ReplyAsync(email.Id);

        var references = _f.Queued.Single().References!;
        Assert.Multiple(() =>
        {
            Assert.That(references, Has.Count.EqualTo(InboxReplyService.MaxReferences));
            Assert.That(references[^1], Is.EqualTo("nova@parent.example"));
            Assert.That(references[0], Is.EqualTo("zprava7@parent.example"));
        });
    }

    // The Message-ID of an e-mail that another message of the mailbox shares is not kept (D-096): there is nothing to point to, and the
    // reply must not claim an answer to an identifier of somebody else.
    [Test]
    public async Task Reply_ToAnEmailWhoseMessageIdWasNotKept_HasNoInReplyTo_ButKeepsItsReferences()
    {
        var email = await _f.AddEmailAsync(e => { e.MessageIdHeader = null; e.References = "jedna@parent.example"; });

        var (_, _, status) = await ReplyAsync(email.Id);

        Assert.That(status, Is.EqualTo(202));
        var message = _f.Queued.Single();
        Assert.Multiple(() =>
        {
            Assert.That(message.InReplyTo, Is.Null);
            Assert.That(message.References, Is.EqualTo(new[] { "jedna@parent.example" }));
        });
    }

    [Test]
    public async Task Reply_ToAnEmailWithoutAnyIdentifier_HasNoThreadHeaders()
    {
        var email = await _f.AddEmailAsync(e => { e.MessageIdHeader = null; e.References = string.Empty; });

        await ReplyAsync(email.Id);

        var message = _f.Queued.Single();
        Assert.Multiple(() =>
        {
            Assert.That(message.InReplyTo, Is.Null);
            Assert.That(message.References, Is.Empty);
        });
    }

    [TestCase("Dotaz k táboru", "Re: Dotaz k táboru")]
    [TestCase("Re: Dotaz k táboru", "Re: Dotaz k táboru")]
    [TestCase("RE: Dotaz", "RE: Dotaz")]
    [TestCase("Odp: Dotaz", "Odp: Dotaz")]
    [TestCase("  Dotaz  ", "Re: Dotaz")]
    [TestCase("", "Re: (bez předmětu)")]
    [TestCase(null, "Re: (bez předmětu)")]
    [TestCase("Reakce", "Re: Reakce")]
    [TestCase("Dotaz\r\nBcc: obet@example.test", "Re: Dotaz  Bcc: obet@example.test")]
    public void Subject_IsPrefixedOnce(string? original, string expected) =>
        Assert.That(InboxReplyService.ReplySubject(original), Is.EqualTo(expected));

    [Test]
    public void Subject_IsCutToTheLimit() =>
        Assert.That(InboxReplyService.ReplySubject(new string('x', 500)), Has.Length.EqualTo(InboxReplyService.MaxSubjectLength));

    // ---------- the history of e-mails of the application ----------

    [Test]
    public async Task Reply_ToAnAssignedEmail_IsALineOfTheHistoryOfTheApplication_ThatTheParentsAnswerIsMatchedBy()
    {
        var (emailId, application) = await AssignedEmailAsync();

        var (response, _, _) = await ReplyAsync(emailId);

        var log = await _f.Db.Context.ApplicationEmailLogs.SingleAsync();
        Assert.Multiple(() =>
        {
            Assert.That(log.ApplicationId, Is.EqualTo(application.Id));
            Assert.That(log.EmailType, Is.EqualTo(ApplicationEmailType.Custom));
            Assert.That(log.Subject, Is.EqualTo("Re: Dotaz k táboru"));
            Assert.That(log.BodyPreview, Is.EqualTo("Re: Dotaz k táboru"));
            Assert.That(log.BodyText, Is.EqualTo("Dobrý den, děkujeme za zprávu."), "the history holds what the parent got");
            Assert.That(log.ThreadKey, Is.EqualTo(emailId), "the answer is in the thread of the message it answers, not in one of its own");
            Assert.That(log.SentByUserId, Is.EqualTo(_f.OwnerUserId));
            Assert.That(log.TemplateCode, Is.EqualTo(InboxReplyService.TemplateCode));
            Assert.That(log.EmailMessageId, Is.EqualTo(response!.MessageId), "the Message-Id of the answer is derived from it (D-090)");
            Assert.That(log.SentAt, Is.EqualTo(InboxFixture.Now));
        });
    }

    [Test]
    public async Task Reply_WithFiles_LeavesTheirNamesInTheHistory()
    {
        var (emailId, _) = await AssignedEmailAsync();

        await ReplyAsync(emailId, attachments: [new() { FileName = "plán.pdf", Base64Content = "AAAA" }, new() { FileName = "ce\nník.xlsx", Base64Content = "AAAA" }]);

        var log = await _f.Db.Context.ApplicationEmailLogs.SingleAsync();
        Assert.That(log.AttachmentNames!.Split(ApplicationEmailLog.AttachmentNameSeparator), Is.EqualTo(new[] { "plán.pdf", "ce ník.xlsx" }));
    }

    [Test]
    public async Task Reply_TheOutboxDoesNotTake_IsRefused_AndLeavesNoHistoryLine()
    {
        var (emailId, _) = await AssignedEmailAsync();
        _f.OutboxAccepts = false;

        var (response, error, status) = await ReplyAsync(emailId);

        Assert.Multiple(() =>
        {
            Assert.That(response, Is.Null);
            Assert.That(status, Is.EqualTo(400));
            Assert.That(error, Is.EqualTo(InboxReplyService.NotQueuedError));
        });
        Assert.That(await _f.Db.Context.ApplicationEmailLogs.AnyAsync(), Is.False);
    }

    // ---------- the text and the attachments ----------

    [Test]
    public async Task TheText_IsEscaped_AndLineBreaksBecomeBreaks()
    {
        var email = await _f.AddEmailAsync();

        await ReplyAsync(email.Id, body: "  <b>Dobrý</b> den & děkuji\r\nDruhý řádek  ");

        Assert.That(_f.Queued.Single().Body, Is.EqualTo("&lt;b&gt;Dobrý&lt;/b&gt; den &amp; děkuji<br>\nDruhý řádek"));
    }

    // D-107: an answer from the mailbox carries the signature of the organizer, with the block of the event the thread belongs to.
    [Test]
    public async Task TheAnswer_EndsWithTheSignatureOfTheOrganizer_AfterABlankLine()
    {
        var signatures = new Mock<IEmailSignatureService>();
        signatures.Setup(s => s.RenderAsync(It.IsAny<Organizer>(), It.IsAny<Camp?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new EmailSignature("<div>PODPIS</div>"));
        var (emailId, _) = await AssignedEmailAsync();

        await ReplyAsync(emailId, body: "Dobrý den", service: _f.CreateReplyService(signatures: signatures.Object));

        Assert.That(_f.Queued.Single().Body, Is.EqualTo("Dobrý den<br>\n<br>\n<div>PODPIS</div>"));
        signatures.Verify(s => s.RenderAsync(
            It.Is<Organizer>(o => o.Id == _f.OrganizerId), It.Is<Camp?>(c => c != null && c.Id == _f.CampId), It.IsAny<CancellationToken>()), Times.Once,
            "the block of the event is the one the thread is assigned to");
    }

    [Test]
    public async Task TheAnswer_ToAnEmailWithoutACamp_GetsTheSignatureWithoutABlockOfTheEvent()
    {
        var signatures = new Mock<IEmailSignatureService>();
        signatures.Setup(s => s.RenderAsync(It.IsAny<Organizer>(), It.IsAny<Camp?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new EmailSignature("<div>PODPIS</div>"));
        var email = await _f.AddEmailAsync();

        await ReplyAsync(email.Id, service: _f.CreateReplyService(signatures: signatures.Object));

        Assert.That(_f.Queued.Single().Body, Does.EndWith("<div>PODPIS</div>"));
        signatures.Verify(s => s.RenderAsync(It.IsAny<Organizer>(), It.Is<Camp?>(c => c == null), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task TheAnswer_WithoutASignature_IsJustTheText()
    {
        var email = await _f.AddEmailAsync();

        await ReplyAsync(email.Id, body: "Dobrý den", service: _f.CreateReplyService(signatures: EmailSignatureDefaults.None()));

        Assert.That(_f.Queued.Single().Body, Is.EqualTo("Dobrý den"));
    }

    [Test]
    public async Task TheMailbox_KeepsOnlyWhatTheOrganizerWrote_NotTheSignature()
    {
        var signatures = new Mock<IEmailSignatureService>();
        signatures.Setup(s => s.RenderAsync(It.IsAny<Organizer>(), It.IsAny<Camp?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new EmailSignature("<div>PODPIS</div>"));
        var email = await _f.AddEmailAsync();

        await ReplyAsync(email.Id, body: "Dobrý den", service: _f.CreateReplyService(signatures: signatures.Object));

        var stored = await _f.Db.Context.InboundEmailReplies.SingleAsync();
        Assert.That(stored.Body, Is.EqualTo("Dobrý den"));
    }

    [TestCase("")]
    [TestCase("   \r\n ")]
    public async Task AnEmptyText_IsRefused(string body)
    {
        var email = await _f.AddEmailAsync();

        var (_, error, status) = await ReplyAsync(email.Id, body);

        Assert.Multiple(() =>
        {
            Assert.That(status, Is.EqualTo(400));
            Assert.That(error, Is.EqualTo(InboxReplyService.EmptyTextError));
            Assert.That(_f.Queued, Is.Empty);
        });
    }

    [Test]
    public async Task TheAttachments_GoWithTheAnswer()
    {
        var email = await _f.AddEmailAsync();
        var attachment = new EmailAttachment { FileName = "informace.pdf", ContentType = "application/pdf", Base64Content = Convert.ToBase64String("%PDF-1.4"u8.ToArray()) };

        await ReplyAsync(email.Id, attachments: [attachment]);

        Assert.That(_f.Queued.Single().Attachments, Is.EqualTo(new[] { attachment }));
    }

    // ---------- what the mailbox keeps of the answer (B-282) ----------

    [Test]
    public async Task Reply_IsKeptWithTheEmail_AsTheOrganizerWroteItAndToWhomItWent()
    {
        var (emailId, _) = await AssignedEmailAsync(e => e.Subject = "Dotaz k táboru");

        await ReplyAsync(emailId, body: "  Dobrý den,\r\nděkujeme <b>za</b> zprávu.  ");

        var stored = await _f.Db.Context.InboundEmailReplies.Include(r => r.Attachments).SingleAsync();
        Assert.Multiple(() =>
        {
            Assert.That(stored.InboundEmailId, Is.EqualTo(emailId));
            Assert.That(stored.Recipient, Is.EqualTo(ParentEmail));
            Assert.That(stored.Subject, Is.EqualTo("Re: Dotaz k táboru"));
            Assert.That(stored.Body, Is.EqualTo("Dobrý den,\nděkujeme <b>za</b> zprávu."), "the text, trimmed, with plain line breaks, not the HTML the e-mail carries");
            Assert.That(stored.SentByUserId, Is.EqualTo(_f.OwnerUserId));
            Assert.That(stored.SentAt, Is.EqualTo(InboxFixture.Now));
            Assert.That(stored.EmailMessageId, Is.EqualTo(_f.Queued.Single().MessageId), "the delivery reports of the worker find it by this");
            Assert.That(stored.DeliveryStatus, Is.EqualTo(EmailDeliveryStatus.Queued));
            Assert.That(stored.Attachments, Is.Empty);
        });
    }

    [Test]
    public async Task Reply_ToAnUnassignedEmail_IsKeptToo_ThoughItLeavesNoHistoryLine()
    {
        var email = await _f.AddEmailAsync();

        await ReplyAsync(email.Id);

        await Assert.MultipleAsync(async () =>
        {
            Assert.That(await _f.Db.Context.InboundEmailReplies.CountAsync(), Is.EqualTo(1));
            Assert.That(await _f.Db.Context.ApplicationEmailLogs.CountAsync(), Is.Zero);
        });
    }

    [Test]
    public async Task Reply_KeepsTheNamesAndSizesOfTheAttachments_NotTheFiles()
    {
        var email = await _f.AddEmailAsync();
        List<EmailAttachment> attachments =
        [
            new() { FileName = "informace.pdf", ContentType = "application/pdf", Base64Content = Convert.ToBase64String(new byte[1000]) },
            new() { FileName = "plán\r\n.png", ContentType = "image/png", Base64Content = Convert.ToBase64String(new byte[] { 1 }) },
            new() { FileName = new string('x', 400), ContentType = "image/png", Base64Content = string.Empty }
        ];

        await ReplyAsync(email.Id, attachments: attachments);

        var kept = (await _f.Db.Context.InboundEmailReplyAttachments.ToListAsync()).OrderBy(a => a.Size).ToList();
        Assert.Multiple(() =>
        {
            Assert.That(kept.Select(a => a.Size), Is.EqualTo(new long[] { 0, 1, 1000 }));
            Assert.That(kept.Select(a => a.FileName), Does.Contain("informace.pdf").And.Contain("plán  .png"));
            Assert.That(kept.Max(a => a.FileName.Length), Is.EqualTo(InboxReplyService.MaxStoredFileNameLength), "the name fits the column");
            Assert.That(kept.Select(a => a.FileName), Has.None.Contain("\n"));
        });
    }

    [TestCase("", 0)]
    [TestCase("QQ==", 1)]
    [TestCase("QUI=", 2)]
    [TestCase("QUJD", 3)]
    [TestCase("QUJDRA==", 4)]
    public void DecodedSize_IsWhatTheBase64TextStandsFor(string base64, long expected)
    {
        Assert.That(InboxReplyService.DecodedSize(base64), Is.EqualTo(expected));
        Assert.That(Convert.FromBase64String(base64), Has.Length.EqualTo(expected));
    }

    [Test]
    public async Task Reply_TheOutboxDoesNotTake_IsNotKept()
    {
        var email = await _f.AddEmailAsync();
        _f.OutboxAccepts = false;

        await ReplyAsync(email.Id);

        Assert.That(await _f.Db.Context.InboundEmailReplies.AnyAsync(), Is.False);
    }

    [Test]
    public async Task Reply_ThatIsRefused_IsNotKept()
    {
        var email = await _f.AddEmailAsync();
        var automatic = await _f.AddEmailAsync(e => e.IsAutomatic = true);

        await ReplyAsync(email.Id, body: "  ");
        await ReplyAsync(automatic.Id);
        await ReplyAsync(email.Id, isAdmin: true, userId: Guid.NewGuid());

        Assert.That(await _f.Db.Context.InboundEmailReplies.AnyAsync(), Is.False);
    }

    // ---------- what is not answered, and who may ----------

    [Test]
    public async Task AnAutomaticMessage_IsNotAnswered()
    {
        var email = await _f.AddEmailAsync(e => e.IsAutomatic = true);

        var (response, error, status) = await ReplyAsync(email.Id);

        Assert.Multiple(() =>
        {
            Assert.That(response, Is.Null);
            Assert.That(status, Is.EqualTo(400));
            Assert.That(error, Is.EqualTo(InboxReplyService.AutomaticMessageError));
            Assert.That(_f.Queued, Is.Empty);
        });
    }

    [Test]
    public async Task TheAdmin_IsRefusedBeforeAnythingIsRead()
    {
        var email = await _f.AddEmailAsync();

        var (response, error, status) = await ReplyAsync(email.Id, userId: Guid.NewGuid(), isAdmin: true);

        Assert.Multiple(() =>
        {
            Assert.That(response, Is.Null);
            Assert.That(status, Is.EqualTo(403));
            Assert.That(error, Is.EqualTo(ResourceAccess.MailboxAdminDenied));
            Assert.That(_f.Queued, Is.Empty);
        });
    }

    [Test]
    public async Task AnotherOrganizer_CannotAnswerInTheMailbox()
    {
        var email = await _f.AddEmailAsync();
        var (foreign, _) = await _f.AddForeignOrganizerAsync();

        var (_, _, status) = await ReplyAsync(email.Id, userId: foreign.UserId);

        Assert.That(status, Is.EqualTo(403));
        Assert.That(_f.Queued, Is.Empty);
    }

    [Test]
    public async Task AnEmailOfAnotherMailbox_IsNotFound_UnderTheOwnOrganizer()
    {
        var (foreign, _) = await _f.AddForeignOrganizerAsync();
        var foreignEmail = await _f.AddEmailAsync(organizerId: foreign.Id);

        var (_, error, status) = await ReplyAsync(foreignEmail.Id);

        Assert.Multiple(() =>
        {
            Assert.That(status, Is.EqualTo(404));
            Assert.That(error, Is.EqualTo(InboxService.MessageNotFound));
            Assert.That(_f.Queued, Is.Empty);
        });
    }

    [Test]
    public async Task AnUnknownOrganizer_IsNotFound()
    {
        var email = await _f.AddEmailAsync();

        var (_, _, status) = await ReplyAsync(email.Id, organizerId: Guid.NewGuid());

        Assert.That(status, Is.EqualTo(404));
    }

    [Test]
    public async Task TheSameEmail_AnsweredByTheOrganizerHimself_GoesOutWhateverTheSenderLooksLike()
    {
        var (emailId, _) = await AssignedEmailAsync(e =>
        {
            e.ReplyTo = "Útočník <utocnik@example.test>";
            e.SenderVerification = SenderVerificationStatus.Failed;
        });

        var (response, error, status) = await ReplyAsync(emailId);

        Assert.Multiple(() =>
        {
            Assert.That(error, Is.Null, "a person at the keyboard decides for himself");
            Assert.That(status, Is.EqualTo(202));
            Assert.That(response!.Recipient, Is.EqualTo("utocnik@example.test"));
        });
    }
}
