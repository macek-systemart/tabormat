using System.Net;
using System.Net.Sockets;
using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using Tabormat.Application.Models;
using Tabormat.Application.Security;
using Tabormat.Application.Settings;
using Tabormat.Infrastructure.Services;
using Tabormat.Shared.Enums;
using Tabormat.Tests.TestDoubles;

using SendingMailer = Tabormat.Infrastructure.MailSending.OwnSmtpMailer;

namespace Tabormat.Tests.Infrastructure;

/// <summary>
/// The test of an organizer's own SMTP server (D-097) with the real MailKit client against a scripted server on the loopback: what a passed test
/// sends, which category each failure gets, that the password never travels without TLS and that nothing the server says leaves the tester.
/// </summary>
[TestFixture]
public class MailKitOwnSmtpTesterTests
{
    private const string Password = "S3cret-Passw0rd-ZZ";
    private const string ServerText = "secret-banner-ZZ internal-host.victim.test";

    private RecordingLogger<MailKitOwnSmtpTester> _log = null!;

    [SetUp]
    public void SetUp() => _log = new RecordingLogger<MailKitOwnSmtpTester>();

    /// <summary>The guard as the dev and e2e stack run it: loopback servers are allowed and a server without TLS is let through.</summary>
    private MailKitOwnSmtpTester Relaxed() =>
        new(new ExternalMailHostPolicy(new DnsMailHostResolver(), Options.Create(new MailSecuritySettings { AllowPrivateHosts = true })), _log);

