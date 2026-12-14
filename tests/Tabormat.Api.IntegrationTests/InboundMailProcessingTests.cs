using System.Buffers;
using System.Data.Common;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using MimeKit;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Application.Services.InboundMail;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Data;
using Tabormat.Infrastructure.MailProcessing;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests;

/// <summary>
/// The processing of the stored inbound messages (E2c, D-096) against PostgreSQL and the file storage, from a message stored as the download
/// of the organizer's own mailbox stores it (D-100) to the <see cref="InboundEmail"/>: what a delivered message becomes, to whom it is assigned, what is thrown away, and what happens when
/// processing fails, runs twice at once or is interrupted. The background service is not running in this fixture (the processor is
/// called directly, as the other background jobs are); <see cref="InboundMailSignalTests"/> has the one that is.
/// </summary>
public class InboundMailProcessingTests
{
    // The address of the organizer's own mailbox the messages were sent to (the download keeps only the headers) and the domain our Message-Ids carry.
    private const string Mailbox = "tabor@poradatel.example.test";
    private const string SentDomain = "smtp.tabormat.test";
    private const string SystemDomain = "system.tabormat.test";
    private const int MaxAttempts = 3;

    private readonly ScriptedSenderVerifier _verifier = new();
    private readonly HoldTheLookupOfTheHolder _hold = new();

    private string _root = null!;
    private TabormatApiFactory _factory = null!;
    private ApiSession _organizer = null!;
    private ApiSession _other = null!;
    private Guid _campId;
    private Guid _applicationId;
    private Guid _sentMessageId;

    private string Uploads => Path.Combine(_root, "uploads");

    private IInboundMailProcessor Processor => _factory.Services.GetRequiredService<IInboundMailProcessor>();

