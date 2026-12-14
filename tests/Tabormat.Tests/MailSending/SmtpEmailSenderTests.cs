using MailKit.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting.Internal;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Infrastructure.MailSending;
using Tabormat.Application.Settings;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MimeKit;
using Moq;
using Tabormat.Tests.TestDoubles;

namespace Tabormat.Tests.MailSending;

[TestFixture]
public class SmtpEmailSenderTests
{
    private Mock<ISmtpClientWrapper> _mockSmtpClient = null!;
    private Mock<ILogger<SmtpEmailSender>> _mockLogger = null!;
    private SmtpSettings _settings = null!;
    private SmtpEmailSender _sender = null!;

    [SetUp]
    public void SetUp()
    {
        _mockSmtpClient = new Mock<ISmtpClientWrapper>();
        _mockLogger = new Mock<ILogger<SmtpEmailSender>>();
        _settings = new SmtpSettings
        {
            Host = "smtp.test.com",
            Port = 587,
            Username = "testuser",
            Password = "testpass",
            UseSsl = true,
            FromEmail = "noreply@tabormat.cz",
            FromName = "Tábormat",
            TimeoutSeconds = 30
        };

        _sender = new SmtpEmailSender(
            Options.Create(_settings),
            _mockLogger.Object,
            () => _mockSmtpClient.Object);
    }

    #region SendAsync Tests

