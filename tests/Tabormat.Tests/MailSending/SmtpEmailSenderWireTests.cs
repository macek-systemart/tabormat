using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MimeKit;
using Tabormat.Application.Models;
using Tabormat.Infrastructure.MailSending;
using Tabormat.Application.Settings;
using Tabormat.Tests.TestDoubles;

namespace Tabormat.Tests.MailSending;

/// <summary>
/// The message <see cref="SmtpEmailSender"/> builds as it goes on the wire (serialized by MimeKit) and what MimeKit 5 does with the
/// Message-Ids of the thread: the headers of D-088 stay as they were with MimeKit 4 (E2a). The other sender tests read
/// the properties of the <see cref="MimeMessage"/>, not the serialized headers.
/// </summary>
[TestFixture]
public class SmtpEmailSenderWireTests
{
    private static readonly Guid Id = Guid.Parse("11111111-2222-3333-4444-555555555555");

    private static SmtpEmailSender Sender(RecordingLogger<SmtpEmailSender>? logger = null, string fromEmail = "noreply@tabormat.cz") =>
        new(Options.Create(new SmtpSettings { FromEmail = fromEmail, FromName = "Tábormat" }),
            logger ?? new RecordingLogger<SmtpEmailSender>(), () => null!);

    private static EmailMessage Message() => new()
    {
        MessageId = Id,
        To = "rodic@example.com",
        ToName = "Příliš žluťoučký kůň",
        Subject = "Přihláška na tábor: Žluťoučký kůň úpěl ďábelské ódy a další dlouhý text předmětu e-mailu",
        Body = "<html><head><title>Letní tábor</title></head><body><h1>Pořadatel</h1><p>Částka 4&nbsp;500,00&nbsp;Kč</p></body></html>"
    };

    /// <summary>The serialized message with CRLF turned into LF.</summary>
    private static string Serialize(MimeMessage mime)
    {
        using var stream = new MemoryStream();
        mime.WriteTo(stream);
        return Encoding.UTF8.GetString(stream.ToArray()).Replace("\r\n", "\n");
    }

    /// <summary>The header block of the serialized message, one line per header (folded lines joined by a single space).</summary>
    private static List<string> HeaderLines(string wire)
    {
        var block = wire[..wire.IndexOf("\n\n", StringComparison.Ordinal)];
        return [.. Regex.Replace(block, @"\n[ \t]+", " ").Split('\n')];
    }

    [Test]
    public void Wire_FullMessage_HasTheSameHeadersAsWithMimeKit4()
    {
        var message = Message();
        message.ReplyTo = "organizator@example.cz";
        message.ReplyToName = "Pořadatel „Orlíci“";
        message.InReplyTo = "<abc123@mail.example>";
        message.References = ["<root1@mail.example>", "abc123@mail.example"];
        message.Headers = new() { ["Auto-Submitted"] = "auto-generated", ["X-Tabormat-Kind"] = "invoice" };
        message.Attachments = [new EmailAttachment
        {
            FileName = "Faktura č. 2026001.pdf",
            ContentType = "application/pdf",
            Base64Content = Convert.ToBase64String("%PDF-1.4 test"u8.ToArray())
        }];

        var mime = Sender().BuildMimeMessage(message);
        var wire = Serialize(mime);
        var headers = HeaderLines(wire);

        Assert.That(headers, Does.Contain("Message-Id: <11111111222233334444555555555555@tabormat.cz>"));
        Assert.That(headers, Does.Contain("In-Reply-To: <abc123@mail.example>"));
        Assert.That(headers, Does.Contain("References: <root1@mail.example> <abc123@mail.example>"));
        Assert.That(headers, Does.Contain("Auto-Submitted: auto-generated"));
        Assert.That(headers, Does.Contain("X-Tabormat-Kind: invoice"));
        Assert.That(headers, Does.Contain("MIME-Version: 1.0"));
        Assert.That(headers.Single(h => h.StartsWith("From: ", StringComparison.Ordinal)), Does.EndWith("<noreply@tabormat.cz>"));
        Assert.That(headers.Single(h => h.StartsWith("To: ", StringComparison.Ordinal)), Does.EndWith("<rodic@example.com>"));
        Assert.That(headers.Single(h => h.StartsWith("Reply-To: ", StringComparison.Ordinal)), Does.EndWith("<organizator@example.cz>"));
        Assert.That(headers.Single(h => h.StartsWith("Content-Type: ", StringComparison.Ordinal)), Does.StartWith("Content-Type: multipart/mixed; boundary="));
        Assert.That(headers.Count(h => h.StartsWith("Message-Id: ", StringComparison.OrdinalIgnoreCase)), Is.EqualTo(1));
        Assert.That(headers.Count(h => h.StartsWith("Date: ", StringComparison.Ordinal)), Is.EqualTo(1));
    }

