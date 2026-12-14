using System.Net;
using System.Net.Sockets;
using System.Text;
using MailKit.Net.Smtp;
using Microsoft.Extensions.Options;
using Tabormat.Application.Models;
using Tabormat.Application.Security;
using Tabormat.Infrastructure.MailSending;
using Tabormat.Application.Settings;
using Tabormat.Tests.MailSecurity;
using Tabormat.Tests.TestDoubles;

namespace Tabormat.Tests.MailSending;

/// <summary>
/// The own SMTP of an organizer through the real MailKit client (<see cref="SmtpClientWrapper"/>) against scripted SMTP servers on the
/// loopback: the organizer's server and the one of the instance. What the library really throws decides the category of a failure and whether a
/// refusal is the recipient's or the server's, so it is tested against the library and not against a mock of it.
/// Run twice, against a bare server and against one with the extensions of a real one (<c>PIPELINING</c> changes the path of a refusal).
/// </summary>
[TestFixture(false)]
[TestFixture(true)]
public class OwnSmtpRealClientTests(bool extendedServer)
{
    private const string Password = "S3cret-Passw0rd-ZZ";
    private static readonly string Key = Convert.ToBase64String(Enumerable.Repeat((byte)5, 32).ToArray());

    private string[] Extensions => extendedServer ? ["PIPELINING", "8BITMIME", "SIZE 10485760", "ENHANCEDSTATUSCODES"] : [];

    private ScriptedSmtpServer Server(Action<ScriptedSmtpServerOptions>? configure = null)
    {
        var options = new ScriptedSmtpServerOptions();
        configure?.Invoke(options);
        return new ScriptedSmtpServer
        {
            Extensions = Extensions,
            AdvertiseAuth = options.AdvertiseAuth,
            AuthReply = options.AuthReply,
            MailFromReply = options.MailFromReply,
            RcptToReply = options.RcptToReply,
            EndOfDataReply = options.EndOfDataReply
        };
    }

    /// <summary>The server settings of a test server that is not an organizer's: AUTH offered, everything accepted.</summary>
    private sealed class ScriptedSmtpServerOptions
    {
        public bool AdvertiseAuth { get; set; } = true;
        public string AuthReply { get; set; } = "235 2.7.0 Authentication successful";
        public string MailFromReply { get; set; } = "250 2.1.0 OK";
        public string RcptToReply { get; set; } = "250 2.1.5 OK";
        public string EndOfDataReply { get; set; } = "250 2.0.0 OK queued";
    }

    private static async Task<EmailSendException> FailureAsync(Rig rig, EmailMessage message) =>
        (await Assert.CatchAsync<EmailSendException>(() => rig.Sender.SendAsync(message)))!;

    private sealed class Rig
    {
        public required SmtpEmailSender Sender { get; init; }
        public required SecretProtector Secrets { get; init; }
        public required OwnSmtpCircuitBreaker Breaker { get; init; }
        public required RecordingLogger<OwnSmtpMailer> MailerLog { get; init; }

        public EmailMessage NewMessage(int ownPort, string host = "127.0.0.1", EmailTransportSecurity security = EmailTransportSecurity.StartTls) => new()
        {
            MessageId = Guid.Parse("11111111-2222-3333-4444-555555555555"),
            To = "rodic@example.com",
            ToName = "Rodič",
            Subject = "Přihláška přijata",
            Body = "<p>Dobrý den</p>",
            Transport = new EmailTransport
            {
                Host = host,
                Port = ownPort,
                Security = security,
                Username = "tabor@example.cz",
                PasswordCipher = Secrets.Encrypt(Password),
                FromEmail = "tabor@example.cz",
                FromName = "Tábor Slunce"
            }
        };
    }