    /// <summary>The guard of production (TLS is required) pointed at a loopback server, so a server without TLS can be tried against it.</summary>
    private MailKitOwnSmtpTester Strict(int port)
    {
        var policy = new Mock<IExternalMailHostPolicy>();
        policy.SetupGet(p => p.IsRelaxed).Returns(false);
        policy.Setup(p => p.ValidateAsync(It.IsAny<string>(), It.IsAny<int>(), MailProtocol.Smtp, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ValidatedMailEndpoint("127.0.0.1", port, [IPAddress.Loopback]));
        return new MailKitOwnSmtpTester(policy.Object, _log);
    }

    private static OwnSmtpTestRequest Request(int port, string? username = "tabor@orlici.example", string host = "127.0.0.1",
        OwnSmtpSecurity security = OwnSmtpSecurity.StartTls) => new()
    {
        Host = host,
        Port = port,
        Security = security,
        Username = username,
        Password = username is null ? null : Password,
        FromEmail = "tabor@orlici.example",
        FromName = "Tábor Slunce",
        Recipient = "info@orlici.example"
    };

    [Test]
    public async Task ADeliveredTestMessage_PassesTheTest_FromTheOwnAddress_ToTheRecipient()
    {
        await using var server = new ScriptedSmtpServer { AdvertiseAuth = true };

        var result = await Relaxed().TestAsync(Request(server.Port));

        Assert.That(result, Is.EqualTo(OwnSmtpTestResult.Passed));
        Assert.Multiple(() =>
        {
            Assert.That(server.Commands, Has.Some.StartsWith("AUTH PLAIN"));
            Assert.That(server.Commands, Has.Some.EqualTo("MAIL FROM:<tabor@orlici.example>"));
            Assert.That(server.Commands, Has.Some.EqualTo("RCPT TO:<info@orlici.example>"));
            Assert.That(server.ReceivedData, Does.Contain("From: ").And.Contain("tabor@orlici.example"));
            Assert.That(server.ReceivedData, Does.Contain("To: info@orlici.example"));
            Assert.That(server.ReceivedData, Does.Contain("Auto-Submitted: auto-generated"));
        });
    }

    [Test]
    public async Task AServerWithoutALogin_PassesWithoutAuthenticating()
    {
        await using var server = new ScriptedSmtpServer();

        var result = await Relaxed().TestAsync(Request(server.Port, username: null));

        Assert.That(result.Success, Is.True);
        Assert.That(server.Commands, Has.None.StartsWith("AUTH"));
    }

    [Test]
    public async Task ARefusedLogin_IsAuthenticationFailed()
    {
        await using var server = new ScriptedSmtpServer { AdvertiseAuth = true, AuthReply = $"535 5.7.8 {ServerText}" };

        var result = await Relaxed().TestAsync(Request(server.Port));

        Assert.That(result, Is.EqualTo(OwnSmtpTestResult.Failed(EmailEventCategories.AuthenticationFailed)));
    }

    [Test]
    public async Task ALoginOnAServerThatOffersNone_IsAuthenticationFailed()
    {
        await using var server = new ScriptedSmtpServer { AdvertiseAuth = false };

        var result = await Relaxed().TestAsync(Request(server.Port));

        Assert.That(result, Is.EqualTo(OwnSmtpTestResult.Failed(EmailEventCategories.AuthenticationFailed)));
    }

    [Test]
    public async Task ARefusedSender_IsServerRejected()
    {
        await using var server = new ScriptedSmtpServer { MailFromReply = $"550 5.7.1 {ServerText}" };

        var result = await Relaxed().TestAsync(Request(server.Port, username: null));

        Assert.That(result, Is.EqualTo(OwnSmtpTestResult.Failed(EmailEventCategories.ServerRejected)));
    }

    [Test]
    public async Task ARefusedRecipient_IsServerRejected()
    {
        await using var server = new ScriptedSmtpServer { RcptToReply = $"550 5.1.1 {ServerText}" };

        var result = await Relaxed().TestAsync(Request(server.Port, username: null));

        Assert.That(result, Is.EqualTo(OwnSmtpTestResult.Failed(EmailEventCategories.ServerRejected)));
    }

    [Test]
    public async Task ANoServerOnThePort_IsConnectionFailed()
    {
        var closedPort = FreePort();

        var result = await Relaxed().TestAsync(Request(closedPort, username: null));

        Assert.That(result, Is.EqualTo(OwnSmtpTestResult.Failed(EmailEventCategories.ConnectionFailed)));
    }

    [Test]
    public async Task AServerWithoutTls_IsTlsFailed_AndTheLoginNeverLeaves()
    {
        await using var server = new ScriptedSmtpServer { AdvertiseAuth = true };

        var result = await Strict(server.Port).TestAsync(Request(server.Port));

        Assert.That(result, Is.EqualTo(OwnSmtpTestResult.Failed(EmailEventCategories.TlsFailed)));
        Assert.That(server.Commands, Has.None.StartsWith("AUTH"), "the password must not be sent without TLS");
        Assert.That(string.Join('\n', server.Commands), Does.Not.Contain(Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(Password))));
    }

    [Test]
    public async Task SslOnConnectAgainstAServerThatSpeaksPlainSmtp_IsTlsFailed()
    {
        await using var server = new ScriptedSmtpServer { AdvertiseAuth = true };

        var result = await Relaxed().TestAsync(Request(server.Port, security: OwnSmtpSecurity.SslOnConnect));

        Assert.That(result.Success, Is.False);
        Assert.That(result.Category, Is.AnyOf(EmailEventCategories.TlsFailed, EmailEventCategories.ConnectionFailed, EmailEventCategories.Timeout));
        Assert.That(server.Commands, Has.None.StartsWith("AUTH"));
    }

    [TestCase("localhost")]
    [TestCase("127.0.0.1")]
    [TestCase("169.254.169.254")]
    [TestCase("10.0.0.5")]
    public async Task APrivateHost_UnderTheGuardOfProduction_IsHostNotAllowed_AndNoConnectionIsMade(string host)
    {
        await using var server = new ScriptedSmtpServer();
        var production = new MailKitOwnSmtpTester(
            new ExternalMailHostPolicy(new DnsMailHostResolver(), Options.Create(new MailSecuritySettings())), _log);

        var result = await production.TestAsync(Request(587, username: null, host: host));
        var onTheServersPort = await production.TestAsync(Request(server.Port, username: null, host: host));

        Assert.Multiple(() =>
        {
            Assert.That(result, Is.EqualTo(OwnSmtpTestResult.Failed(EmailEventCategories.HostNotAllowed)));
            Assert.That(onTheServersPort, Is.EqualTo(OwnSmtpTestResult.Failed(EmailEventCategories.HostNotAllowed)));
            Assert.That(server.Commands, Is.Empty);
        });
    }