    [Test]
    public void Wire_FullMessage_ParsesBackToTheSameCzechTextAndParts()
    {
        var message = Message();
        message.ReplyTo = "organizator@example.cz";
        message.ReplyToName = "Pořadatel „Orlíci“";
        message.Attachments = [new EmailAttachment
        {
            FileName = "Faktura č. 2026001.pdf",
            ContentType = "application/pdf",
            Base64Content = Convert.ToBase64String("%PDF-1.4 test"u8.ToArray())
        }];

        var sent = Sender().BuildMimeMessage(message);
        using var stream = new MemoryStream();
        sent.WriteTo(stream);
        stream.Position = 0;
        var received = MimeMessage.Load(stream);

        Assert.That(received.Subject, Is.EqualTo(message.Subject));
        Assert.That(received.To.Mailboxes.Single().Name, Is.EqualTo("Příliš žluťoučký kůň"));
        Assert.That(received.To.Mailboxes.Single().Address, Is.EqualTo("rodic@example.com"));
        Assert.That(received.From.Mailboxes.Single().Name, Is.EqualTo("Tábormat"));
        Assert.That(received.ReplyTo.Mailboxes.Single().Name, Is.EqualTo("Pořadatel „Orlíci“"));
        Assert.That(received.HtmlBody, Is.EqualTo(message.Body));
        Assert.That(received.TextBody, Does.Contain("Částka 4 500,00 Kč"));
        var attachment = received.Attachments.OfType<MimePart>().Single();
        Assert.That(attachment.FileName, Is.EqualTo("Faktura č. 2026001.pdf"));
        Assert.That(attachment.ContentType.MimeType, Is.EqualTo("application/pdf"));
    }

    // Plain ids that MimeKit 5 writes as they are (also the odd ones the pattern lets through: dots at the edges and doubled in the
    // local part, a domain literal, the whole allowed set of punctuation).
    [TestCase("a@b")]
    [TestCase("a..b@host.example")]
    [TestCase(".a@host.example")]
    [TestCase("a.@host.example")]
    [TestCase("a@[IPv6:2001:db8::1]")]
    [TestCase("a@[192.0.2.1]")]
    [TestCase("{|}~#$%&'*+/=?^_`-@x.y")]
    [TestCase("!#$%&'*+/=?^_`{|}~@x.y")]
    [TestCase("a@b|c")]
    [TestCase("a@b'c")]
    [TestCase("a@xn--bcher-kva.example")]
    [TestCase("-@-")]
    [TestCase("CAE=abc+def_1@mail.gmail.com")]
    [TestCase("0102018f-aaaa-bbbb@eu-west-1.amazonses.com")]
    public void ThreadIds_MimeKitAccepts_AreWrittenInAngleBrackets_InReplyToAndReferences(string id)
    {
        var logger = new RecordingLogger<SmtpEmailSender>();
        var message = Message();
        message.InReplyTo = id;
        message.References = [$"<{id}>", "ok@mail.example"];

        var headers = HeaderLines(Serialize(Sender(logger).BuildMimeMessage(message)));

        Assert.That(headers, Does.Contain($"In-Reply-To: <{id}>"));
        Assert.That(headers, Does.Contain($"References: <{id}> <ok@mail.example>"));
        Assert.That(logger.At(LogLevel.Warning), Is.Empty);
    }