    /// <param name="policy">null = the real policy with the dev relaxation (loopback, no TLS), as in the E2E stack.</param>
    private static Rig CreateRig(int instancePort, IExternalMailHostPolicy? policy = null)
    {
        var secrets = new SecretProtector(Options.Create(new MailSecretsSettings { Key = Key }));
        var settings = Options.Create(new OwnSmtpSettings { TimeoutSeconds = 10, TotalTimeoutSeconds = 30 });
        var breaker = new OwnSmtpCircuitBreaker(TimeProvider.System, settings);
        var mailerLog = new RecordingLogger<OwnSmtpMailer>();
        policy ??= new ExternalMailHostPolicy(new FakeMailHostResolver(), Options.Create(new MailSecuritySettings { AllowPrivateHosts = true }));
        var mailer = new OwnSmtpMailer(settings, policy, secrets, breaker, () => new SmtpClientWrapper(), mailerLog);
        var sender = new SmtpEmailSender(
            Options.Create(new SmtpSettings
            {
                Host = "127.0.0.1", Port = instancePort, UseSsl = false, FromEmail = "noreply@tabormat.cz", FromName = "Tábormat", TimeoutSeconds = 10
            }), new RecordingLogger<SmtpEmailSender>(), () => new SmtpClientWrapper(), mailer);
        return new Rig { Sender = sender, Secrets = secrets, Breaker = breaker, MailerLog = mailerLog };
    }

    // ===== the organizer's server works =====

    [Test]
    public async Task OwnServerAccepts_TheMessageGoesThereWithTheLoginAndNotToTheInstanceServer()
    {
        await using var own = Server(o => o.EndOfDataReply = "250 Ok 0102018e1b2c3d4e-000000");
        await using var instance = Server();
        var rig = CreateRig(instance.Port);

        var result = await rig.Sender.SendAsync(rig.NewMessage(own.Port));

        var commands = own.Commands;
        var auth = commands.Single(c => c.StartsWith("AUTH PLAIN", StringComparison.Ordinal));
        Assert.Multiple(() =>
        {
            Assert.That(result, Is.EqualTo(new EmailSendResult(EmailRoute.OwnSmtp, "0102018e1b2c3d4e-000000")));
            Assert.That(Encoding.UTF8.GetString(Convert.FromBase64String(auth["AUTH PLAIN ".Length..])), Is.EqualTo($"\0tabor@example.cz\0{Password}"));
            Assert.That(commands, Has.One.StartWith("MAIL FROM:<tabor@example.cz>"), "the envelope sender is the organizer's address");
            Assert.That(commands, Has.One.EqualTo("RCPT TO:<rodic@example.com>"));
            Assert.That(own.ReceivedData, Does.Contain("Message-Id: <11111111222233334444555555555555@example.cz>"));
            Assert.That(own.ReceivedData, Does.Contain("<tabor@example.cz>"), "the From header is the organizer's address");
            Assert.That(instance.Commands, Is.Empty, "the instance server was not even connected");
        });
    }

    // ===== the organizer's server fails: the e-mail fails with the cause, no other server sends it =====

    [Test]
    public async Task OwnServerRefusesTheLogin_TheEmailFails_AndNoMessageReachedAnyServer()
    {
        await using var own = Server(o => o.AuthReply = "535 5.7.8 Authentication credentials invalid");
        await using var instance = Server();
        var rig = CreateRig(instance.Port);

        var thrown = await FailureAsync(rig, rig.NewMessage(own.Port));

        Assert.Multiple(() =>
        {
            Assert.That(thrown.Category, Is.EqualTo(EmailEventCategories.AuthenticationFailed));
            Assert.That(own.Commands, Has.None.StartWith("MAIL FROM"));
            Assert.That(instance.Commands, Is.Empty, "the organizer's password never reaches the server of the instance, nor does the e-mail");
        });
    }

    [Test]
    public async Task OwnServerHasNoAuthentication_ButALoginIsSet_TheEmailFails()
    {
        await using var own = Server(o => o.AdvertiseAuth = false);
        await using var instance = Server();
        var rig = CreateRig(instance.Port);

        var thrown = await FailureAsync(rig, rig.NewMessage(own.Port));

        Assert.Multiple(() =>
        {
            Assert.That(thrown.Category, Is.EqualTo(EmailEventCategories.AuthenticationFailed));
            Assert.That(own.Commands, Has.None.StartWith("MAIL FROM"));
            Assert.That(instance.Commands, Is.Empty);
        });
    }