    [Test]
    public async Task ASenderAddressMimeKitCannotRead_IsInvalidTransport_AndNothingIsConnected()
    {
        await using var server = new ScriptedSmtpServer();
        var request = Request(server.Port, username: null);
        var broken = new OwnSmtpTestRequest
        {
            Host = request.Host, Port = request.Port, Security = request.Security, FromEmail = "not an address <<", Recipient = request.Recipient
        };

        var result = await Relaxed().TestAsync(broken);

        Assert.That(result, Is.EqualTo(OwnSmtpTestResult.Failed(EmailEventCategories.InvalidTransport)));
        Assert.That(server.Commands, Is.Empty);
    }

    [Test]
    public async Task ACancelledTest_ThrowsInsteadOfBlamingTheServer()
    {
        await using var server = new ScriptedSmtpServer();
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.CatchAsync<OperationCanceledException>(async () => await Relaxed().TestAsync(Request(server.Port, username: null), cts.Token));
    }

    [Test]
    public async Task NothingTheServerSays_AndNoPassword_ReachesTheLog()
    {
        await using var server = new ScriptedSmtpServer { AdvertiseAuth = true, AuthReply = $"535 5.7.8 {ServerText}" };
        await using var rejecting = new ScriptedSmtpServer { MailFromReply = $"550 5.7.1 {ServerText}" };

        await Relaxed().TestAsync(Request(server.Port));
        await Relaxed().TestAsync(Request(rejecting.Port, username: null));

        var everything = string.Join('\n', _log.Entries.Select(e => e.Message + " " + e.Exception));
        Assert.That(_log.Entries, Is.Not.Empty);
        Assert.That(everything, Does.Not.Contain("secret-banner-ZZ").And.Not.Contain("internal-host.victim.test").And.Not.Contain(Password));
        Assert.That(everything, Does.Contain("AuthenticationFailed").And.Contain("ServerRejected"));
    }

    // The tester and the sending (OwnSmtpMailer) each map an exception to a category; a passed test must mean the sending can work, and a failure
    // must name the cause the same way, so the two mappings are held together here.
    private static IEnumerable<Exception> Failures()
    {
        yield return new OperationCanceledException();
        yield return new TimeoutException();
        yield return new SocketException((int)SocketError.TimedOut);
        yield return new SocketException((int)SocketError.ConnectionRefused);
        yield return new SslHandshakeException("handshake", new InvalidOperationException("inner"));
        yield return new System.Security.Authentication.AuthenticationException("tls");
        yield return new AuthenticationException("login");
        yield return new ServiceNotAuthenticatedException("login");
        yield return new NotSupportedException("The SMTP server does not support the STARTTLS extension.");
        yield return new NotSupportedException("The SMTP server does not support authentication.");
        yield return new NotSupportedException("something else");
        yield return new SmtpCommandException(SmtpErrorCode.RecipientNotAccepted, SmtpStatusCode.MailboxUnavailable, "refused");
        yield return new SmtpProtocolException("protocol");
        yield return new IOException("io");
        yield return new InvalidOperationException("other");
    }

    [Test]
    public void TheCategoryOfEveryFailure_IsTheOneTheSendingGives()
    {
        foreach (var failure in Failures())
        {
            Assert.That(MailKitOwnSmtpTester.Categorize(failure), Is.EqualTo(SendingMailer.Categorize(failure)), failure.GetType().Name + ": " + failure.Message);
        }
    }

    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }
}