    [OneTimeSetUp]
    public async Task SetUp()
    {
        _root = InboundMailTestDelivery.NewRoot();
        _factory = new TabormatApiFactory(
            InboundMailTestDelivery.Config(_root, new Dictionary<string, string?>
            {
                ["MailProcessing:MaxAttempts"] = MaxAttempts.ToString(),
                ["MailProcessing:SystemDomains:0"] = SystemDomain,
                ["MailProcessing:MaxParts"] = "50",
            }),
            configureServices: services =>
            {
                services.Replace(ServiceDescriptor.Singleton<ISenderVerifier>(_verifier));
                services.ConfigureDbContext<TabormatDbContext>(options => options.AddInterceptors(_hold));
            });

        // The database is shared by the whole run: what the other fixtures left in the queue (their files are gone with their folders)
        // would otherwise come due again while these tests run and be taken with their messages.
        await _factory.WithDbAsync(db => db.InboundMessages
            .Where(m => m.Status == InboundMessageStatus.Received || m.Status == InboundMessageStatus.Processing)
            .ExecuteUpdateAsync(set => set.SetProperty(m => m.Status, InboundMessageStatus.Failed).SetProperty(m => m.LastError, "TestLeftover")));

        _organizer = await _factory.RegisterReadyOrganizerAsync();
        _other = await _factory.RegisterOrganizerAsync();
        _campId = await _organizer.CreateOpenCampAsync();

        // An application and the e-mail sent about it: its id is what a reply points to.
        var parent = await _factory.RegisterParentAsync();
        _applicationId = await parent.SubmitNewApplicationAsync(_campId);
        var sent = await _factory.EmailQueue.WaitForEmailAsync(parent.Email);
        _sentMessageId = sent.MessageId;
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

    // Every test starts with nothing due in the queue (the database is shared with the other fixtures, whose leftovers are swept
    // here once) and with a verifier that vouches for everybody.
    [SetUp]
    public async Task EmptyQueue()
    {
        _verifier.Handler = null;
        _hold.Disarm();
        await DrainAsync();
    }

    // ---------- helpers ----------

    private static string NewSender() => $"sender-{Guid.NewGuid():N}@sender.example.test";

    private static string NewMessageId() => $"<{Guid.NewGuid():N}@mail.example.test>";

    private string Raw(
        string from, string to, string? messageId, string subject = "Dotaz na tábor",
        Action<BodyBuilder>? body = null, Action<MimeMessage>? headers = null)
    {
        var message = new MimeMessage();
        message.From.Add(MailboxAddress.Parse($"Jana Nováková <{from}>"));
        message.To.Add(MailboxAddress.Parse(to));
        message.Subject = subject;
        message.Date = new DateTimeOffset(2026, 12, 2, 10, 0, 0, TimeSpan.FromHours(1));
        if (messageId is not null)
        {
            message.MessageId = messageId.Trim('<', '>');
        }

        var builder = new BodyBuilder { TextBody = "Dobrý den, ptám se na tábor." };
        body?.Invoke(builder);
        message.Body = builder.ToMessageBody();
        headers?.Invoke(message);

        message.Prepare(EncodingConstraint.SevenBit);
        var options = FormatOptions.Default.Clone();
        options.NewLineFormat = NewLineFormat.Dos;
        using var stream = new MemoryStream();
        message.WriteTo(options, stream);
        return Encoding.UTF8.GetString(stream.ToArray());
    }

    /// <summary>Stores the raw text as downloaded from the mailbox of the organizer (this fixture's one unless given) and returns the stored message.</summary>
    private Task<InboundMessage> DeliverRawAsync(string raw, Guid? organizerId = null) =>
        _factory.StoreInboundAsync(organizerId ?? _organizer.OrganizerId!.Value, raw);

    private Task<InboundMessage> DeliverAsync(
        Guid? organizerId = null, string? messageId = null, Action<BodyBuilder>? body = null, Action<MimeMessage>? headers = null, string? from = null) =>
        DeliverRawAsync(Raw(from ?? NewSender(), Mailbox, messageId ?? NewMessageId(), body: body, headers: headers), organizerId);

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

    private Task<InboundEmail?> EmailOfAsync(Guid messageId) =>
        _factory.WithDbAsync(db => db.InboundEmails.AsNoTracking().Include(e => e.Attachments).SingleOrDefaultAsync(e => e.InboundMessageId == messageId));

    private async Task<InboundEmail> ProcessedAsync(InboundMessage stored)
    {
        await DrainAsync();
        Assert.That((await MessageAsync(stored.Id)).Status, Is.EqualTo(InboundMessageStatus.Processed));
        return (await EmailOfAsync(stored.Id))!;
    }

    private bool RawExists(InboundMessage message) => File.Exists(Path.Combine(Uploads, message.RawPath));

    /// <summary>A queue row of a message written by the test, with what the writer never stores (a size, a path): the file is saved as the writer does.</summary>
    private async Task<InboundMessage> StoreAsync(byte[] raw, Action<InboundMessage>? configure = null, Guid? organizerId = null)
    {
        using var scope = _factory.Services.CreateScope();
        var storage = scope.ServiceProvider.GetRequiredService<IFileStorageService>();
        var path = await storage.SaveRawInboundMailAsync(DateTime.UtcNow, new ReadOnlySequence<byte>(raw));
        var message = new InboundMessage
        {
            Id = Guid.NewGuid(),
            OrganizerId = organizerId ?? _organizer.OrganizerId!.Value,
            Source = InboundMessageSource.Imap,
            Size = raw.Length,
            RawPath = path,
            ReceivedAt = DateTime.UtcNow,
            Status = InboundMessageStatus.Received,
        };
        configure?.Invoke(message);
        var db = scope.ServiceProvider.GetRequiredService<Tabormat.Infrastructure.Data.TabormatDbContext>();
        db.InboundMessages.Add(message);
        await db.SaveChangesAsync();
        return message;
    }

    private Task SetAsync(Guid messageId, Action<InboundMessage> change) =>
        _factory.WithDbAsync(async db =>
        {
            var message = await db.InboundMessages.SingleAsync(m => m.Id == messageId);
            change(message);
            await db.SaveChangesAsync();
        });

    private static byte[] Bytes(string raw) => Encoding.UTF8.GetBytes(raw);

    // ---------- a message becomes an e-mail of the mailbox ----------

    [Test]
    public async Task Message_OverSmtp_BecomesAnInboundEmail_WithItsAttachments()
    {
        var pdf = Encoding.ASCII.GetBytes("%PDF-1.4 a file the parent attached");
        var from = NewSender();
        var messageId = NewMessageId();
        var raw = Raw(from, Mailbox, messageId, subject: "Přihláška na tábor", body: builder =>
        {
            builder.HtmlBody = "<p>Dobrý <b>den</b>, ptám se na tábor.</p>";
            builder.Attachments.Add("Přihláška 2026.pdf", pdf, ContentType.Parse("application/pdf"));
        }, headers: message =>
        {
            message.Cc.Add(MailboxAddress.Parse("kopie@example.test"));
            message.ReplyTo.Add(MailboxAddress.Parse("odpoved@example.test"));
        });
        var stored = await DeliverRawAsync(raw);
        Assert.That(stored.Status, Is.EqualTo(InboundMessageStatus.Received));

        var email = await ProcessedAsync(stored);

        var message = await MessageAsync(stored.Id);
        var rawBytes = await File.ReadAllBytesAsync(Path.Combine(Uploads, stored.RawPath));
        var attachment = email.Attachments.Single();
        Assert.Multiple(() =>
        {
            Assert.That(message.Attempts, Is.EqualTo(1));
            Assert.That(message.LastError, Is.Null);
            Assert.That(message.ProcessedAt, Is.Not.Null);
            Assert.That(email.OrganizerId, Is.EqualTo(_organizer.OrganizerId));
            Assert.That(email.Source, Is.EqualTo(InboundMessageSource.Imap));
            Assert.That(email.MessageIdHeader, Is.EqualTo(messageId.Trim('<', '>')));
            Assert.That(email.FromAddress, Is.EqualTo(from));
            Assert.That(email.FromName, Is.EqualTo("Jana Nováková"));
            Assert.That(email.To, Is.EqualTo(Mailbox));
            Assert.That(email.Cc, Is.EqualTo("kopie@example.test"));
            Assert.That(email.ReplyTo, Is.EqualTo("odpoved@example.test"));
            Assert.That(email.Subject, Is.EqualTo("Přihláška na tábor"));
            Assert.That(email.TextBody.TrimEnd(), Is.EqualTo("Dobrý den, ptám se na tábor."));
            Assert.That(email.HtmlBody, Does.Contain("<b>den</b>"));
            Assert.That(email.SentDate, Is.EqualTo(new DateTime(2026, 12, 2, 9, 0, 0, DateTimeKind.Utc)));
            Assert.That(email.ReceivedAt, Is.EqualTo(stored.ReceivedAt).Within(TimeSpan.FromSeconds(1)));
            Assert.That(email.RawPath, Is.EqualTo(stored.RawPath), "the raw file stays and the e-mail points to it");
            Assert.That(RawExists(stored), Is.True);
            Assert.That(email.Size, Is.EqualTo(stored.Size));
            Assert.That(email.RawSha256, Is.EqualTo(Convert.ToHexString(SHA256.HashData(rawBytes)).ToLowerInvariant()));
            Assert.That(email.IsAutomatic, Is.False);
            Assert.That(email.IsSpam, Is.False);
            Assert.That(email.ReadAt, Is.Null);
            Assert.That(attachment.FileName, Is.EqualTo("Přihláška 2026.pdf"));
            Assert.That(attachment.ContentType, Is.EqualTo("application/pdf"));
            Assert.That(attachment.Size, Is.EqualTo(pdf.Length));
            Assert.That(attachment.IsInline, Is.False);
            Assert.That(email.SenderVerification, Is.EqualTo(SenderVerificationStatus.Verified));
        });

        // A downloaded message has no SMTP envelope (D-100), and the detail of the verification is JSON in a jsonb column.
        Assert.Multiple(() =>
        {
            Assert.That(_verifier.Calls.Single(c => c.MessageId == messageId.Trim('<', '>')).Envelope, Is.Null);
            using var detail = JsonDocument.Parse(email.SenderVerificationDetail!);
            Assert.That(detail.RootElement.GetProperty("Status").GetString(), Is.EqualTo("Verified"));
            Assert.That(detail.RootElement.GetProperty("Dmarc").GetProperty("Status").GetString(), Is.EqualTo("Pass"));
        });
    }

    // What E3 does with a stored e-mail: reads the raw message again and finds the part by the index in the database.
    [Test]
    public async Task ThePartIndexInTheDatabase_FindsTheAttachment_InTheRawMessage()
    {
        var first = Encoding.ASCII.GetBytes("first file content");
        var second = Encoding.ASCII.GetBytes("second file content, a bit longer");
        var from = NewSender();
        var raw = Raw(from, Mailbox, NewMessageId(), body: builder =>
        {
            builder.HtmlBody = "<p>html</p>";
            builder.Attachments.Add("a.txt", first, ContentType.Parse("text/plain"));
            builder.Attachments.Add("b.bin", second, ContentType.Parse("application/octet-stream"));
        });
        var stored = await DeliverRawAsync(raw);
        var email = await ProcessedAsync(stored);

        var message = InboundMailReader.Read(await File.ReadAllBytesAsync(Path.Combine(Uploads, email.RawPath)), new Tabormat.Application.Settings.MailProcessingSettings().Limits);
        var downloaded = new Dictionary<string, byte[]>();
        foreach (var attachment in email.Attachments)
        {
            using var output = new MemoryStream();
            InboundMimeParts.WriteDecodedTo(InboundMimeParts.FindPart(message, attachment.PartIndex)!, output);
            downloaded[attachment.FileName] = output.ToArray();
        }

        Assert.Multiple(() =>
        {
            Assert.That(downloaded.Keys, Is.EquivalentTo(new[] { "a.txt", "b.bin" }));
            Assert.That(downloaded["a.txt"], Is.EqualTo(first));
            Assert.That(downloaded["b.bin"], Is.EqualTo(second));
            Assert.That(email.Attachments.Select(a => a.Size), Is.EquivalentTo(new long[] { first.Length, second.Length }));
        });
    }

    // EF InMemory takes all of this; PostgreSQL refuses a NUL in text and in jsonb and a lone surrogate in UTF-8.
    [Test]
    public async Task TextWithNulAndASurrogate_IsStoredInPostgres()
    {
        var from = NewSender();
        var raw = string.Join("\r\n",
            $"From: x <{from}>",
            $"To: {Mailbox}",
            "Subject: =?UTF-8?Q?a=00b=ED=A0=80c?=",
            $"Message-ID: {NewMessageId()}",
            "MIME-Version: 1.0",
            "Content-Type: multipart/mixed; boundary=\"b1\"",
            "",
            "--b1",
            "Content-Type: text/plain; charset=utf-8",
            "Content-Transfer-Encoding: quoted-printable",
            "",
            "text=00s NUL=ED=A0=80em",
            "--b1",
            "Content-Type: application/octet-stream; name=\"=?utf-8?Q?a=00b=ED=A0=80.bin?=\"",
            "Content-Disposition: attachment; filename=\"=?utf-8?Q?a=00b=ED=A0=80.bin?=\"",
            "Content-Transfer-Encoding: base64",
            "",
            "AQID",
            "--b1--",
            "");
        _verifier.Handler = (_, _, _) => Task.FromResult(ScriptedSenderVerifier.Verified with { Reason = "domena" + '\0' + "evil.test" });

        var email = await ProcessedAsync(await DeliverRawAsync(raw));

        Assert.Multiple(() =>
        {
            Assert.That(email.Subject, Does.Not.Contain('\0'));
            Assert.That(email.TextBody, Does.Not.Contain('\0'));
            Assert.That(email.Attachments.Single().FileName, Does.Not.Contain('\0'));
            Assert.That(email.SenderVerificationDetail, Does.Not.Contain("u0000"));
        });
    }

    // ---------- to whom a message is assigned ----------

    [Test]
    public async Task Reply_IsAssignedToTheApplication_ByInReplyTo()
    {
        var email = await ProcessedAsync(await DeliverAsync(
            headers: message => message.InReplyTo = $"{_sentMessageId:N}@{SentDomain}"));

        Assert.Multiple(() =>
        {
            Assert.That(email.ApplicationId, Is.EqualTo(_applicationId));
            Assert.That(email.CampId, Is.EqualTo(_campId));
            Assert.That(email.AssignmentSource, Is.EqualTo(InboundAssignmentSource.Thread));
            Assert.That(email.InReplyTo, Is.EqualTo($"{_sentMessageId:N}@{SentDomain}"));
        });
    }

    [Test]
    public async Task Reply_WithOurEmailOnlyInReferences_IsStillAssigned()
    {
        var email = await ProcessedAsync(await DeliverAsync(
            headers: message =>
            {
                message.References.Add("thread-root@mail.example.test");
                message.References.Add($"{_sentMessageId:N}@{SentDomain}");
                message.References.Add("some-other-reply@mail.example.test");
            }));

        Assert.Multiple(() =>
        {
            Assert.That(email.ApplicationId, Is.EqualTo(_applicationId));
            Assert.That(email.AssignmentSource, Is.EqualTo(InboundAssignmentSource.Thread));
        });
    }

    [Test]
    public async Task MessageOutsideAThread_IsUnassigned()
    {
        var email = await ProcessedAsync(await DeliverAsync());

        Assert.Multiple(() =>
        {
            Assert.That(email.CampId, Is.Null);
            Assert.That(email.ApplicationId, Is.Null);
            Assert.That(email.AssignmentSource, Is.EqualTo(InboundAssignmentSource.None));
        });
    }

    // Another organizer is sent the identifier of this organizer's application: it is somebody else's data.
    [Test]
    public async Task TheThreadOfAnotherOrganizersApplication_IsNotBelieved()
    {
        var email = await ProcessedAsync(await DeliverAsync(
            _other.OrganizerId, headers: message => message.InReplyTo = $"{_sentMessageId:N}@{SentDomain}"));

        Assert.Multiple(() =>
        {
            Assert.That(email.OrganizerId, Is.EqualTo(_other.OrganizerId));
            Assert.That(email.ApplicationId, Is.Null);
            Assert.That(email.CampId, Is.Null);
            Assert.That(email.AssignmentSource, Is.EqualTo(InboundAssignmentSource.None));
        });
    }

    // ---------- the same message twice ----------

    /// <summary>
    /// Delivers a message whose <c>From</c> header is <paramref name="from"/>; the envelope sender is a new one each time, so every
    /// delivery can be found. The text tells two messages of one sender and one Message-ID apart (the bytes differ).
    /// </summary>
    private Task<InboundMessage> DeliverFromAsync(string from, string messageId, string text = "Dobrý den, ptám se na tábor.") =>
        DeliverRawAsync(Raw(from, Mailbox, messageId, body: builder => builder.TextBody = text));

    [Test]
    public async Task SameMessageIdFromTheSameSender_DeliveredTwice_IsOneEmail_TheSecondIsADuplicate_WithoutItsFile()
    {
        var messageId = NewMessageId();
        var from = NewSender();
        var first = await DeliverFromAsync(from, messageId);
        var second = await DeliverFromAsync(from, messageId, "Jiný text téže zprávy (jiné bajty)");

        await DrainAsync();

        var storedFirst = await MessageAsync(first.Id);
        var storedSecond = await MessageAsync(second.Id);
        Assert.Multiple(() =>
        {
            Assert.That(storedFirst.Status, Is.EqualTo(InboundMessageStatus.Processed));
            Assert.That(storedSecond.Status, Is.EqualTo(InboundMessageStatus.Duplicate));
            Assert.That(RawExists(first), Is.True);
            Assert.That(RawExists(second), Is.False, "the raw file of a duplicate is deleted");
            Assert.That(storedSecond.ProcessedAt, Is.Not.Null);
        });
        Assert.That(await EmailOfAsync(second.Id), Is.Null);
        Assert.That(await _factory.WithDbAsync(db => db.InboundEmails.CountAsync(e => e.OrganizerId == _organizer.OrganizerId && e.MessageIdHeader == messageId.Trim('<', '>'))), Is.EqualTo(1));
    }

    [Test]
    public async Task WithoutAMessageId_TheSameBytesTwice_AreToldApartByTheirHash()
    {
        var from1 = NewSender();
        var from2 = NewSender();
        var raw = string.Join("\r\n", "From: x <x@example.test>", $"To: {Mailbox}", "Subject: bez id", "", "stejný text", "");
        var first = await DeliverRawAsync(raw);
        var second = await DeliverRawAsync(raw);
        var different = await DeliverRawAsync(raw.Replace("stejný", "jiný", StringComparison.Ordinal));

        await DrainAsync();

        await Assert.MultipleAsync(async () =>
        {
            Assert.That((await MessageAsync(first.Id)).Status, Is.EqualTo(InboundMessageStatus.Processed));
            Assert.That((await MessageAsync(second.Id)).Status, Is.EqualTo(InboundMessageStatus.Duplicate));
            Assert.That((await MessageAsync(different.Id)).Status, Is.EqualTo(InboundMessageStatus.Processed), "other bytes, other message");
            Assert.That((await EmailOfAsync(first.Id))!.MessageIdHeader, Is.Null);
        });
    }

    [Test]
    public async Task TheSameMessageId_InTheMailboxOfAnotherOrganizer_IsNotADuplicate()
    {
        var messageId = NewMessageId();
        var mine = await DeliverAsync(messageId: messageId);
        var theirs = await DeliverAsync(_other.OrganizerId, messageId);

        await DrainAsync();

        await Assert.MultipleAsync(async () =>
        {
            Assert.That((await MessageAsync(mine.Id)).Status, Is.EqualTo(InboundMessageStatus.Processed));
            Assert.That((await MessageAsync(theirs.Id)).Status, Is.EqualTo(InboundMessageStatus.Processed));
        });
    }

    [Test]
    public async Task TheSameBytesTwice_WithAMessageId_AreADuplicate()
    {
        var messageId = NewMessageId();
        var raw = Raw(NewSender(), Mailbox, messageId);
        var first = await DeliverRawAsync(raw);
        var second = await DeliverRawAsync(raw);

        await DrainAsync();

        await Assert.MultipleAsync(async () =>
        {
            Assert.That((await MessageAsync(first.Id)).Status, Is.EqualTo(InboundMessageStatus.Processed));
            Assert.That((await MessageAsync(second.Id)).Status, Is.EqualTo(InboundMessageStatus.Duplicate), "a delivery repeated after a lost 250 has the same bytes");
            Assert.That(RawExists(second), Is.False);
        });
    }

    // Message-ID is a header the sender writes: whoever knows the identifier of a message (a recipient in Cc) can send a forgery with it
    // before the real message arrives. The real message must not be thrown away as a duplicate of it.
    [Test]
    public async Task SameMessageIdFromAnotherSender_IsNotADuplicate_ItIsStoredWithoutTheIdentifier()
    {
        var messageId = NewMessageId();
        var forged = await DeliverFromAsync(NewSender(), messageId, "Podvržená zpráva");
        var real = await DeliverFromAsync(NewSender(), messageId, "Pravá zpráva");

        await DrainAsync();

        var forgedMessage = await MessageAsync(forged.Id);
        var realMessage = await MessageAsync(real.Id);
        var forgedEmail = await EmailOfAsync(forged.Id);
        var realEmail = await EmailOfAsync(real.Id);
        await Assert.MultipleAsync(async () =>
        {
            Assert.That(forgedMessage.Status, Is.EqualTo(InboundMessageStatus.Processed));
            Assert.That(realMessage.Status, Is.EqualTo(InboundMessageStatus.Processed), "the real message is not lost");
            Assert.That(forgedMessage.LastError, Is.Null);
            Assert.That(realMessage.LastError, Is.EqualTo(InboundMailFailure.MessageIdConflict), "E3 can tell that the identifier was already taken");
            Assert.That(forgedEmail!.MessageIdHeader, Is.EqualTo(messageId.Trim('<', '>')), "the unique index lets one e-mail have the identifier: the first");
            Assert.That(realEmail!.MessageIdHeader, Is.Null);
            Assert.That(RawExists(real), Is.True);
            Assert.That(realEmail.TextBody, Does.Contain("Pravá zpráva"));
        });

        // Its bytes delivered again are the same message, whatever the identifier says: the hash is looked at in every e-mail.
        var again = await DeliverFromAsync(realEmail!.FromAddress, messageId, "Pravá zpráva");
        await DrainAsync();
        Assert.That((await MessageAsync(again.Id)).Status, Is.EqualTo(InboundMessageStatus.Duplicate));
    }

    // From is a header the sender writes as well: when the domain has no DMARC (Unverified) or the check could not be done (Unknown),
    // a forgery with the sender's address and the Message-ID is as good as the real message, and the one that arrives first must not
    // make the other a duplicate. Both Verified (DMARC aligned with the From domain) is the one case where the address cannot be forged.
    [Test]
    public async Task SameMessageIdAndSender_BothCopiesVerified_IsADuplicate_WithoutItsFile()
    {
        var messageId = NewMessageId();
        var from = NewSender();
        _verifier.Handler = (_, _, _) => Task.FromResult(ScriptedSenderVerifier.WithStatus(SenderVerificationStatus.Verified));
        var first = await DeliverFromAsync(from, messageId, "První");
        var second = await DeliverFromAsync(from, messageId, "Druhá (jiné bajty téže zprávy)");

        await DrainAsync();

        var storedFirst = await MessageAsync(first.Id);
        var storedSecond = await MessageAsync(second.Id);
        var emailOfSecond = await EmailOfAsync(second.Id);
        Assert.Multiple(() =>
        {
            Assert.That(storedFirst.Status, Is.EqualTo(InboundMessageStatus.Processed));
            Assert.That(storedSecond.Status, Is.EqualTo(InboundMessageStatus.Duplicate));
            Assert.That(storedSecond.LastError, Is.Null);
            Assert.That(emailOfSecond, Is.Null);
            Assert.That(RawExists(second), Is.False);
        });
    }

    [TestCase(SenderVerificationStatus.Verified, SenderVerificationStatus.Unverified)]
    [TestCase(SenderVerificationStatus.Verified, SenderVerificationStatus.Unknown)]
    [TestCase(SenderVerificationStatus.Verified, SenderVerificationStatus.Failed)]
    [TestCase(SenderVerificationStatus.Unverified, SenderVerificationStatus.Verified)]
    [TestCase(SenderVerificationStatus.Unverified, SenderVerificationStatus.Unverified)]
    [TestCase(SenderVerificationStatus.Unverified, SenderVerificationStatus.Unknown)]
    [TestCase(SenderVerificationStatus.Unknown, SenderVerificationStatus.Unknown)]
    [TestCase(SenderVerificationStatus.Failed, SenderVerificationStatus.Verified, Description = "a forgery that failed DMARC came first")]
    [TestCase(SenderVerificationStatus.Failed, SenderVerificationStatus.Failed)]
    public async Task SameMessageIdAndSender_NotBothCopiesVerified_AreTwoEmails_TheSecondWithoutTheIdentifier(
        SenderVerificationStatus stored, SenderVerificationStatus received)
    {
        var messageId = NewMessageId();
        var from = NewSender();
        var results = new Queue<SenderVerificationStatus>([stored, received]);
        _verifier.Handler = (_, _, _) => Task.FromResult(ScriptedSenderVerifier.WithStatus(results.Dequeue()));
        var first = await DeliverFromAsync(from, messageId, "První");
        var second = await DeliverFromAsync(from, messageId, "Druhá");

        await DrainAsync();

        var firstMessage = await MessageAsync(first.Id);
        var secondMessage = await MessageAsync(second.Id);
        var firstEmail = await EmailOfAsync(first.Id);
        var secondEmail = await EmailOfAsync(second.Id);
        Assert.Multiple(() =>
        {
            Assert.That(firstMessage.Status, Is.EqualTo(InboundMessageStatus.Processed));
            Assert.That(firstMessage.LastError, Is.Null);
            Assert.That(firstEmail!.SenderVerification, Is.EqualTo(stored));
            Assert.That(firstEmail.MessageIdHeader, Is.EqualTo(messageId.Trim('<', '>')), "the unique index lets one e-mail have the identifier: the first");
            Assert.That(secondMessage.Status, Is.EqualTo(InboundMessageStatus.Processed), "nothing is thrown away on the strength of a header");
            Assert.That(secondMessage.LastError, Is.EqualTo(InboundMailFailure.MessageIdConflict));
            Assert.That(secondEmail, Is.Not.Null);
            Assert.That(secondEmail!.SenderVerification, Is.EqualTo(received));
            Assert.That(secondEmail.MessageIdHeader, Is.Null);
            Assert.That(secondEmail.TextBody, Does.Contain("Druhá"));
            Assert.That(RawExists(second), Is.True, "the raw file of a stored message is kept");
        });
    }

    // The forgery has the From and the Message-ID of the real message and arrives first, and neither has a DMARC verdict, so nothing
    // tells the two apart. The real message must still be in the mailbox, and its own delivery repeated is a duplicate of it.
    [Test]
    public async Task AForgeryWithTheSameFromAndMessageId_ThatArrivesFirst_DoesNotCostTheRealMessage_WhenBothAreUnverified()
    {
        var messageId = NewMessageId();
        var from = NewSender();
        _verifier.Handler = (_, _, _) => Task.FromResult(ScriptedSenderVerifier.WithStatus(SenderVerificationStatus.Unverified));
        var forged = await DeliverFromAsync(from, messageId, "Podvržená zpráva");
        var real = await DeliverFromAsync(from, messageId, "Pravá zpráva");

        await DrainAsync();

        var forgedMessage = await MessageAsync(forged.Id);
        var realMessage = await MessageAsync(real.Id);
        var realEmail = await EmailOfAsync(real.Id);
        Assert.Multiple(() =>
        {
            Assert.That(forgedMessage.Status, Is.EqualTo(InboundMessageStatus.Processed));
            Assert.That(realMessage.Status, Is.EqualTo(InboundMessageStatus.Processed), "the real message is not thrown away as a duplicate of the forgery");
            Assert.That(realMessage.LastError, Is.EqualTo(InboundMailFailure.MessageIdConflict));
            Assert.That(realEmail!.TextBody, Does.Contain("Pravá zpráva"));
            Assert.That(realEmail.MessageIdHeader, Is.Null);
            Assert.That(RawExists(real), Is.True);
        });

        var again = await DeliverFromAsync(from, messageId, "Pravá zpráva");
        await DrainAsync();
        Assert.That((await MessageAsync(again.Id)).Status, Is.EqualTo(InboundMessageStatus.Duplicate), "the same bytes are the same message whatever the verdict");
    }

    [Test]
    public async Task TheSenderIsComparedWithoutRegardToTheCase()
    {
        var messageId = NewMessageId();
        var from = NewSender();
        var first = await DeliverFromAsync(from, messageId, "První");
        var second = await DeliverFromAsync(from.ToUpperInvariant(), messageId, "Druhá");

        await DrainAsync();

        Assert.That((await MessageAsync(second.Id)).Status, Is.EqualTo(InboundMessageStatus.Duplicate));
        Assert.That((await MessageAsync(first.Id)).Status, Is.EqualTo(InboundMessageStatus.Processed));
    }

    // Two copies of a message are processed at the same time, both past the check for a duplicate: the unique index refuses the second
    // e-mail, and the loser looks at the mailbox again. Identical bytes, and the same sender's copies that are both Verified, end as a
    // duplicate with no e-mail; another sender's message, and the same sender's copies that are not both Verified, as an e-mail without
    // the identifier; none of them as a failure that is tried again.
    [TestCase(false, false, SenderVerificationStatus.Verified, false)]
    [TestCase(true, false, SenderVerificationStatus.Verified, false)]
    [TestCase(true, false, SenderVerificationStatus.Unverified, false, Description = "the same bytes are one message whatever the verdict")]
    [TestCase(false, true, SenderVerificationStatus.Verified, true)]
    [TestCase(false, false, SenderVerificationStatus.Unverified, true, Description = "one sender and nothing vouches for the address")]
    public async Task TheSameMessageIdProcessedAtTheSameTime_IsOneEmail_OrTwoWhenTheCopiesAreNotProvenToBeOne(
        bool identicalBytes, bool otherSender, SenderVerificationStatus verdict, bool twoEmails)
    {
        var messageId = NewMessageId();
        var from = NewSender();
        InboundMessage first;
        InboundMessage second;
        if (identicalBytes)
        {
            var raw = Raw(from, Mailbox, messageId);
            first = await DeliverRawAsync(raw);
            second = await DeliverRawAsync(raw);
        }
        else
        {
            first = await DeliverFromAsync(from, messageId, "První");
            second = await DeliverFromAsync(otherSender ? NewSender() : from, messageId, "Druhá");
        }

        var arrived = 0;
        var bothAtTheVerifier = new TaskCompletionSource();
        _verifier.Handler = async (_, _, cancellationToken) =>
        {
            if (Interlocked.Increment(ref arrived) >= 2)
            {
                bothAtTheVerifier.TrySetResult();
            }

            await Task.WhenAny(bothAtTheVerifier.Task, Task.Delay(TimeSpan.FromSeconds(20), cancellationToken));
            return ScriptedSenderVerifier.WithStatus(verdict);
        };

        await Task.WhenAll(Processor.ProcessPendingAsync(), Processor.ProcessPendingAsync());

        Assert.That(bothAtTheVerifier.Task.IsCompletedSuccessfully, Is.True, "both messages were between the check and the insert at the same time");
        var states = new[] { await MessageAsync(first.Id), await MessageAsync(second.Id) };
        var held = await _factory.WithDbAsync(db => db.InboundEmails.CountAsync(e => e.OrganizerId == _organizer.OrganizerId && e.MessageIdHeader == messageId.Trim('<', '>')));
        await Assert.MultipleAsync(async () =>
        {
            Assert.That(states.Select(s => s.Attempts), Is.All.EqualTo(1), "no retry: the outcome is settled at once");
            Assert.That(held, Is.EqualTo(1), "one e-mail has the identifier");
            if (twoEmails)
            {
                Assert.That(states.Select(s => s.Status), Is.All.EqualTo(InboundMessageStatus.Processed));
                Assert.That(states.Select(s => s.LastError), Is.EquivalentTo(new[] { null, InboundMailFailure.MessageIdConflict }));
            }
            else
            {
                Assert.That(states.Select(s => s.Status), Is.EquivalentTo(new[] { InboundMessageStatus.Processed, InboundMessageStatus.Duplicate }));
                Assert.That(states.Select(s => s.LastError), Is.All.Null);
                var processed = states.Single(s => s.Status == InboundMessageStatus.Processed);
                var duplicate = states.Single(s => s.Status == InboundMessageStatus.Duplicate);
                Assert.That(RawExists(processed), Is.True);
                Assert.That(RawExists(duplicate), Is.False);
            }
        });
    }

    // The same race as above, arranged instead of hoped for: the copy that gets to the lookup of the holder of the Message-ID first is held there, after its check for the same
    // bytes found nothing, until the other copy is committed. The lookup then finds an e-mail with the identical bytes, which is the one message whatever the verdicts say (a
    // message the mailbox has is not stored again); without that, two unproven copies of one message would become two e-mails, the second without the identifier, because the
    // unique index of the hash covers only e-mails that have no Message-ID.
    [TestCase(SenderVerificationStatus.Unverified)]
    [TestCase(SenderVerificationStatus.Unknown)]
    public async Task TheHolderOfTheMessageId_WithTheSameBytes_IsADuplicate_EvenWhenTheOtherCopyCommitsBetweenTheCheckAndTheLookup(SenderVerificationStatus verdict)
    {
        var messageId = NewMessageId();
        var raw = Raw(NewSender(), Mailbox, messageId);
        var first = await DeliverRawAsync(raw);
        var second = await DeliverRawAsync(raw);
        _verifier.Handler = (_, _, _) => Task.FromResult(ScriptedSenderVerifier.WithStatus(verdict));
        var organizerId = _organizer.OrganizerId!.Value;
        var identifier = messageId.Trim('<', '>');
        _hold.Until = () => _factory.WithDbAsync(db => db.InboundEmails.AnyAsync(e => e.OrganizerId == organizerId && e.MessageIdHeader == identifier));

        await Task.WhenAll(Processor.ProcessPendingAsync(), Processor.ProcessPendingAsync());

        Assert.That(_hold.Held, Is.True, "one copy was held between its check for the same bytes and the lookup of the holder of the Message-ID, until the other was committed");
        var states = new[] { await MessageAsync(first.Id), await MessageAsync(second.Id) };
        var emails = await _factory.WithDbAsync(db => db.InboundEmails.CountAsync(e => e.InboundMessageId == first.Id || e.InboundMessageId == second.Id));
        Assert.Multiple(() =>
        {
            Assert.That(emails, Is.EqualTo(1), "one message is one e-mail");
            Assert.That(states.Select(s => s.Status), Is.EquivalentTo(new[] { InboundMessageStatus.Processed, InboundMessageStatus.Duplicate }));
            Assert.That(states.Select(s => s.LastError), Is.All.Null);
            Assert.That(states.Select(s => s.Attempts), Is.All.EqualTo(1), "no retry: the outcome is settled at once");
            Assert.That(RawExists(states.Single(s => s.Status == InboundMessageStatus.Processed)), Is.True);
            Assert.That(RawExists(states.Single(s => s.Status == InboundMessageStatus.Duplicate)), Is.False);
        });
    }

    // ---------- what is thrown away ----------

    [TestCase("X-Tabormat-Notification")]
    [TestCase("X-Tabormat-Loop")]
    public async Task OurOwnNotification_ComingBack_IsDropped_AndItsFileIsDeleted(string headerName)
    {
        var messageId = NewMessageId();
        var stored = await DeliverAsync(messageId: messageId, headers: message => message.Headers.Add(headerName, "x"));

        await DrainAsync();

        var message = await MessageAsync(stored.Id);
        await Assert.MultipleAsync(async () =>
        {
            Assert.That(message.Status, Is.EqualTo(InboundMessageStatus.Dropped));
            Assert.That(message.LastError, Is.EqualTo("LoopHeader"));
            Assert.That(RawExists(stored), Is.False);
            Assert.That(await EmailOfAsync(stored.Id), Is.Null);
            Assert.That(_verifier.Calls.Any(c => c.MessageId == messageId.Trim('<', '>')), Is.False, "a dropped message is not worth a DNS query");
        });
    }

    [Test]
    public async Task AnAutomaticMessageFromOurOwnDomain_IsDropped()
    {
        var from = $"noreply@{SystemDomain}";
        var stored = await DeliverRawAsync(Raw(from, Mailbox, NewMessageId(), headers: m => m.Headers.Add("Auto-Submitted", "auto-generated")));

        await DrainAsync();

        var message = await MessageAsync(stored.Id);
        Assert.Multiple(() =>
        {
            Assert.That(message.Status, Is.EqualTo(InboundMessageStatus.Dropped));
            Assert.That(message.LastError, Is.EqualTo("OwnAutoSubmitted"));
            Assert.That(RawExists(stored), Is.False);
        });
    }

    [Test]
    public async Task AnOutOfOfficeReply_IsKept_ButAutomatic()
    {
        var email = await ProcessedAsync(await DeliverAsync(headers: m => m.Headers.Add("Auto-Submitted", "auto-replied")));

        Assert.That(email.IsAutomatic, Is.True);
    }

    [Test]
    public async Task ADeliveryReport_IsKept_ButAutomatic()
    {
        var raw = string.Join("\r\n",
            "From: Mail Delivery System <mailer-daemon@example.test>",
            $"To: {Mailbox}",
            "Subject: Undeliverable",
            $"Message-ID: {NewMessageId()}",
            "MIME-Version: 1.0",
            "Content-Type: multipart/report; report-type=delivery-status; boundary=\"r1\"",
            "",
            "--r1",
            "Content-Type: text/plain; charset=utf-8",
            "",
            "Zprávu se nepodařilo doručit.",
            "--r1",
            "Content-Type: message/delivery-status",
            "",
            "Reporting-MTA: dns; mx.example.test",
            "",
            "Final-Recipient: rfc822; nikdo@example.test",
            "Action: failed",
            "Status: 5.1.1",
            "--r1--",
            "");

        var email = await ProcessedAsync(await DeliverRawAsync(raw));

        Assert.That(email.IsAutomatic, Is.True);
    }

    // ---------- what fails ----------

    [Test]
    public async Task MessageWithMoreThanTheAllowedParts_Fails_WithItsCategory_AndTheFileStays()
    {
        var from = NewSender();
        var parts = string.Join("\r\n", Enumerable.Range(0, 60).Select(i => $"--b1\r\nContent-Type: text/plain\r\n\r\npart {i}"));
        var raw = $"From: x <{from}>\r\nTo: {Mailbox}\r\nMessage-ID: {NewMessageId()}\r\nMIME-Version: 1.0\r\nContent-Type: multipart/mixed; boundary=\"b1\"\r\n\r\n{parts}\r\n--b1--\r\n";
        var stored = await DeliverRawAsync(raw);

        await DrainAsync();

        var message = await MessageAsync(stored.Id);
        await Assert.MultipleAsync(async () =>
        {
            Assert.That(message.Status, Is.EqualTo(InboundMessageStatus.Failed));
            Assert.That(message.LastError, Is.EqualTo(InboundMailFailure.TooManyParts));
            Assert.That(message.Attempts, Is.EqualTo(1), "no retry: nothing would change");
            Assert.That(message.ProcessedAt, Is.Not.Null);
            Assert.That(RawExists(stored), Is.True, "the file stays for whoever looks into it");
            Assert.That(await EmailOfAsync(stored.Id), Is.Null);
        });
    }

    [Test]
    public async Task MessageLargerThanTheIngressEverTakes_Fails_WithoutBeingRead()
    {
        var stored = await StoreAsync(Bytes("Subject: small\r\n\r\nx"), message => message.Size = 101L * 1024 * 1024);

        await DrainAsync();

        var message = await MessageAsync(stored.Id);
        Assert.Multiple(() =>
        {
            Assert.That(message.Status, Is.EqualTo(InboundMessageStatus.Failed));
            Assert.That(message.LastError, Is.EqualTo(InboundMailFailure.TooLarge));
        });
    }

    // The volume may be back (a deploy, a mount): a missing file is tried again like any other failure, and fails after the last try.
    [Test]
    public async Task MissingRawFile_IsRetried_UntilTheAttemptsAreUsed()
    {
        var stored = await StoreAsync(Bytes("Subject: gone\r\n\r\nx"), message => message.RawPath = "mail/raw/2026/12/" + Guid.NewGuid().ToString("N") + ".eml");

        for (var attempt = 1; attempt < MaxAttempts; attempt++)
        {
            await DrainAsync();
            var message = await MessageAsync(stored.Id);
            Assert.Multiple(() =>
            {
                Assert.That(message.Status, Is.EqualTo(InboundMessageStatus.Received), $"after attempt {attempt}");
                Assert.That(message.Attempts, Is.EqualTo(attempt));
                Assert.That(message.LastError, Is.EqualTo(InboundMailFailure.RawMissing));
            });

            await DrainAsync();
            Assert.That((await MessageAsync(stored.Id)).Attempts, Is.EqualTo(attempt), "not tried again before the delay has passed");
            await SetAsync(stored.Id, m => m.LastAttemptAt = DateTime.UtcNow.AddMinutes(-5));
        }

        await DrainAsync();

        var last = await MessageAsync(stored.Id);
        Assert.Multiple(() =>
        {
            Assert.That(last.Status, Is.EqualTo(InboundMessageStatus.Failed));
            Assert.That(last.Attempts, Is.EqualTo(MaxAttempts));
            Assert.That(last.LastError, Is.EqualTo(InboundMailFailure.RawMissing));
        });
    }

    [Test]
    public async Task AVerificationThatCannotTellWho_DoesNotStopTheMessage()
    {
        _verifier.Handler = (_, _, _) => Task.FromResult(SenderVerificationResult.Unknown(SenderVerificationCause.Timeout, "Ověření vypršelo."));

        var email = await ProcessedAsync(await DeliverAsync());

        using var detail = JsonDocument.Parse(email.SenderVerificationDetail!);
        Assert.Multiple(() =>
        {
            Assert.That(email.SenderVerification, Is.EqualTo(SenderVerificationStatus.Unknown));
            Assert.That(detail.RootElement.GetProperty("Cause").GetString(), Is.EqualTo("Timeout"));
        });
    }

    [Test]
    public async Task AVerifierThatThrows_DoesNotLoseTheMessage()
    {
        _verifier.Handler = (_, _, _) => throw new InvalidOperationException("the verifier is broken");

        var email = await ProcessedAsync(await DeliverAsync());

        Assert.That(email.SenderVerification, Is.EqualTo(SenderVerificationStatus.Unknown));
    }

    // ---------- restart and interruption ----------

    [Test]
    public async Task MessageLeftInProcessing_ByAProcessThatDied_IsTakenAgain_WhenItIsStuck()
    {
        var stored = await StoreAsync(Bytes(Raw("a@example.test", Mailbox, NewMessageId())), message =>
        {
            message.Status = InboundMessageStatus.Processing;
            message.Attempts = 1;
            message.LastAttemptAt = DateTime.UtcNow.AddMinutes(-30);
        });

        var email = await ProcessedAsync(stored);

        var message = await MessageAsync(stored.Id);
        Assert.Multiple(() =>
        {
            Assert.That(email, Is.Not.Null);
            Assert.That(message.Attempts, Is.EqualTo(2));
        });
    }

    // Two API instances run side by side during a deploy: what the other one has just taken is not stuck.
    [Test]
    public async Task MessageInProcessing_OfAnotherInstanceThatIsWorkingOnIt_IsLeftAlone()
    {
        var recent = DateTime.UtcNow.AddSeconds(-30);
        var stored = await StoreAsync(Bytes(Raw("a@example.test", Mailbox, NewMessageId())), message =>
        {
            message.Status = InboundMessageStatus.Processing;
            message.Attempts = 1;
            message.LastAttemptAt = recent;
        });

        await DrainAsync();

        var message = await MessageAsync(stored.Id);
        Assert.Multiple(() =>
        {
            Assert.That(message.Status, Is.EqualTo(InboundMessageStatus.Processing));
            Assert.That(message.Attempts, Is.EqualTo(1));
        });
    }

    [Test]
    public async Task MessageThatKeepsKillingTheProcess_EndsAsFailed_WhenItsAttemptsAreUsed()
    {
        var stored = await StoreAsync(Bytes(Raw("a@example.test", Mailbox, NewMessageId())), message =>
        {
            message.Status = InboundMessageStatus.Processing;
            message.Attempts = MaxAttempts;
            message.LastAttemptAt = DateTime.UtcNow.AddMinutes(-30);
        });

        await DrainAsync();

        var message = await MessageAsync(stored.Id);
        await Assert.MultipleAsync(async () =>
        {
            Assert.That(message.Status, Is.EqualTo(InboundMessageStatus.Failed));
            Assert.That(message.LastError, Is.EqualTo(InboundMailFailure.AttemptsExhausted));
            Assert.That(message.Attempts, Is.EqualTo(MaxAttempts), "not tried once more");
            Assert.That(await EmailOfAsync(stored.Id), Is.Null);
        });
    }

    // One message that kills the process must not use up the attempts of the ones behind it: each is counted when it is taken, not before.
    [Test]
    public async Task ABatch_CountsAnAttemptForEachMessageWhenItIsTaken_NotAllAtOnce()
    {
        var first = await StoreAsync(Bytes(Raw("a@example.test", Mailbox, NewMessageId())));
        var second = await StoreAsync(Bytes(Raw("b@example.test", Mailbox, NewMessageId())));
        using var stop = new CancellationTokenSource();
        var reached = new TaskCompletionSource();
        _verifier.Handler = async (_, _, cancellationToken) =>
        {
            reached.TrySetResult();
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return ScriptedSenderVerifier.Verified;
        };

        var run = Processor.ProcessPendingAsync(stop.Token);
        await reached.Task;
        await stop.CancelAsync();

        await Assert.ThatAsync(() => run, Throws.InstanceOf<OperationCanceledException>());
        var states = new[] { await MessageAsync(first.Id), await MessageAsync(second.Id) };
        Assert.Multiple(() =>
        {
            Assert.That(states.Select(s => s.Status), Is.All.EqualTo(InboundMessageStatus.Received), "the one in hand goes back to the queue, the other was never taken");
            Assert.That(states.Select(s => s.Attempts), Is.All.Zero, "the interrupted attempt is given back");
            Assert.That(states.Select(s => s.LastAttemptAt), Is.All.Null);
        });
    }

    [Test]
    public async Task MessageOfAnotherProcessorsAttempt_IsNotOverwritten()
    {
        var stored = await StoreAsync(Bytes(Raw("a@example.test", Mailbox, NewMessageId())));
        var reached = new TaskCompletionSource();
        var release = new TaskCompletionSource();
        _verifier.Handler = async (_, _, _) =>
        {
            reached.TrySetResult();
            await release.Task;
            return ScriptedSenderVerifier.Verified;
        };

        // A slow instance has the message; meanwhile the message is stuck, another instance takes it and finishes it first.
        var slow = Processor.ProcessPendingAsync();
        await reached.Task;
        await SetAsync(stored.Id, message => message.LastAttemptAt = DateTime.UtcNow.AddMinutes(-30));
        _verifier.Handler = null;
        await Processor.ProcessPendingAsync();
        release.SetResult();
        await slow;

        var message = await MessageAsync(stored.Id);
        await Assert.MultipleAsync(async () =>
        {
            Assert.That(message.Status, Is.EqualTo(InboundMessageStatus.Processed));
            Assert.That(message.Attempts, Is.EqualTo(2));
            Assert.That(await _factory.WithDbAsync(db => db.InboundEmails.CountAsync(e => e.InboundMessageId == stored.Id)), Is.EqualTo(1), "the slow instance did not insert a second e-mail");
        });
    }

    [Test]
    public async Task OnlyDueMessages_AreTaken_OldestFirst_AtMostOneBatch()
    {
        var older = await StoreAsync(Bytes(Raw("a@example.test", Mailbox, NewMessageId())), message => message.ReceivedAt = DateTime.UtcNow.AddMinutes(-10));
        var newer = await StoreAsync(Bytes(Raw("b@example.test", Mailbox, NewMessageId())));
        var done = await StoreAsync(Bytes(Raw("c@example.test", Mailbox, NewMessageId())), message => message.Status = InboundMessageStatus.Failed);

        var taken = await Processor.ProcessPendingAsync();

        await Assert.MultipleAsync(async () =>
        {
            Assert.That(taken, Is.EqualTo(2));
            Assert.That((await MessageAsync(older.Id)).Status, Is.EqualTo(InboundMessageStatus.Processed));
            Assert.That((await MessageAsync(newer.Id)).Status, Is.EqualTo(InboundMessageStatus.Processed));
            Assert.That((await MessageAsync(done.Id)).Attempts, Is.Zero, "a finished message is not touched");
            Assert.That(await Processor.ProcessPendingAsync(), Is.Zero, "nothing is due");
        });
    }

    /// <summary>
    /// Holds the first lookup of the holder of a Message-ID (the query of <c>InboundMailProcessor.PlacementOfAsync</c>, which comes after the check for the same bytes) until
    /// <see cref="Until"/> answers true: the interleaving of two copies processed at the same time, made the setup of a test. Armed only while <see cref="Until"/> is set.
    /// </summary>
    private sealed class HoldTheLookupOfTheHolder : DbCommandInterceptor
    {
        private int _lookups;
        private volatile bool _held;
        private volatile Func<Task<bool>>? _until;

        public Func<Task<bool>>? Until
        {
            set => _until = value;
        }

        /// <summary>A lookup was held (a race that never overlapped would have timed out instead).</summary>
        public bool Held => _held;

        public void Disarm()
        {
            _until = null;
            _held = false;
            Volatile.Write(ref _lookups, 0);
        }

        // The lookup is the one query that selects the sender and the verdict of the e-mail with a Message-ID; the check for the same bytes is an EXISTS over the hash.
        private static bool IsTheLookup(string sql) =>
            sql.StartsWith("SELECT", StringComparison.Ordinal) && sql.Contains("FROM \"InboundEmails\"", StringComparison.Ordinal)
            && sql.Contains("\"MessageIdHeader\" = ", StringComparison.Ordinal) && sql.Contains("\"SenderVerification\"", StringComparison.Ordinal)
            && !sql.Contains("EXISTS", StringComparison.Ordinal);

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            var until = _until;
            if (until is not null && IsTheLookup(command.CommandText) && Interlocked.Increment(ref _lookups) == 1)
            {
                _held = true;
                // A copy that is never released fails loudly instead of hanging the test.
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                while (!await until())
                {
                    await Task.Delay(25, timeout.Token);
                }
            }

            return result;
        }
    }
}
