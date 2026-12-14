using System.Net;
using System.Net.Sockets;
using System.Text;
using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Hosting.Internal;
using Microsoft.Extensions.Options;
using Tabormat.Application.Models;
using Tabormat.Infrastructure.MailSending;
using Tabormat.Application.Settings;
using Tabormat.Tests.TestDoubles;

namespace Tabormat.Tests.MailSending;

/// <summary>
/// The real MailKit client (<see cref="SmtpClientWrapper"/> inside <see cref="SmtpEmailSender"/>) against a scripted SMTP server:
/// what the library really sends and throws, and how <see cref="EmailSendFailures.IsPermanent"/> classifies it
/// (permanent = the e-mail fails at once, otherwise it is tried again). Written for the MailKit 5 upgrade (E2a); the other tests mock the wrapper.
/// Everything runs twice: against a bare server and against one that advertises the extensions of a real one (<c>PIPELINING</c>
/// makes the client send MAIL, RCPT and DATA before it reads the replies, which is another code path for a rejection).
/// </summary>
[TestFixture(false)]
[TestFixture(true)]
public class SmtpRealClientTests(bool extendedServer)
{
    private string[] Extensions => extendedServer ? ["PIPELINING", "8BITMIME", "SIZE 10485760", "ENHANCEDSTATUSCODES"] : [];

    private static EmailMessage Message(string to = "rodic@example.com") => new()
    {
        MessageId = Guid.Parse("11111111-2222-3333-4444-555555555555"),
        To = to,
        ToName = "Rodič",
        Subject = "Přihláška přijata",
        Body = "<p>Dobrý den</p>"
    };

    // The scripted server has no TLS, like Mailpit of a local stack: only a local environment sends through it (the test below is the other side).
    private static SmtpEmailSender Sender(int port, string username = "", string password = "", string environment = "Development") =>
        new(Options.Create(new SmtpSettings
        {
            Host = "127.0.0.1",
            Port = port,
            UseSsl = false,
            Username = username,
            Password = password,
            FromEmail = "noreply@tabormat.cz",
            FromName = "Tábormat",
            TimeoutSeconds = 10
        }), new RecordingLogger<SmtpEmailSender>(), () => new SmtpClientWrapper(), environment: new HostingEnvironment { EnvironmentName = environment });

    // Smtp:UseSsl=false used to send "with STARTTLS when the server offers it": a server without STARTTLS (or a man in the middle that strips the offer)
    // got the password and the e-mail in plain text. Outside the local environments the sender requires STARTTLS and says nothing to such a server.
    [TestCase("Production")]
    [TestCase("Staging")]
    public async Task Send_ToAServerWithoutStartTls_OutsideALocalEnvironment_SendsNothingAndNoPassword(string environment)
    {
        await using var server = new ScriptedSmtpServer { AdvertiseAuth = true, Extensions = Extensions };

        await Assert.ThrowsAsync<NotSupportedException>(async () =>
            await Sender(server.Port, "platform-user", "platform-pass", environment).SendAsync(Message()));

        Assert.That(server.Commands, Has.None.StartWith("AUTH").And.None.StartWith("MAIL FROM").And.None.StartWith("RCPT"));
    }

    [Test]
    public async Task Send_Accepted_DeliversTheEnvelopeAndTheMessageAndQuits()
    {
        await using var server = new ScriptedSmtpServer { Extensions = Extensions };
        var message = Message();
        message.InReplyTo = "<abc123@mail.example>";
        message.References = ["<root1@mail.example>"];
        message.ReplyTo = "organizator@example.cz";

        await Sender(server.Port).SendAsync(message);

        var commands = server.Commands;
        Assert.That(commands, Has.One.StartWith("MAIL FROM:<noreply@tabormat.cz>"));
        Assert.That(commands, Has.One.EqualTo("RCPT TO:<rodic@example.com>"));
        Assert.That(commands.Last(), Is.EqualTo("QUIT"));
        Assert.That(server.ReceivedData, Does.Contain("Message-Id: <11111111222233334444555555555555@tabormat.cz>"));
        Assert.That(server.ReceivedData, Does.Contain("In-Reply-To: <abc123@mail.example>"));
        Assert.That(server.ReceivedData, Does.Contain("References: <root1@mail.example>"));
        Assert.That(server.ReceivedData, Does.Contain("<organizator@example.cz>"));
    }

    [Test]
    public async Task Send_WithCredentials_AuthenticatesBeforeTheEnvelope()
    {
        await using var server = new ScriptedSmtpServer { AdvertiseAuth = true, Extensions = Extensions };

        await Sender(server.Port, "ses-user", "ses-secret").SendAsync(Message());

        var commands = server.Commands.ToList();
        var auth = commands.FindIndex(c => c.StartsWith("AUTH PLAIN", StringComparison.Ordinal));
        Assert.That(auth, Is.GreaterThanOrEqualTo(0), "the client authenticates with the credentials from the settings");
        Assert.That(commands.FindIndex(c => c.StartsWith("MAIL FROM", StringComparison.Ordinal)), Is.GreaterThan(auth));
        var initialResponse = commands[auth]["AUTH PLAIN ".Length..];
        Assert.That(Encoding.UTF8.GetString(Convert.FromBase64String(initialResponse)), Is.EqualTo("\0ses-user\0ses-secret"));
    }