    [Test]
    public void ThreadIds_OfTheMaximumLength_AreWritten()
    {
        var local = new string('l', 200);
        var host = new string('h', 255);
        var message = Message();
        message.InReplyTo = $"{local}@host.example";
        message.References = [$"l@{host}", $"{local}@{string.Join('.', Enumerable.Repeat(new string('h', 60), 4))}"];

        var headers = HeaderLines(Serialize(Sender().BuildMimeMessage(message)));

        Assert.That(headers, Does.Contain($"In-Reply-To: <{local}@host.example>"));
        Assert.That(headers.Single(h => h.StartsWith("References: ", StringComparison.Ordinal)).Split(' ', StringSplitOptions.RemoveEmptyEntries),
            Has.Length.EqualTo(3));
    }

    // MimeKit 4 wrote these ids as they were, MimeKit 5 refuses them with an ArgumentException. They are left out like any other id
    // that is not a plain one (the e-mail loses only the threading): the exception must not escape BuildMimeMessage, where the
    // dispatcher would retry the message until it fails for good.
    [TestCase("a@host..example")]
    [TestCase("a@.host.example")]
    [TestCase("a@]host")]
    [TestCase("a@[host")]
    [TestCase("a@:::")]
    [TestCase("a@[")]
    [TestCase("a@]")]
    [TestCase("a@:")]
    [TestCase(".@.")]
    [TestCase("..@..")]
    public void ThreadIds_MimeKitRefuses_AreLeftOutWithAWarning_TheMessageStillBuilds(string id)
    {
        var logger = new RecordingLogger<SmtpEmailSender>();
        var message = Message();
        message.InReplyTo = $"<{id}>";
        message.References = [$"<{id}>", "ok@mail.example"];

        var mime = Sender(logger).BuildMimeMessage(message);
        var headers = HeaderLines(Serialize(mime));

        Assert.That(mime.InReplyTo, Is.Null);
        Assert.That(mime.References, Is.EqualTo(new[] { "ok@mail.example" }));
        Assert.That(headers.Where(h => h.StartsWith("In-Reply-To:", StringComparison.Ordinal)), Is.Empty);
        Assert.That(headers, Does.Contain("References: <ok@mail.example>"));
        Assert.That(logger.At(LogLevel.Warning), Has.Exactly(2).Items);
        Assert.That(logger.At(LogLevel.Warning).Select(w => w.Message), Has.None.Contain(id));
    }

    // MimeKit 5 drops the dot at the end of the host of an id (4.x kept it in References).
    [Test]
    public void ThreadIds_WithADotAtTheEndOfTheHost_AreWrittenWithoutIt()
    {
        var message = Message();
        message.InReplyTo = "a@host.example.";
        message.References = ["a@host.example."];

        var headers = HeaderLines(Serialize(Sender().BuildMimeMessage(message)));

        Assert.That(headers, Does.Contain("In-Reply-To: <a@host.example>"));
        Assert.That(headers, Does.Contain("References: <a@host.example>"));
    }

    // A sender with an internationalized domain (Smtp:FromEmail): the own Message-Id is built from its domain; MimeKit 5 must not
    // refuse it (the e-mail would be retried until it fails for good), and the sender goes out with the domain in the A-label form.
    [Test]
    public void Wire_SenderWithAnInternationalizedDomain_StillBuilds()
    {
        var headers = HeaderLines(Serialize(Sender(fromEmail: "noreply@tábor.cz").BuildMimeMessage(Message())));

        Assert.That(headers.Single(h => h.StartsWith("Message-Id: <11111111222233334444555555555555@", StringComparison.Ordinal)), Does.EndWith(">"));
        Assert.That(headers.Single(h => h.StartsWith("From: ", StringComparison.Ordinal)), Does.EndWith("<noreply@xn--tbor-5na.cz>"));
    }
}