    [Test]
    public async Task OwnServerRefusesTheSender_TheEmailFails()
    {
        await using var own = Server(o => o.MailFromReply = "550 5.7.1 Sender address rejected: not owned by user");
        await using var instance = Server();
        var rig = CreateRig(instance.Port);

        var thrown = await FailureAsync(rig, rig.NewMessage(own.Port));

        Assert.That(thrown.Category, Is.EqualTo(EmailEventCategories.ServerRejected));
        Assert.That(instance.Commands, Is.Empty);
    }

    [Test]
    public async Task OwnServerRefusesTheMessage_TheEmailFails_AndIsNotPermanent()
    {
        await using var own = Server(o => o.EndOfDataReply = "554 5.6.0 Message content rejected");
        await using var instance = Server();
        var rig = CreateRig(instance.Port);

        var thrown = await FailureAsync(rig, rig.NewMessage(own.Port));

        Assert.Multiple(() =>
        {
            Assert.That(thrown.Category, Is.EqualTo(EmailEventCategories.ServerRejected));
            Assert.That(EmailSendFailures.IsPermanent(thrown), Is.False, "the organizer's server is at fault, it may be fixed");
            Assert.That(instance.Commands, Is.Empty);
        });
    }

    [Test]
    public async Task OwnServerNotListening_TheEmailFails_AsConnectionFailed()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var closedPort = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        await using var instance = Server();
        var rig = CreateRig(instance.Port);

        var thrown = await FailureAsync(rig, rig.NewMessage(closedPort));