    // Rejected recipient or message: the client throws (it does not return the rejected recipient in the SendResult, which would be
    // logged as sent), with the error code and status code IsPermanentFailure looks at. Only a 5xx of the recipient or the message
    // is permanent.
    [TestCase("RCPT", "550 5.1.1 No such user", SmtpErrorCode.RecipientNotAccepted, SmtpStatusCode.MailboxUnavailable, true)]
    [TestCase("RCPT", "553 5.1.3 Mailbox name not allowed", SmtpErrorCode.RecipientNotAccepted, SmtpStatusCode.MailboxNameNotAllowed, true)]
    [TestCase("RCPT", "450 4.2.1 Mailbox busy, try later", SmtpErrorCode.RecipientNotAccepted, SmtpStatusCode.MailboxBusy, false)]
    [TestCase("EOD", "554 5.6.0 Transaction failed", SmtpErrorCode.MessageNotAccepted, SmtpStatusCode.TransactionFailed, true)]
    [TestCase("EOD", "552 5.3.4 Message too big", SmtpErrorCode.MessageNotAccepted, SmtpStatusCode.ExceededStorageAllocation, true)]
    [TestCase("EOD", "451 4.3.0 Local error in processing", SmtpErrorCode.MessageNotAccepted, SmtpStatusCode.ErrorInProcessing, false)]
    [TestCase("MAIL", "550 5.7.1 Sender not accepted", SmtpErrorCode.SenderNotAccepted, SmtpStatusCode.MailboxUnavailable, false)]
    public async Task Send_RejectedByTheServer_ThrowsSmtpCommandExceptionClassifiedByItsCodes(
        string command, string reply, SmtpErrorCode errorCode, SmtpStatusCode statusCode, bool permanent)
    {
        await using var server = new ScriptedSmtpServer
        {
            Extensions = Extensions,
            RcptToReply = command == "RCPT" ? reply : "250 OK",
            EndOfDataReply = command == "EOD" ? reply : "250 OK",
            MailFromReply = command == "MAIL" ? reply : "250 OK"
        };

        var ex = (await Assert.ThrowsAsync<SmtpCommandException>(() => Sender(server.Port).SendAsync(Message())))!;

        Assert.That(ex.ErrorCode, Is.EqualTo(errorCode));
        Assert.That(ex.StatusCode, Is.EqualTo(statusCode));
        Assert.That(EmailSendFailures.IsPermanent(ex), Is.EqualTo(permanent));
    }

    [Test]
    public async Task Send_ServerDemandsAuthentication530_IsNotPermanent()
    {
        await using var server = new ScriptedSmtpServer { Extensions = Extensions, MailFromReply = "530 5.7.0 Authentication required" };

        var ex = (await Assert.CatchAsync(() => Sender(server.Port).SendAsync(Message())))!;

        // 5.x throws SmtpServiceNotAuthenticatedException for the 530 (4.x a ServiceNotAuthenticatedException); both are one family.
        Assert.That(ex, Is.InstanceOf<ServiceNotAuthenticatedException>());
        Assert.That(EmailSendFailures.IsPermanent(ex), Is.False, "a configuration error: the e-mail is retried once it is fixed");
    }

    [Test]
    public async Task Send_CredentialsRefused535_IsNotPermanent()
    {
        await using var server = new ScriptedSmtpServer
        {
            Extensions = Extensions, AdvertiseAuth = true, AuthReply = "535 5.7.8 Authentication credentials invalid"
        };

        var ex = (await Assert.ThrowsAsync<AuthenticationException>(() => Sender(server.Port, "ses-user", "wrong").SendAsync(Message())))!;

        Assert.That(EmailSendFailures.IsPermanent(ex), Is.False, "a configuration error: the e-mail is retried once it is fixed");
        Assert.That(server.Commands, Has.None.StartWith("MAIL FROM"));
    }

    [Test]
    public async Task Send_ServerNotListening_IsNotPermanent()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var closedPort = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();

        var ex = (await Assert.CatchAsync(() => Sender(closedPort).SendAsync(Message())))!;

        Assert.That(EmailSendFailures.IsPermanent(ex), Is.False, "an outage is retried");
    }

    // A recipient with a non-ASCII address (MimeKit 5 changed the handling of internationalized domains; the envelope was the same
    // with 4.18.2): the domain goes out as the A-label unless the server advertises SMTPUTF8, a non-ASCII local part goes out as it is
    // (MailKit asks for SMTPUTF8 only when the server offers it), and the To header always carries the A-label.
    [TestCase("rodic@bücher.example", false, "RCPT TO:<rodic@xn--bcher-kva.example>")]
    [TestCase("rodic@bücher.example", true, "RCPT TO:<rodic@bücher.example>")]
    [TestCase("rodič@example.com", false, "RCPT TO:<rodič@example.com>")]
    [TestCase("rodič@example.com", true, "RCPT TO:<rodič@example.com>")]
    public async Task Send_NonAsciiRecipient_IsSentWithTheEnvelopeAsBefore(string to, bool smtpUtf8, string expectedRcpt)
    {
        await using var server = new ScriptedSmtpServer { Extensions = smtpUtf8 ? [.. Extensions, "SMTPUTF8"] : Extensions };

        await Sender(server.Port).SendAsync(Message(to));

        var commands = server.Commands;
        Assert.That(commands, Has.One.EqualTo(expectedRcpt));
        Assert.That(commands.Single(c => c.StartsWith("MAIL FROM", StringComparison.Ordinal)).Contains("SMTPUTF8"), Is.EqualTo(smtpUtf8));
        Assert.That(server.ReceivedData, Does.Contain(to.Contains("bücher") ? "<rodic@xn--bcher-kva.example>" : $"<{to}>"));
    }
}