    [Test]
    public async Task SendAsync_ValidMessage_ConnectsAuthenticatesSendsAndDisconnectsInOrder()
    {
        using var cts = new CancellationTokenSource();
        var calls = new List<string>();
        _mockSmtpClient.SetupSet(c => c.Timeout = It.IsAny<int>())
            .Callback<int>(timeout => calls.Add($"Timeout {timeout}"));
        _mockSmtpClient.Setup(c => c.ConnectAsync(It.IsAny<string>(), It.IsAny<int>(), It.IsAny<SecureSocketOptions>(), It.IsAny<CancellationToken>()))
            .Callback<string, int, SecureSocketOptions, CancellationToken>((host, port, options, token) => calls.Add($"Connect {host}:{port} {options} {token == cts.Token}"))
            .Returns(Task.CompletedTask);
        _mockSmtpClient.Setup(c => c.AuthenticateAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Callback<string, string, CancellationToken>((user, password, token) => calls.Add($"Authenticate {user}/{password} {token == cts.Token}"))
            .Returns(Task.CompletedTask);
        _mockSmtpClient.Setup(c => c.SendAsync(It.IsAny<MimeMessage>(), It.IsAny<CancellationToken>()))
            .Callback<MimeMessage, CancellationToken>((mime, token) => calls.Add($"Send {mime.To.Mailboxes.Single().Address} {token == cts.Token}"))
            .ReturnsAsync((string?)null);
        _mockSmtpClient.Setup(c => c.DisconnectAsync(It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .Callback<bool, CancellationToken>((quit, token) => calls.Add($"Disconnect quit={quit} {token == cts.Token}"))
            .Returns(Task.CompletedTask);

        await _sender.SendAsync(CreateValidMessage(), cts.Token);

        Assert.That(calls, Is.EqualTo(new[]
        {
            "Timeout 30000",
            "Connect smtp.test.com:587 SslOnConnect True",
            "Authenticate testuser/testpass True",
            "Send test@example.com True",
            "Disconnect quit=True True"
        }));
    }

    [Test]
    public async Task SendAsync_EmptyUsername_SkipsAuthentication()
    {
        _settings.Username = "";
        var sender = new SmtpEmailSender(
            Options.Create(_settings), _mockLogger.Object, () => _mockSmtpClient.Object);

        await sender.SendAsync(CreateValidMessage());

        _mockSmtpClient.Verify(c => c.AuthenticateAsync(
            It.IsAny<string>(), It.IsAny<string>(),
            It.IsAny<CancellationToken>()), Times.Never);
        _mockSmtpClient.Verify(c => c.SendAsync(It.IsAny<MimeMessage>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    // Smtp:Enabled = false (lokální stack bez SMTP): nic se neodešle ani nepřipojí, jen se zaloguje přeskočení.
    // Consumer pak e-mail vede jako odeslaný (SendAsync nevyhodí).
    // No instance SMTP is no reason to drop an e-mail silently: the dispatcher never asks for it (it parks the e-mail), and a direct caller learns.
    [TestCase(false, "smtp.example.cz")]
    [TestCase(true, "")]
    public async Task SendAsync_InstanceSmtpNotConfigured_Throws_AndDoesNotTouchTheSmtpServer(bool enabled, string host)
    {
        _settings.Enabled = enabled;
        _settings.Host = host;
        var sender = new SmtpEmailSender(Options.Create(_settings), new RecordingLogger<SmtpEmailSender>(), () => _mockSmtpClient.Object);

        await Assert.ThrowsAsync<InvalidOperationException>(async () => await sender.SendAsync(CreateValidMessage()));

        _mockSmtpClient.Verify(c => c.ConnectAsync(It.IsAny<string>(), It.IsAny<int>(), It.IsAny<SecureSocketOptions>(), It.IsAny<CancellationToken>()), Times.Never);
        _mockSmtpClient.Verify(c => c.SendAsync(It.IsAny<MimeMessage>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task SendAsync_SmtpSendFails_PropagatesException()
    {
        _mockSmtpClient.Setup(c => c.SendAsync(
            It.IsAny<MimeMessage>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("SMTP error"));

        await Assert.ThrowsAsync<InvalidOperationException>(async () => await _sender.SendAsync(CreateValidMessage()));
    }

    [Test]
    public async Task SendAsync_ConnectFails_PropagatesException()
    {
        _mockSmtpClient.Setup(c => c.ConnectAsync(
            It.IsAny<string>(), It.IsAny<int>(), It.IsAny<SecureSocketOptions>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new TimeoutException("Connection timed out"));

        await Assert.ThrowsAsync<TimeoutException>(async () => await _sender.SendAsync(CreateValidMessage()));
    }

    // Smtp:UseSsl=false used to be STARTTLS "when the server offers it": a server (or a man in the middle that strips the offer) without STARTTLS got
    // the password and the e-mail in plain text. Outside a local stack STARTTLS is required now; Mailpit and GreenMail of the local stacks have no TLS.
    [TestCase(true, "Production", SecureSocketOptions.SslOnConnect)]
    [TestCase(true, "Development", SecureSocketOptions.SslOnConnect)]
    [TestCase(false, "Production", SecureSocketOptions.StartTls)]
    [TestCase(false, "Staging", SecureSocketOptions.StartTls)]
    [TestCase(false, "Beta", SecureSocketOptions.StartTls)]
    [TestCase(false, null, SecureSocketOptions.StartTls)]
    [TestCase(false, "Development", SecureSocketOptions.StartTlsWhenAvailable)]
    [TestCase(false, "E2E", SecureSocketOptions.StartTlsWhenAvailable)]
    [TestCase(false, "IntegrationTests", SecureSocketOptions.StartTlsWhenAvailable)]
    public async Task SendAsync_TheConnectionToTheInstanceServer_IsSecuredAsTheSettingAndTheEnvironmentSay(
        bool useSsl, string? environment, SecureSocketOptions expected)
    {
        _settings.UseSsl = useSsl;
        var options = new List<SecureSocketOptions>();
        _mockSmtpClient.Setup(c => c.ConnectAsync(It.IsAny<string>(), It.IsAny<int>(), It.IsAny<SecureSocketOptions>(), It.IsAny<CancellationToken>()))
            .Callback<string, int, SecureSocketOptions, CancellationToken>((_, _, option, _) => options.Add(option))
            .Returns(Task.CompletedTask);
        var host = environment is null ? null : new HostingEnvironment { EnvironmentName = environment };
        var sender = new SmtpEmailSender(Options.Create(_settings), _mockLogger.Object, () => _mockSmtpClient.Object, environment: host);

        await sender.SendAsync(CreateValidMessage());

        Assert.That(options, Is.EqualTo(new[] { expected }));
    }

    [TestCase(true, false, SecureSocketOptions.SslOnConnect)]
    [TestCase(true, true, SecureSocketOptions.SslOnConnect)]
    [TestCase(false, false, SecureSocketOptions.StartTls)]
    [TestCase(false, true, SecureSocketOptions.StartTlsWhenAvailable)]
    public void TheRuleOfEveryMailServer_IsTlsAtOnceOrRequiredStartTls_UnlessALocalStackRelaxesIt(bool implicitTls, bool allowWithoutTls, SecureSocketOptions expected)
    {
        Assert.That(MailTransportSecurity.Of(implicitTls, allowWithoutTls), Is.EqualTo(expected));
    }

    [TestCase(30, 30_000)]
    [TestCase(120, 120_000)]
    public async Task SendAsync_SetsClientTimeoutFromSettingsInMilliseconds(int timeoutSeconds, int expectedMilliseconds)
    {
        _settings.TimeoutSeconds = timeoutSeconds;
        var sender = new SmtpEmailSender(
            Options.Create(_settings), _mockLogger.Object, () => _mockSmtpClient.Object);

        await sender.SendAsync(CreateValidMessage());

        _mockSmtpClient.VerifySet(c => c.Timeout = expectedMilliseconds);
    }

    #endregion

    #region BuildMimeMessage Tests

    [Test]
    public void BuildMimeMessage_SetsFromAddress()
    {
        var message = CreateValidMessage();

        var mime = _sender.BuildMimeMessage(message);

        var from = mime.From.Mailboxes.First();
        Assert.That(from.Address, Is.EqualTo(_settings.FromEmail));
        Assert.That(from.Name, Is.EqualTo(_settings.FromName));
    }

    [Test]
    public void BuildMimeMessage_SetsToAddress()
    {
        var message = CreateValidMessage();
        message.To = "parent@example.com";
        message.ToName = "Jan Novak";

        var mime = _sender.BuildMimeMessage(message);

        var to = mime.To.Mailboxes.First();
        Assert.That(to.Address, Is.EqualTo("parent@example.com"));
        Assert.That(to.Name, Is.EqualTo("Jan Novak"));
    }

    [Test]
    public void BuildMimeMessage_SetsSubject()
    {
        var message = CreateValidMessage();
        message.Subject = "Potvrzeni prihlasky";

        var mime = _sender.BuildMimeMessage(message);

        Assert.That(mime.Subject, Is.EqualTo("Potvrzeni prihlasky"));
    }

    [Test]
    public void BuildMimeMessage_HtmlBody_IncludedInMessage()
    {
        var message = CreateValidMessage();
        message.Body = "<h1>Welcome</h1><p>Your application is confirmed.</p>";

        var mime = _sender.BuildMimeMessage(message);

        Assert.That(mime.HtmlBody, Is.EqualTo("<h1>Welcome</h1><p>Your application is confirmed.</p>"));
    }

    [Test]
    public void BuildMimeMessage_HtmlBody_GeneratesPlainTextFallback()
    {
        var message = CreateValidMessage();
        message.Body = "<h1>Welcome</h1><p>Your application is confirmed.</p>";

        var mime = _sender.BuildMimeMessage(message);

        Assert.That(mime.TextBody, Does.Contain("Welcome"));
        Assert.That(mime.TextBody, Does.Contain("Your application is confirmed."));
    }

    [Test]
    public void BuildMimeMessage_NoAttachments_NoAttachmentsInMessage()
    {
        var message = CreateValidMessage();
        message.Attachments = new List<EmailAttachment>();

        var mime = _sender.BuildMimeMessage(message);

        // When no attachments, the body should be a multipart/alternative (HTML + text)
        Assert.That(mime.Attachments.Count(), Is.EqualTo(0));
    }

    [Test]
    public void BuildMimeMessage_WithAttachment_AttachmentsIncluded()
    {
        var message = CreateValidMessage();
        var fileContent = "Hello attachment content";
        var base64 = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(fileContent));
        message.Attachments = new List<EmailAttachment>
        {
            new() { FileName = "test.pdf", ContentType = "application/pdf", Base64Content = base64 }
        };

        var mime = _sender.BuildMimeMessage(message);

        Assert.That(mime.Attachments.Count(), Is.EqualTo(1));
    }

    [Test]
    public void BuildMimeMessage_WithMultipleAttachments_AllIncluded()
    {
        var message = CreateValidMessage();
        var base64_1 = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes("File 1"));
        var base64_2 = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes("File 2"));
        var base64_3 = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes("File 3"));
        message.Attachments = new List<EmailAttachment>
        {
            new() { FileName = "file1.pdf", ContentType = "application/pdf", Base64Content = base64_1 },
            new() { FileName = "file2.png", ContentType = "image/png", Base64Content = base64_2 },
            new() { FileName = "file3.jpg", ContentType = "image/jpeg", Base64Content = base64_3 }
        };

        var mime = _sender.BuildMimeMessage(message);

        Assert.That(mime.Attachments.Count(), Is.EqualTo(3));
    }

    [Test]
    public void BuildMimeMessage_WithAttachment_UsesCorrectFileName()
    {
        var message = CreateValidMessage();
        var base64 = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes("PDF content"));
        message.Attachments = new List<EmailAttachment>
        {
            new() { FileName = "faktura-2026.pdf", ContentType = "application/pdf", Base64Content = base64 }
        };

        var mime = _sender.BuildMimeMessage(message);

        var attachment = mime.Attachments.First() as MimePart;
        Assert.That(attachment, Is.Not.Null);
        Assert.That(attachment!.FileName, Is.EqualTo("faktura-2026.pdf"));
    }

    [Test]
    public void BuildMimeMessage_WithAttachment_UsesCorrectContentType()
    {
        var message = CreateValidMessage();
        var base64 = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes("PNG content"));
        message.Attachments = new List<EmailAttachment>
        {
            new() { FileName = "photo.png", ContentType = "image/png", Base64Content = base64 }
        };

        var mime = _sender.BuildMimeMessage(message);

        var attachment = mime.Attachments.First() as MimePart;
        Assert.That(attachment, Is.Not.Null);
        Assert.That(attachment!.ContentType.MimeType, Is.EqualTo("image/png"));
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("not a content type")]
    public void BuildMimeMessage_AttachmentWithMissingOrInvalidContentType_FallsBackToOctetStream(string? contentType)
    {
        // gdpr-email#3: a multipart part without Content-Type made ContentType.Parse throw on every attempt.
        var message = CreateValidMessage();
        var base64 = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes("PDF content"));
        message.Attachments = new List<EmailAttachment>
        {
            new() { FileName = "pokyny.pdf", ContentType = contentType!, Base64Content = base64 }
        };

        var mime = _sender.BuildMimeMessage(message);

        var attachment = mime.Attachments.Single() as MimePart;
        Assert.That(attachment, Is.Not.Null);
        Assert.That(attachment!.ContentType.MimeType, Is.EqualTo("application/octet-stream"));
        Assert.That(attachment.FileName, Is.EqualTo("pokyny.pdf"));
    }

    [Test]
    public void BuildMimeMessage_WithMultipleAttachments_PreservesFileNamesAndTypes()
    {
        var message = CreateValidMessage();
        var base64_1 = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes("File 1"));
        var base64_2 = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes("File 2"));
        message.Attachments = new List<EmailAttachment>
        {
            new() { FileName = "invoice.pdf", ContentType = "application/pdf", Base64Content = base64_1 },
            new() { FileName = "photo.jpg", ContentType = "image/jpeg", Base64Content = base64_2 }
        };

        var mime = _sender.BuildMimeMessage(message);

        var attachments = mime.Attachments.Cast<MimePart>().ToList();
        Assert.That(attachments[0].FileName, Is.EqualTo("invoice.pdf"));
        Assert.That(attachments[0].ContentType.MimeType, Is.EqualTo("application/pdf"));
        Assert.That(attachments[1].FileName, Is.EqualTo("photo.jpg"));
        Assert.That(attachments[1].ContentType.MimeType, Is.EqualTo("image/jpeg"));
    }

    [Test]
    public void BuildMimeMessage_EmptyBody_HandledGracefully()
    {
        var message = CreateValidMessage();
        message.Body = "";

        var mime = _sender.BuildMimeMessage(message);

        Assert.That(mime.HtmlBody, Is.EqualTo(""));
        Assert.That(mime.TextBody, Is.EqualTo(""));
    }

    #endregion

    #region HtmlToPlainText Tests

    [TestCase(null, "")]
    [TestCase("", "")]
    [TestCase("Just plain text", "Just plain text")]
    [TestCase("<p>Hello World</p>", "Hello World")]
    [TestCase("<div><strong>Bold</strong> text</div>", "Bold text")]
    [TestCase("<html><body><h1>Title</h1><p>Paragraph with <a href='url'>link</a></p></body></html>", "Title\nParagraph with link")]
    [TestCase("<p>First paragraph</p><p>Second paragraph</p>", "First paragraph\nSecond paragraph")]
    [TestCase("Line 1<br>Line 2<br/>Line 3", "Line 1\nLine 2\nLine 3")]
    [TestCase("<table><tr><td>Row 1</td></tr><tr><td>Row 2</td></tr></table>", "Row 1\nRow 2")]
    [TestCase("<p>A</p><hr><p>B</p>", "A\n\n---\nB")]
    [TestCase("<p>A</p><hr/><p>B</p>", "A\n\n---\nB")]
    [TestCase("<p>A</p><hr style=\"border:0;border-top:1px solid #d1d5db;margin:24px 0 12px 0;\"><p>B</p>", "A\n\n---\nB")]
    [TestCase("<p>A</p><HR class=\"x\" /><p>B</p>", "A\n\n---\nB")]
    [TestCase("<p>A</p><p></p><p></p><p>B</p>", "A\n\nB")]
    [TestCase("Price &amp; quality &gt; everything", "Price & quality > everything")]
    [TestCase("<p>dokument &bdquo;Souhlas&ldquo; byl schválen</p>", "dokument \u201ESouhlas\u201C byl schválen")]
    [TestCase("<p>1&nbsp;000&nbsp;Kč</p>", "1\u00A0000\u00A0Kč")]
    public void HtmlToPlainText_ConvertsHtmlToReadableText(string? html, string expected)
    {
        Assert.That(SmtpEmailSender.HtmlToPlainText(html!), Is.EqualTo(expected));
    }

    // Audit P9: "Částka k úhradě4590.00 Kč", "Datum splatnosti08.12.2026" and the camp name glued to the organizer's name.
    [TestCase("<table><tr><td>Částka k úhradě</td><td>4&nbsp;500,00&nbsp;Kč</td></tr><tr><td>Datum splatnosti</td><td>08.12.2026</td></tr></table>",
        "Částka k úhradě 4 500,00 Kč\nDatum splatnosti 08.12.2026")]
    [TestCase("<table><tr><th>Název</th><th>Hodnota</th></tr></table>", "Název Hodnota")]
    [TestCase("<html><head><meta charset=\"utf-8\"><title>Letní tábor</title><style>p { color: red; }</style></head><body><h1>Pořadatel</h1></body></html>",
        "Pořadatel")]
    [TestCase("<body><script>alert(1)</script><p>Text</p></body>", "Text")]
    public void HtmlToPlainText_KeepsCellsApartAndDropsTheHead(string html, string expected)
    {
        Assert.That(SmtpEmailSender.HtmlToPlainText(html), Is.EqualTo(expected));
    }

    // The real invoice_sent template (as seeded) with its variables filled the way InvoiceDeliveryService fills them.
    [Test]
    public void HtmlToPlainText_SeededInvoiceTemplate_HasLabelsAndValuesOnTheirLines()
    {
        using var context = new Tabormat.Infrastructure.Data.TabormatDbContext(
            new Microsoft.EntityFrameworkCore.DbContextOptionsBuilder<Tabormat.Infrastructure.Data.TabormatDbContext>()
                .UseNpgsql("Host=localhost;Database=model-only").Options);
        var seed = Microsoft.EntityFrameworkCore.Infrastructure.AccessorExtensions
            .GetService<Microsoft.EntityFrameworkCore.Metadata.IDesignTimeModel>(context).Model
            .FindEntityType(typeof(Tabormat.Domain.Entities.EmailTemplate))!.GetSeedData();
        var body = (string)seed.Single(row => (string)row["Code"]! == "invoice_sent")["Body"]!;
        var html = body
            .Replace("{{campName}}", "Letní tábor")
            .Replace("{{organizerName}}", "Pořadatel s.r.o.")
            .Replace("{{childName}}", "Jan").Replace("{{childSurname}}", "Novák")
            .Replace("{{amount}}", Tabormat.Shared.CzechFormat.Amount(4500m))
            .Replace("{{dueDate}}", "08.12.2026");

        var text = SmtpEmailSender.HtmlToPlainText(html);

        var lines = text.Split('\n');
        Assert.That(lines, Does.Contain("Částka k úhradě 4 500,00 Kč"));
        Assert.That(lines, Does.Contain("Datum splatnosti 08.12.2026"));
        Assert.That(lines.First(), Is.EqualTo("Pořadatel s.r.o."), "the <title> (camp name) is not glued to the first line");
    }

    [Test]
    public void HtmlToPlainText_FullHtmlEmailTemplate_ProducesReadablePlainText()
    {
        var html = "<!DOCTYPE html><html><body>" +
            "<table><tr><td><h1>Organization Name</h1></td></tr>" +
            "<tr><td><p>Dobrý den,</p><p>Vaše přihláška byla schválena.</p><p>S pozdravem</p></td></tr>" +
            "<tr><td><p>E-mail: test@org.cz</p><p>Telefon: 123456789</p></td></tr>" +
            "</table></body></html>";
        var result = SmtpEmailSender.HtmlToPlainText(html);
        Assert.That(result, Does.Contain("Organization Name"));
        Assert.That(result, Does.Contain("Dobrý den,"));
        Assert.That(result, Does.Contain("Vaše přihláška byla schválena."));
        Assert.That(result, Does.Contain("S pozdravem"));
        Assert.That(result, Does.Contain("test@org.cz"));
        Assert.That(result, Does.Not.Contain("<"));
    }

    // D-107: the signature of an e-mail is a line of links; in the text part a link reads "text (address)" so the reader of the text part has the address.
    [TestCase("<a href=\"https://www.orlici.example/akce\">Přihlášky</a>", "Přihlášky (https://www.orlici.example/akce)")]
    [TestCase("<a href=\"https://www.orlici.example\">https://www.orlici.example</a>", "https://www.orlici.example")]
    [TestCase("<a href=\"https://www.orlici.example/\">https://www.orlici.example</a>", "https://www.orlici.example")]
    [TestCase("<a href=\"HTTP://WWW.ORLICI.EXAMPLE\">http://www.orlici.example</a>", "http://www.orlici.example")]
    [TestCase("<a href=\"https://www.orlici.example\">www.orlici.example</a>", "www.orlici.example", Description = "the text shows the address without the scheme")]
    [TestCase("<a href=\"https://www.orlici.example/\">orlici.example</a>", "orlici.example", Description = "and without the scheme and www.")]
    [TestCase("<a href=\"https://orlici.example\">www.orlici.example</a>", "www.orlici.example", Description = "www. in the text only")]
    [TestCase("<a href=\"https://www.orlici.example/akce\">www.orlici.example</a>", "www.orlici.example (https://www.orlici.example/akce)", Description = "another page: the address is worth saying")]
    [TestCase("<a href=\"https://a.example/x?a=1&amp;b=2\">Odkaz</a>", "Odkaz (https://a.example/x?a=1&b=2)")]
    [TestCase("<a href='https://a.example'>Odkaz</a>", "Odkaz (https://a.example)")]
    [TestCase("<a style=\"color:red\" target=\"_blank\" href=\"https://a.example\">Odkaz</a>", "Odkaz (https://a.example)")]
    [TestCase("<a href=\"https://a.example\"><strong>Tučný</strong> odkaz</a>", "Tučný odkaz (https://a.example)")]
    [TestCase("<a href=\"https://a.example\"></a>", "https://a.example", Description = "a link without a text is its address")]
    [TestCase("E: <a href=\"mailto:info@orlici.example\">info@orlici.example</a>", "E: info@orlici.example", Description = "the text of a mail link is the address")]
    [TestCase("<a href=\"mailto:info@orlici.example\">Napište nám</a>", "Napište nám")]
    [TestCase("<a href=\"mailto:info@orlici.example\"></a>", "info@orlici.example")]
    [TestCase("T: <a href=\"tel:+420777111222\">+420 777 111 222</a>", "T: +420 777 111 222")]
    [TestCase("<a href=\"/parent/applications/1\">Přihláška</a>", "Přihláška", Description = "a relative address means nothing in a text part")]
    [TestCase("<a href=\"ftp://a.example\">Soubor</a>", "Soubor")]
    [TestCase("<a href=\"javascript:alert(1)\">Klikni</a>", "Klikni")]
    [TestCase("<a>Bez adresy</a>", "Bez adresy")]
    public void HtmlToPlainText_ALinkReadsAsItsTextAndItsAddress(string html, string expected)
    {
        Assert.That(SmtpEmailSender.HtmlToPlainText(html), Is.EqualTo(expected));
    }

    [Test]
    public void HtmlToPlainText_ALinkWithAnUnbalancedTagInItsAddress_CannotStartATag()
    {
        var text = SmtpEmailSender.HtmlToPlainText("<a href=\"https://a.example/&lt;b&gt;x\">Odkaz</a> a <b>tučně</b>");

        Assert.That(text, Is.EqualTo("Odkaz (https://a.example/<b>x) a tučně"));
    }

    [Test]
    public void HtmlToPlainText_TheDefaultSignature_ReadsAsLines()
    {
        var html = "<div><hr style=\"border:0;border-top:1px solid #d1d5db;margin:24px 0 12px 0;\"><p><strong>Orlíci z. s.</strong></p><p>Hlavní 1, 110 00 Praha</p>" +
                   "<p>W: <a href=\"https://www.orlici.example\">www.orlici.example</a> | E: <a href=\"mailto:info@orlici.example\">info@orlici.example</a>" +
                   " | T: <a href=\"tel:+420777111222\">+420 777 111 222</a></p></div>";

        var lines = SmtpEmailSender.HtmlToPlainText(html).Split('\n');

        Assert.That(lines, Is.EqualTo(new[]
        {
            "---", "Orlíci z. s.", "Hlavní 1, 110 00 Praha",
            "W: www.orlici.example | E: info@orlici.example | T: +420 777 111 222"
        }));
    }

    #endregion

    #region HTML Email Template Structure Tests

    [Test]
    public void BuildMimeMessage_HtmlEmailTemplate_PreservesHtmlStructure()
    {
        var message = CreateValidMessage();
        message.Body = "<!DOCTYPE html><html><body><table><tr><td>" +
            "<h1>Camp Org</h1></td></tr><tr><td><p>Content</p></td></tr></table></body></html>";

        var mime = _sender.BuildMimeMessage(message);

        Assert.That(mime.HtmlBody, Does.StartWith("<!DOCTYPE html>"));
        Assert.That(mime.HtmlBody, Does.Contain("<h1>Camp Org</h1>"));
        Assert.That(mime.HtmlBody, Does.Contain("<p>Content</p>"));
    }

    [Test]
    public void BuildMimeMessage_HtmlEmailTemplate_GeneratesReadablePlainText()
    {
        var message = CreateValidMessage();
        message.Body = "<!DOCTYPE html><html><body>" +
            "<table><tr><td><h1>Tábor Slunce</h1></td></tr>" +
            "<tr><td><p>Dobrý den,</p><p>Vaše přihláška byla přijata.</p></td></tr>" +
            "<tr><td><p>E-mail: info@tabor.cz</p></td></tr></table></body></html>";

        var mime = _sender.BuildMimeMessage(message);

        Assert.That(mime.TextBody, Does.Contain("Tábor Slunce"));
        Assert.That(mime.TextBody, Does.Contain("Dobrý den,"));
        Assert.That(mime.TextBody, Does.Contain("Vaše přihláška byla přijata."));
        Assert.That(mime.TextBody, Does.Contain("info@tabor.cz"));
    }

    #endregion

    #region ReplyTo Tests

    [Test]
    public void BuildMimeMessage_WithReplyTo_SetsReplyToHeader()
    {
        var message = CreateValidMessage();
        message.ReplyTo = "organizer@tabor.cz";
        message.ReplyToName = "Tábor Slunce";

        var mime = _sender.BuildMimeMessage(message);

        Assert.That(mime.ReplyTo.Count, Is.EqualTo(1));
        var replyTo = mime.ReplyTo.Mailboxes.First();
        Assert.That(replyTo.Address, Is.EqualTo("organizer@tabor.cz"));
        Assert.That(replyTo.Name, Is.EqualTo("Tábor Slunce"));
    }

    [Test]
    public void BuildMimeMessage_WithReplyToNoName_UsesEmailAsName()
    {
        var message = CreateValidMessage();
        message.ReplyTo = "organizer@tabor.cz";
        message.ReplyToName = null;

        var mime = _sender.BuildMimeMessage(message);

        Assert.That(mime.ReplyTo.Count, Is.EqualTo(1));
        var replyTo = mime.ReplyTo.Mailboxes.First();
        Assert.That(replyTo.Address, Is.EqualTo("organizer@tabor.cz"));
        Assert.That(replyTo.Name, Is.EqualTo("organizer@tabor.cz"));
    }

    [Test]
    public void BuildMimeMessage_WithoutReplyTo_NoReplyToHeader()
    {
        var message = CreateValidMessage();
        message.ReplyTo = null;
        message.ReplyToName = null;

        var mime = _sender.BuildMimeMessage(message);

        Assert.That(mime.ReplyTo.Count, Is.EqualTo(0));
    }

    [Test]
    public void BuildMimeMessage_EmptyReplyTo_NoReplyToHeader()
    {
        var message = CreateValidMessage();
        message.ReplyTo = "";
        message.ReplyToName = "Some Name";

        var mime = _sender.BuildMimeMessage(message);

        Assert.That(mime.ReplyTo.Count, Is.EqualTo(0));
    }

    [Test]
    public void BuildMimeMessage_InvalidReplyTo_OmitsReplyToAndLogsWarningWithoutTheAddress()
    {
        // I4b-email#1: an invalid Reply-To must not make the e-mail undeliverable - the recipient still gets it.
        var message = CreateValidMessage();
        message.ReplyTo = "info@tabor,cz";
        message.ReplyToName = "Tábor Slunce";

        var mime = _sender.BuildMimeMessage(message);

        Assert.That(mime.ReplyTo.Count, Is.EqualTo(0));
        Assert.That(mime.To.Mailboxes.Single().Address, Is.EqualTo("test@example.com"));
        var expectedWarning =
            $"The Reply-To address of email {message.MessageId} is not a valid e-mail address, sending it without Reply-To";
        _mockLogger.Verify(
            x => x.Log(
                LogLevel.Warning,
                It.IsAny<EventId>(),
                It.Is<It.IsAnyType>((v, _) => v != null && v.ToString() == expectedWarning),
                It.IsAny<Exception?>(),
                It.IsAny<Func<It.IsAnyType, Exception?, string>>()),
            Times.Once);
        _mockLogger.Verify(
            x => x.Log(
                LogLevel.Warning,
                It.IsAny<EventId>(),
                It.IsAny<It.IsAnyType>(),
                It.IsAny<Exception?>(),
                It.IsAny<Func<It.IsAnyType, Exception?, string>>()),
            Times.Once);
    }

    [Test]
    public void BuildMimeMessage_WhitespaceReplyTo_NoReplyToHeader()
    {
        var message = CreateValidMessage();
        message.ReplyTo = "   ";
        message.ReplyToName = "Some Name";

        var mime = _sender.BuildMimeMessage(message);

        Assert.That(mime.ReplyTo.Count, Is.EqualTo(0));
    }

    #endregion

    #region Logging (B11/C13)

    private static void AssertNoPersonalDataBelowDebug(RecordingLogger<SmtpEmailSender> logger, EmailMessage message)
    {
        var informationAndUp = logger.Entries.Where(e => e.Level >= LogLevel.Information).Select(e => e.Message).ToList();
        Assert.That(informationAndUp, Is.Not.Empty);
        Assert.That(informationAndUp, Has.None.Contain(message.To).And.None.Contain(message.Subject),
            "the recipient address and the subject (camp name, application state) must not be logged at Information or above");
        Assert.That(informationAndUp, Has.Some.Contain(message.MessageId.ToString()).And.Some.Contain("t***@example.com"));
    }

    [Test]
    public async Task SendAsync_Sent_LogsMaskedRecipientWithoutSubjectAtInformation()
    {
        var logger = new RecordingLogger<SmtpEmailSender>();
        var sender = new SmtpEmailSender(Options.Create(_settings), logger, () => _mockSmtpClient.Object);
        var message = CreateValidMessage();

        await sender.SendAsync(message);

        AssertNoPersonalDataBelowDebug(logger, message);
    }

    #endregion

    #region Sender, threading and headers (D-088)

    private SmtpEmailSender SenderLogging(RecordingLogger<SmtpEmailSender> logger) =>
        new(Options.Create(_settings), logger, () => _mockSmtpClient.Object);

    // The sender is the one of the instance (Smtp:FromEmail, Smtp:FromName): the message carries no sender of its own, so nothing a message says
    // can make the platform send as another address. The organizer's own server has its own sender (OwnSmtpMailer).
    [Test]
    public void BuildMimeMessage_TheSender_IsTheOneOfTheInstance()
    {
        var logger = new RecordingLogger<SmtpEmailSender>();

        var mime = SenderLogging(logger).BuildMimeMessage(CreateValidMessage());

        var from = mime.From.Mailboxes.Single();
        Assert.Multiple(() =>
        {
            Assert.That(from.Address, Is.EqualTo("noreply@tabormat.cz"));
            Assert.That(from.Name, Is.EqualTo("Tábormat"));
            Assert.That(logger.At(LogLevel.Warning), Is.Empty);
        });
    }

    /// <summary>Sends <see cref="CreateValidMessage"/> through the SMTP of the instance without <c>Smtp:FromName</c> and returns the sender of what went out.</summary>
    private async Task<MailboxAddress> SenderWithoutFromNameAsync(IBrandingService? branding)
    {
        _settings.FromName = string.Empty;
        MimeMessage? sent = null;
        _mockSmtpClient.Setup(c => c.SendAsync(It.IsAny<MimeMessage>(), It.IsAny<CancellationToken>()))
            .Callback<MimeMessage, CancellationToken>((mime, _) => sent = mime)
            .ReturnsAsync((string?)null);

        await new SmtpEmailSender(Options.Create(_settings), _mockLogger.Object, () => _mockSmtpClient.Object, branding: branding).SendAsync(CreateValidMessage());

        return sent!.From.Mailboxes.Single();
    }

    // Without Smtp:FromName the parents read who writes to them: the organization of the instance, with its full name.
    [Test]
    public async Task SendAsync_WithoutFromName_TheSenderIsTheOrganizationOfTheInstance()
    {
        var branding = new Mock<IBrandingService>();
        branding.Setup(b => b.GetAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new BrandInfo("Oddíl Vlčata Jihlava", "Vlčata", null, null));

        var from = await SenderWithoutFromNameAsync(branding.Object);

        Assert.That((from.Name, from.Address), Is.EqualTo(("Oddíl Vlčata Jihlava", "noreply@tabormat.cz")));
    }

    [Test]
    public async Task SendAsync_WithoutFromNameOnAnInstanceWithoutABrand_TheSenderIsTheSoftware()
    {
        var branding = new Mock<IBrandingService>();
        branding.Setup(b => b.GetAsync(It.IsAny<CancellationToken>())).ReturnsAsync(BrandInfo.Neutral);

        Assert.That((await SenderWithoutFromNameAsync(branding.Object)).Name, Is.EqualTo("Tabormat"));
        Assert.That((await SenderWithoutFromNameAsync(null)).Name, Is.EqualTo("Tabormat"), "no brand service (the tests of the instance path)");
    }

    [Test]
    public async Task SendAsync_WithFromName_KeepsIt_AndLooksNoBrandUp()
    {
        var branding = new Mock<IBrandingService>(MockBehavior.Strict);
        MimeMessage? sent = null;
        _mockSmtpClient.Setup(c => c.SendAsync(It.IsAny<MimeMessage>(), It.IsAny<CancellationToken>()))
            .Callback<MimeMessage, CancellationToken>((mime, _) => sent = mime)
            .ReturnsAsync((string?)null);

        await new SmtpEmailSender(Options.Create(_settings), _mockLogger.Object, () => _mockSmtpClient.Object, branding: branding.Object).SendAsync(CreateValidMessage());

        Assert.That(sent!.From.Mailboxes.Single().Name, Is.EqualTo("Tábormat"));
    }

    [Test]
    public void BuildMimeMessage_MessageId_IsTheGuidAtTheDomainOfTheSender()
    {
        var message = CreateValidMessage();

        var mime = _sender.BuildMimeMessage(message);

        Assert.That(mime.MessageId, Is.EqualTo($"{message.MessageId:N}@tabormat.cz"));
    }

    [Test]
    public void BuildMimeMessage_FromEmailThatIsNotAnAddress_IsAConfigurationError_NotAFailedMessage()
    {
        _settings.FromEmail = "not an address";

        Assert.Throws<InvalidOperationException>(() => _sender.BuildMimeMessage(CreateValidMessage()));
    }

    [Test]
    public void BuildMimeMessage_InReplyToAndReferences_AreSetWithoutTheAngleBrackets()
    {
        var message = CreateValidMessage();
        message.InReplyTo = "<abc123@mail.example>";
        message.References = ["<root1@mail.example>", "abc123@mail.example"];

        var mime = _sender.BuildMimeMessage(message);

        Assert.That(mime.InReplyTo, Is.EqualTo("abc123@mail.example"));
        Assert.That(mime.References, Is.EqualTo(new[] { "root1@mail.example", "abc123@mail.example" }));
        Assert.That(mime.Headers[HeaderId.InReplyTo], Is.EqualTo("<abc123@mail.example>"));
    }

    [Test]
    public void BuildMimeMessage_InvalidMessageIdsOfTheThread_AreDroppedWithAWarning_TheMessageStillBuilds()
    {
        var logger = new RecordingLogger<SmtpEmailSender>();
        var message = CreateValidMessage();
        message.InReplyTo = "not a message id <";
        message.References = ["ok@mail.example", "bad id with spaces", "x@y.example\r\nBcc: spy@evil.example"];

        var mime = SenderLogging(logger).BuildMimeMessage(message);

        Assert.That(mime.InReplyTo, Is.Null);
        Assert.That(mime.References, Is.EqualTo(new[] { "ok@mail.example" }));
        Assert.That(mime.Bcc, Is.Empty);
        Assert.That(logger.At(LogLevel.Warning), Has.Exactly(3).Items);
        Assert.That(logger.At(LogLevel.Warning).Select(w => w.Message), Has.None.Contain("evil"));
    }

    [TestCase("abc123@mail.example", "abc123@mail.example")]
    [TestCase("<abc123@mail.example>", "abc123@mail.example")]
    [TestCase("  <CAE=abc+def_1@mail.gmail.com>  ", "CAE=abc+def_1@mail.gmail.com")]
    [TestCase("0102018f-aaaa-bbbb@eu-west-1.amazonses.com", "0102018f-aaaa-bbbb@eu-west-1.amazonses.com")]
    [TestCase("3f2504e04f8941d39a0c0305e82c3301@tabormat.cz", "3f2504e04f8941d39a0c0305e82c3301@tabormat.cz")]
    [TestCase("local@[192.0.2.1]", "local@[192.0.2.1]")]
    public void TryNormalizeMessageId_PlainIdAtHost_IsKeptWithoutTheBrackets(string value, string expected)
    {
        Assert.That(SmtpEmailSender.TryNormalizeMessageId(value, out var id), Is.True);
        Assert.That(id, Is.EqualTo(expected));
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("   ")]
    [TestCase("<>")]
    [TestCase("abc")]                                   // no host
    [TestCase("@host.example")]                         // no local part
    [TestCase("local@")]
    [TestCase("a@b@c")]
    [TestCase("a b@host.example")]
    [TestCase("a@host .example")]
    [TestCase("a@host.example\r\nBcc: x@y.cz")]
    [TestCase("a@host.example\nBcc: x@y.cz")]
    [TestCase("<a@host.example> <b@host.example>")]    // two ids in one value
    [TestCase("a(b)@host.example")]
    [TestCase("a\"b@host.example")]
    [TestCase("tábor@host.example")]
    public void TryNormalizeMessageId_AnythingElse_IsRefused(string? value)
    {
        Assert.That(SmtpEmailSender.TryNormalizeMessageId(value, out _), Is.False);
    }

    [Test]
    public void BuildMimeMessage_NoThread_HasNoInReplyToOrReferences()
    {
        var mime = _sender.BuildMimeMessage(CreateValidMessage());

        Assert.That(mime.InReplyTo, Is.Null);
        Assert.That(mime.References, Is.Empty);
    }

    [Test]
    public void BuildMimeMessage_AllowListedHeaders_AreCopied_OthersAreDropped()
    {
        var logger = new RecordingLogger<SmtpEmailSender>();
        var message = CreateValidMessage();
        message.Headers = new Dictionary<string, string>
        {
            ["Auto-Submitted"] = "auto-generated",
            ["X-Tabormat-Kind"] = "application-status",
            ["X-Other"] = "nope",
            ["Bcc"] = "spy@evil.example",
            ["X-Tabormat-Injected"] = "x\r\nBcc: spy@evil.example"
        };

        var mime = SenderLogging(logger).BuildMimeMessage(message);

        Assert.Multiple(() =>
        {
            Assert.That(mime.Headers["Auto-Submitted"], Is.EqualTo("auto-generated"));
            Assert.That(mime.Headers["X-Tabormat-Kind"], Is.EqualTo("application-status"));
            Assert.That(mime.Headers.Contains("X-Other"), Is.False);
            Assert.That(mime.Headers.Contains("X-Tabormat-Injected"), Is.False);
            Assert.That(mime.Bcc, Is.Empty);
            Assert.That(logger.At(LogLevel.Warning), Has.Exactly(3).Items);
        });
    }

    [TestCase("Auto-Submitted", "auto-replied", true)]
    [TestCase("auto-submitted", "auto-generated", true)]
    [TestCase("X-Tabormat-Kind", "x", true)]
    [TestCase("x-tabormat-anything", "x", true)]
    [TestCase("X-Tabormat-", "x", true)]
    [TestCase("X-Other", "x", false)]
    [TestCase("Subject", "x", false)]
    [TestCase("From", "x", false)]
    [TestCase("Reply-To", "x", false)]
    [TestCase("X-Tabormat-Bad Name", "x", false)]
    [TestCase("X-Tabormat-Bad:Name", "x", false)]
    [TestCase("X-Tabormat-Kind", "a\nb", false)]
    [TestCase("X-Tabormat-Kind", "a\rb", false)]
    [TestCase("Auto-Submitted", "x\r\nBcc: a@b.cz", false)]
    [TestCase("", "x", false)]
    [TestCase(null, "x", false)]
    [TestCase("X-Tabormat-Kind", null, false)]
    public void IsAllowedHeader_OnlyAutoSubmittedAndXTabormatOnOneLine(string? name, string? value, bool expected)
    {
        Assert.That(SmtpEmailSender.IsAllowedHeader(name, value), Is.EqualTo(expected));
    }

    // The replies go to the organizer (contact e-mail, or the address of his own mailbox), whatever the sender of the server is.
    [Test]
    public void BuildMimeMessage_ReplyTo_IsTheAddressOfTheOrganizerWithHisName()
    {
        var message = CreateValidMessage();
        message.ReplyTo = "info@orlici.example";
        message.ReplyToName = "Letní tábor – Orlíci";

        var mime = _sender.BuildMimeMessage(message);

        Assert.Multiple(() =>
        {
            Assert.That(mime.ReplyTo.Mailboxes.Single().Address, Is.EqualTo("info@orlici.example"));
            Assert.That(mime.ReplyTo.Mailboxes.Single().Name, Is.EqualTo("Letní tábor – Orlíci"));
            Assert.That(mime.From.Mailboxes.Single().Address, Is.EqualTo("noreply@tabormat.cz"), "the sender stays the one of the server");
        });
    }

    #endregion

    #region Helper Methods

    private static EmailMessage CreateValidMessage()
    {
        return new EmailMessage
        {
            MessageId = Guid.NewGuid(),
            To = "test@example.com",
            ToName = "Test User",
            Subject = "Test Subject",
            Body = "<p>Test body</p>",
            Attachments = new List<EmailAttachment>()
        };
    }

    #endregion
}