        Assert.Multiple(() =>
        {
            Assert.That(thrown.Category, Is.EqualTo(EmailEventCategories.ConnectionFailed));
            Assert.That(instance.Commands, Is.Empty);
        });
    }

    // TLS is required: against the real policy (no relaxation) a server that does not offer STARTTLS fails the attempt BEFORE the password
    // is sent, so the login never goes out in the clear.
    [Test]
    public async Task StartTlsRequired_ServerWithoutIt_FailsBeforeTheLogin_AndThePasswordIsNeverSent()
    {
        await using var own = Server();
        await using var instance = Server();
        var rig = CreateRig(instance.Port, new OwnSmtpMailerTests.FakePolicy(own.Port) { Relaxed = false });

        var thrown = await FailureAsync(rig, rig.NewMessage(own.Port, "smtp.example.cz"));

        Assert.Multiple(() =>
        {
            Assert.That(thrown.Category, Is.EqualTo(EmailEventCategories.TlsFailed));
            Assert.That(own.Commands, Has.None.StartWith("AUTH"), "no login without TLS");
            Assert.That(own.Commands, Has.None.StartWith("MAIL FROM"));
            Assert.That(instance.Commands, Is.Empty);
        });
    }

    // TLS from the first byte against a server that speaks plain SMTP: the handshake fails, nothing about the organizer's login is sent.
    [Test]
    public async Task SslOnConnect_AgainstAPlainServer_FailsTheHandshake_AndThePasswordIsNeverSent()
    {
        await using var own = Server();
        await using var instance = Server();
        var rig = CreateRig(instance.Port, new OwnSmtpMailerTests.FakePolicy(own.Port) { Relaxed = false });

        var thrown = await FailureAsync(rig, rig.NewMessage(own.Port, "smtp.example.cz", EmailTransportSecurity.SslOnConnect));

        Assert.Multiple(() =>
        {
            Assert.That(thrown.Category, Is.EqualTo(EmailEventCategories.TlsFailed), "the handshake of a server that does not do TLS");
            Assert.That(own.Commands, Has.None.StartWith("AUTH"));
            Assert.That(instance.Commands, Is.Empty);
        });
    }

    // The relaxation (dev, E2E): a server without TLS is used as it is, as the test mail servers of the stack are.
    [Test]
    public async Task DevRelaxation_ServerWithoutStartTls_IsUsedWithoutIt()
    {
        await using var own = Server();
        await using var instance = Server();
        var rig = CreateRig(instance.Port);

        var result = await rig.Sender.SendAsync(rig.NewMessage(own.Port));

        Assert.That(result.Route, Is.EqualTo(EmailRoute.OwnSmtp));
        Assert.That(instance.Commands, Is.Empty);
    }

    // The real policy keeps the instance's own network out: 127.0.0.1 is refused without the relaxation, nothing connects.
    [Test]
    public async Task StrictPolicy_RefusesTheLoopback_TheEmailFails_AndNothingConnects()
    {
        await using var own = Server();
        await using var instance = Server();
        var strict = new ExternalMailHostPolicy(new FakeMailHostResolver(), Options.Create(new MailSecuritySettings { AllowPrivateHosts = false }));
        var rig = CreateRig(instance.Port, strict);

        var thrown = await FailureAsync(rig, rig.NewMessage(587));

        Assert.Multiple(() =>
        {
            Assert.That(thrown.Category, Is.EqualTo(EmailEventCategories.HostNotAllowed));
            Assert.That(own.Commands, Is.Empty);
            Assert.That(instance.Commands, Is.Empty);
        });
    }

    // ===== the recipient's refusal and the server's policy =====

    // The real exception of a refused recipient: the dispatcher classifies it (5xx permanent -> failed, 4xx temporary -> tried again), no other server is tried.
    [TestCase("550 5.1.1 No such user", true)]
    [TestCase("553 5.1.3 Mailbox name not allowed", true)]
    [TestCase("450 4.2.1 Mailbox busy, try later", false)]
    public async Task OwnServerRefusesTheRecipient_ThrowsToTheDispatcher_AndNoOtherServerIsTried(string reply, bool permanent)
    {
        await using var own = Server(o => o.RcptToReply = reply);
        await using var instance = Server();
        var rig = CreateRig(instance.Port);

        var ex = (await Assert.ThrowsAsync<SmtpCommandException>(() => rig.Sender.SendAsync(rig.NewMessage(own.Port))))!;

        Assert.Multiple(() =>
        {
            Assert.That(ex.ErrorCode, Is.EqualTo(SmtpErrorCode.RecipientNotAccepted));
            Assert.That(OwnSmtpMailer.IsRecipientRefusal(ex), Is.True);
            Assert.That(EmailSendFailures.IsPermanent(ex), Is.EqualTo(permanent));
            Assert.That(instance.Commands, Is.Empty);
            Assert.That(rig.Breaker.TryEnter(OwnSmtpCircuitBreaker.KeyFor("127.0.0.1", own.Port, "tabor@example.cz")).Allowed, Is.True, "the server works");
        });
    }

    // The text of the refusal really reaches the exception (the policy test reads it), also with PIPELINING.
    [TestCase("550 5.7.1 Relaying denied")]
    [TestCase("554 5.7.1 <rodic@example.com>: Relay access denied")]
    [TestCase("450 4.7.1 Greylisted, try again later")]
    public async Task OwnServerRefusesTheRecipientByAPolicy_TheEmailFails_AsTheServersFault(string reply)
    {
        await using var own = Server(o => o.RcptToReply = reply);
        await using var instance = Server();
        var rig = CreateRig(instance.Port);

        var thrown = await FailureAsync(rig, rig.NewMessage(own.Port));

        Assert.Multiple(() =>
        {
            Assert.That(thrown.Category, Is.EqualTo(EmailEventCategories.ServerRejected));
            Assert.That(EmailSendFailures.IsPermanent(thrown), Is.False);
            Assert.That(instance.Commands, Is.Empty);
        });
    }

    // ===== the log =====

    [Test]
    public async Task WhatTheOwnServerAnswers_IsNotWrittenToTheLog()
    {
        await using var own = Server(o => o.AuthReply = $"535 5.7.8 Authentication failed for tabor@example.cz ({Password})");
        await using var instance = Server();
        var rig = CreateRig(instance.Port);

        await FailureAsync(rig, rig.NewMessage(own.Port));

        var logged = rig.MailerLog.Entries.Select(e => e.Message + (e.Exception?.ToString() ?? string.Empty)).ToList();
        Assert.Multiple(() =>
        {
            Assert.That(logged, Is.Not.Empty);
            Assert.That(logged, Has.None.Contain(Password));
            Assert.That(logged, Has.None.Contain("tabor@example.cz"));
            Assert.That(logged, Has.Some.Contain("AuthenticationFailed"));
        });
    }
}
