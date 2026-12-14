using System.Net;
using System.Net.Sockets;
using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using MimeKit;
using Tabormat.Application.Models;
using Tabormat.Application.Security;
using Tabormat.Infrastructure.MailSending;
using Tabormat.Application.Settings;
using Tabormat.Tests.TestDoubles;

namespace Tabormat.Tests.MailSending;

/// <summary>
/// Which way an e-mail goes when it names the organizer's own SMTP server (D-095): one try through the organizer's server, a failure of that
/// server is a failure of the e-mail (nobody else sends it, the dispatcher tries again later), a refused recipient is left to the dispatcher
/// (permanent or not by its codes), a circuit breaker after a failure.
/// The SMTP clients are fakes that record the calls and throw what the test scripts; the library's real exceptions are in
/// <see cref="OwnSmtpRealClientTests"/>.
/// </summary>
[TestFixture]
public class OwnSmtpMailerTests
{
    private const string Password = "S3cret-Passw0rd-ZZ";
    private OwnSmtpRig _rig = null!;

    [SetUp]
    public void SetUp() => _rig = new OwnSmtpRig();

    [TearDown]
    public void TearDown() => _rig.Dispose();

    private async Task<EmailSendException> FailureAsync(EmailMessage message) =>
        (await Assert.CatchAsync<EmailSendException>(() => _rig.Sender.SendAsync(message)))!;

    // ===== the organizer's server works =====

    [Test]
    public async Task OwnServerAccepts_SendsFromTheOrganizersAddressWithTheDecryptedPassword_AndTheRouteIsOwnSmtp()
    {
        _rig.Own.OnSend = (_, _) => Task.FromResult<string?>("Ok 0102018e1b2c3d4e-000000");
        var message = _rig.NewMessage();
        message.ReplyTo = "info@tabor-slunce.cz";

        var result = await _rig.Sender.SendAsync(message);

        Assert.Multiple(() =>
        {
            Assert.That(result, Is.EqualTo(new EmailSendResult(EmailRoute.OwnSmtp, "0102018e1b2c3d4e-000000")));
            Assert.That(_rig.Own.Calls, Is.EqualTo(new[]
            {
                "Timeout 15000",
                $"Connect smtp.example.cz:{_rig.Port} SslOnConnect",
                "Authenticate tabor@example.cz",
                "Send",
                "Disconnect quit=True"
            }));
            Assert.That(_rig.Own.AuthenticatedPassword, Is.EqualTo(Password));
            Assert.That(_rig.Instance.Calls, Is.Empty, "the server of the instance is not touched");
            Assert.That(_rig.Own.ConnectedSocketWasConnected, Is.True, "the client gets a socket that is already connected");
            var mime = _rig.Own.Sent!;
            Assert.That(mime.From.Mailboxes.Single().Address, Is.EqualTo("tabor@example.cz"));
            Assert.That(mime.From.Mailboxes.Single().Name, Is.EqualTo("Tábor Slunce"));
            Assert.That(mime.MessageId, Is.EqualTo($"{message.MessageId:N}@example.cz"), "the Message-Id is of the organizer's domain");
            Assert.That(mime.To.Mailboxes.Single().Address, Is.EqualTo("rodic@example.com"));
            Assert.That(mime.ReplyTo.Mailboxes.Single().Address, Is.EqualTo("info@tabor-slunce.cz"), "Reply-To is not touched");
        });
    }

    [Test]
    public async Task OwnServerAnswersWithoutAnId_ProviderMessageIdIsNull()
    {
        _rig.Own.OnSend = (_, _) => Task.FromResult<string?>("2.0.0 OK queued");

        var result = await _rig.Sender.SendAsync(_rig.NewMessage());

        Assert.That(result, Is.EqualTo(new EmailSendResult(EmailRoute.OwnSmtp)));
    }

    [Test]
    public async Task ConnectionGoesToTheAddressThePolicyChecked_NotToTheName()
    {
        await _rig.Sender.SendAsync(_rig.NewMessage());

        // The fake policy says smtp.example.cz is 127.0.0.1:{port}; the name resolves nowhere, so the socket proves the address was used.
        Assert.Multiple(() =>
        {
            Assert.That(_rig.Policy.Validated, Is.EqualTo(new[] { ("smtp.example.cz", _rig.Port, MailProtocol.Smtp) }));
            Assert.That(_rig.Own.ConnectedRemote!.Address, Is.EqualTo(IPAddress.Loopback));
            Assert.That(_rig.Own.ConnectedHost, Is.EqualTo("smtp.example.cz"), "the name only goes to the TLS server name and the certificate check");
        });
    }

    [TestCase(EmailTransportSecurity.SslOnConnect, false, SecureSocketOptions.SslOnConnect)]
    [TestCase(EmailTransportSecurity.SslOnConnect, true, SecureSocketOptions.SslOnConnect)]
    [TestCase(EmailTransportSecurity.StartTls, false, SecureSocketOptions.StartTls)]
    [TestCase(EmailTransportSecurity.StartTls, true, SecureSocketOptions.StartTlsWhenAvailable)]
    public async Task Security_IsAlwaysTlsExceptUnderTheDevRelaxation(EmailTransportSecurity security, bool relaxed, SecureSocketOptions expected)
    {
        _rig.Policy.Relaxed = relaxed;
        var message = _rig.NewMessage();
        message.Transport!.Security = security;

        await _rig.Sender.SendAsync(message);

        Assert.That(_rig.Own.ConnectedOptions, Is.EqualTo(expected));
    }

    [Test]
    public async Task NoUsername_SkipsTheLoginAndTheDecryption()
    {
        var message = _rig.NewMessage();
        message.Transport!.Username = "";
        message.Transport.PasswordCipher = "not-a-cipher";

        var result = await _rig.Sender.SendAsync(message);

        Assert.Multiple(() =>
        {
            Assert.That(result.Route, Is.EqualTo(EmailRoute.OwnSmtp));
            Assert.That(_rig.Own.Calls, Has.None.StartWith("Authenticate"));
        });
    }

    // The server has the message: a failed goodbye must not turn it into a failed e-mail that is sent again.
    [Test]
    public async Task DisconnectFailsAfterTheMessageWasAccepted_StillOwnSmtp()
    {
        _rig.Own.OnDisconnect = _ => throw new IOException("connection reset");

        var result = await _rig.Sender.SendAsync(_rig.NewMessage());

        Assert.Multiple(() =>
        {
            Assert.That(result.Route, Is.EqualTo(EmailRoute.OwnSmtp));
            Assert.That(_rig.Instance.Calls, Is.Empty);
            Assert.That(_rig.Breaker.TryEnter(_rig.BreakerKey).Allowed, Is.True, "not a failure of the server");
        });
    }

    // ===== failures of the organizer's server: the e-mail fails, with the cause =====

    private static IEnumerable<TestCaseData> ServerFailures()
    {
        yield return Case(new SocketException((int)SocketError.ConnectionRefused), EmailEventCategories.ConnectionFailed);
        yield return Case(new SocketException((int)SocketError.HostUnreachable), EmailEventCategories.ConnectionFailed);
        yield return Case(new IOException("connection reset"), EmailEventCategories.ConnectionFailed);
        yield return Case(new SocketException((int)SocketError.TimedOut), EmailEventCategories.Timeout);
        yield return Case(new TimeoutException("no answer"), EmailEventCategories.Timeout);
        yield return Case(new OperationCanceledException("the step timed out"), EmailEventCategories.Timeout);
        yield return Case(new System.Security.Authentication.AuthenticationException("the certificate is not trusted"), EmailEventCategories.TlsFailed);
        yield return Case(new NotSupportedException("The SMTP server does not support the STARTTLS extension."), EmailEventCategories.TlsFailed);
        yield return Case(new NotSupportedException("The SMTP server does not support authentication."), EmailEventCategories.AuthenticationFailed);
        yield return Case(new MailKit.Security.AuthenticationException("535: Authentication credentials invalid"), EmailEventCategories.AuthenticationFailed);
        yield return Case(new ServiceNotAuthenticatedException("530 Authentication required"), EmailEventCategories.AuthenticationFailed);
        yield return Case(new SmtpCommandException(SmtpErrorCode.SenderNotAccepted, SmtpStatusCode.MailboxUnavailable, new MailboxAddress("", "tabor@example.cz"), "550 Sender not allowed"),
            EmailEventCategories.ServerRejected);
        yield return Case(new SmtpCommandException(SmtpErrorCode.MessageNotAccepted, SmtpStatusCode.TransactionFailed, "554 5.6.0 Message refused"),
            EmailEventCategories.ServerRejected);
        yield return Case(new SmtpCommandException(SmtpErrorCode.UnexpectedStatusCode, SmtpStatusCode.ServiceNotAvailable, "421 Too many connections"),
            EmailEventCategories.ServerRejected);
        yield return Case(new SmtpProtocolException("The SMTP server sent an incomplete response."), EmailEventCategories.ProtocolError);
        yield return Case(new InvalidOperationException("something else"), EmailEventCategories.Unknown);

        static TestCaseData Case(Exception ex, string category) =>
            new TestCaseData(ex, category).SetArgDisplayNames($"{ex.GetType().Name}: {ex.Message}");
    }

    [TestCaseSource(nameof(ServerFailures))]
    public async Task OwnServerFails_TheEmailFailsWithTheCause_AndNobodyElseSendsIt(Exception failure, string category)
    {
        _rig.Own.OnConnect = _ => throw failure;
        var message = _rig.NewMessage();

        var thrown = await FailureAsync(message);

        Assert.Multiple(() =>
        {
            Assert.That(thrown.Category, Is.EqualTo(category));
            Assert.That(thrown.RetryAfter, Is.Null, "the server was tried");
            Assert.That(thrown.Failure, Does.Not.Contain(failure.Message), "what is kept of a failure is its type and codes, never the text of the server");
            Assert.That(_rig.Instance.Calls, Is.Empty, "the server of the instance does not send what the organizer's server could not");
            var admission = _rig.Breaker.TryEnter(_rig.BreakerKey);
            Assert.That((admission.Allowed, admission.OpenCategory), Is.EqualTo((false, category)), "the breaker is open with the cause");
        });
    }

    // The same failure in every step of the attempt: after the connection, at the login, at the message.
    [Test]
    public async Task OwnServerRefusesTheLogin_TheEmailFails()
    {
        _rig.Own.OnAuthenticate = (_, _, _) => throw new MailKit.Security.AuthenticationException("535: Authentication credentials invalid");

        var thrown = await FailureAsync(_rig.NewMessage());

        Assert.Multiple(() =>
        {
            Assert.That(thrown.Category, Is.EqualTo(EmailEventCategories.AuthenticationFailed));
            Assert.That(_rig.Own.Calls, Has.None.EqualTo("Send"), "no message reaches a server that refused the login");
            Assert.That(_rig.Instance.Calls, Is.Empty);
        });
    }

    [Test]
    public async Task OwnServerRefusesTheMessage_TheEmailFails()
    {
        _rig.Own.OnSend = (_, _) => throw new SmtpCommandException(SmtpErrorCode.MessageNotAccepted, SmtpStatusCode.TransactionFailed, "554 5.6.0 Message refused");

        var thrown = await FailureAsync(_rig.NewMessage());

        Assert.That(thrown.Category, Is.EqualTo(EmailEventCategories.ServerRejected));
    }

    // The attempt as a whole is bounded too: a server that accepts the connection and then says nothing.
    [Test]
    public async Task OwnServerNeverAnswers_TheTotalTimeoutEndsTheAttempt_AsATimeout()
    {
        _rig.Settings.TotalTimeoutSeconds = 1;
        _rig.Own.OnConnect = token => Task.Delay(Timeout.Infinite, token);

        var thrown = await FailureAsync(_rig.NewMessage());

        Assert.That(thrown.Category, Is.EqualTo(EmailEventCategories.Timeout));
    }

    [Test]
    public async Task ClientTimeout_FollowsTheOwnSmtpSettingNotThatOfTheInstance()
    {
        _rig.Settings.TimeoutSeconds = 7;

        await _rig.Sender.SendAsync(_rig.NewMessage());

        Assert.Multiple(() =>
        {
            Assert.That(_rig.Own.TimeoutSet, Is.EqualTo(7000));
            Assert.That(_rig.Instance.TimeoutSet, Is.Zero, "the server of the instance was not used");
        });
    }

    // ===== a refused recipient is not the organizer's server's fault =====

    private static SmtpCommandException RecipientRefusal(string reply, SmtpStatusCode status) =>
        new(SmtpErrorCode.RecipientNotAccepted, status, new MailboxAddress("", "rodic@example.com"), reply);

    [TestCase("550 5.1.1 <rodic@example.com>: Recipient address rejected: User unknown", SmtpStatusCode.MailboxUnavailable)]
    [TestCase("553 5.1.3 Mailbox name not allowed", SmtpStatusCode.MailboxNameNotAllowed)]
    [TestCase("450 4.2.1 Mailbox busy, try later", SmtpStatusCode.MailboxBusy)]
    public async Task OwnServerRefusesTheRecipient_PropagatesToTheDispatcher_WithoutAnyOtherServerAndWithoutOpeningTheBreaker(string reply, SmtpStatusCode status)
    {
        var refusal = RecipientRefusal(reply, status);
        _rig.Own.OnSend = (_, _) => throw refusal;

        var thrown = (await Assert.CatchAsync<SmtpCommandException>(() => _rig.Sender.SendAsync(_rig.NewMessage())))!;

        Assert.Multiple(() =>
        {
            Assert.That(thrown, Is.Not.SameAs(refusal), "a copy: the dispatcher logs the exception, the server's text must not get there");
            Assert.That((thrown.ErrorCode, thrown.StatusCode), Is.EqualTo((refusal.ErrorCode, refusal.StatusCode)), "the dispatcher classifies by these (permanent -> failed, temporary -> retry)");
            Assert.That(EmailSendFailures.IsPermanent(thrown), Is.EqualTo(EmailSendFailures.IsPermanent(refusal)));
            Assert.That(thrown.Mailbox, Is.Null, "the recipient address of the server's answer stays with the server");
            Assert.That(thrown.InnerException, Is.Null);
            Assert.That(_rig.Instance.Calls, Is.Empty, "no other server would get a different answer from the recipient's server");
            Assert.That(_rig.Breaker.TryEnter(_rig.BreakerKey).Allowed, Is.True, "the server works, only this recipient does not");
        });
    }

    // What the organizer's server writes is its own business: an address, a host name, a login. Only the codes get through.
    [TestCase("550 5.1.1 <other@victim.test>: Recipient address rejected: banner-ZZ", "550", "5.1.1")]
    [TestCase("553 5.1.3 mx.victim.test says no to rodic@example.com", "553", "5.1.3")]
    [TestCase("550 No such user here banner-ZZ", "550", null)]
    public void WithoutServerText_KeepsOnlyTheCodes(string reply, string statusCode, string? enhancedCode)
    {
        var copy = OwnSmtpMailer.WithoutServerText(RecipientRefusal(reply, (SmtpStatusCode)int.Parse(statusCode)));

        Assert.Multiple(() =>
        {
            Assert.That(copy.Message, Does.Contain(statusCode));
            Assert.That(copy.Message, enhancedCode is null ? Does.Not.Contain(".1.") : Does.Contain(enhancedCode));
            Assert.That(copy.Message, Does.Not.Contain("victim").And.Not.Contain("example.com").And.Not.Contain("banner").And.Not.Contain("@").And.Not.Contain("No such user"));
            Assert.That(copy.ErrorCode, Is.EqualTo(SmtpErrorCode.RecipientNotAccepted));
        });
    }

    // A relay or policy refusal at RCPT is the organizer's server being misconfigured (it does not relay for the sender), not a bad recipient.
    [TestCase("550 5.7.1 Relaying denied")]
    [TestCase("554 5.7.1 <rodic@example.com>: Relay access denied")]
    [TestCase("550 Relay not permitted")]
    [TestCase("450 4.7.1 Client host rejected: Greylisted")]
    [TestCase("551 5.7.0 Authentication needed to relay")]
    [TestCase("550 Relaying denied")]
    public async Task OwnServerRefusesTheRecipientByAPolicy_IsTheServersFault_AsServerRejected(string reply)
    {
        _rig.Own.OnSend = (_, _) => throw RecipientRefusal(reply, SmtpStatusCode.MailboxUnavailable);

        var thrown = await FailureAsync(_rig.NewMessage());

        Assert.Multiple(() =>
        {
            Assert.That(thrown.Category, Is.EqualTo(EmailEventCategories.ServerRejected));
            Assert.That(EmailSendFailures.IsPermanent(thrown), Is.False, "the server is misconfigured, the recipient is not at fault: tried again later");
            Assert.That(_rig.Instance.Calls, Is.Empty);
        });
    }

    [Test]
    public void IsRecipientRefusal_OnlyForRecipientRefusalsWithoutAPolicyText()
    {
        Assert.Multiple(() =>
        {
            Assert.That(OwnSmtpMailer.IsRecipientRefusal(RecipientRefusal("550 5.1.1 No such user", SmtpStatusCode.MailboxUnavailable)), Is.True);
            Assert.That(OwnSmtpMailer.IsRecipientRefusal(RecipientRefusal("550 5.7.1 Relaying denied", SmtpStatusCode.MailboxUnavailable)), Is.False);
            // An address the server echoes in a plain "no such user" is not a policy, whatever the address says.
            Assert.That(OwnSmtpMailer.IsRecipientRefusal(RecipientRefusal("550 5.1.1 <relay@example.com>: Recipient address rejected", SmtpStatusCode.MailboxUnavailable)), Is.True);
            Assert.That(OwnSmtpMailer.IsRecipientRefusal(RecipientRefusal("550 5.1.1 relay@example.com does not exist", SmtpStatusCode.MailboxUnavailable)), Is.True);
            Assert.That(OwnSmtpMailer.IsRecipientRefusal(RecipientRefusal("550 5.1.1 user@relay.example.com does not exist", SmtpStatusCode.MailboxUnavailable)), Is.True);
            Assert.That(OwnSmtpMailer.IsRecipientRefusal(RecipientRefusal("550 5.1.1 No such user on mail.relay.example.com", SmtpStatusCode.MailboxUnavailable)), Is.True);
            Assert.That(OwnSmtpMailer.IsRecipientRefusal(
                new SmtpCommandException(SmtpErrorCode.MessageNotAccepted, SmtpStatusCode.TransactionFailed, "554 5.1.1 No such user")), Is.False, "not a recipient refusal");
            Assert.That(OwnSmtpMailer.IsRecipientRefusal(
                new SmtpCommandException(SmtpErrorCode.SenderNotAccepted, SmtpStatusCode.MailboxUnavailable, new MailboxAddress("", "a@example.cz"), "550 5.1.1 No such user")), Is.False);
        });
    }

    // ===== the circuit breaker =====

    [Test]
    public async Task BreakerOpen_TheNextEmailsWait_WithoutTouchingTheOwnServer()
    {
        _rig.Own.OnConnect = _ => throw new SocketException((int)SocketError.ConnectionRefused);
        await FailureAsync(_rig.NewMessage());
        var ownCallsAfterTheFailure = _rig.Own.Calls.Count;
        var validations = _rig.Policy.Validated.Count;

        var second = await FailureAsync(_rig.NewMessage());
        var third = await FailureAsync(_rig.NewMessage());

        Assert.Multiple(() =>
        {
            Assert.That(_rig.Own.Calls, Has.Count.EqualTo(ownCallsAfterTheFailure), "no connection, no wait");
            Assert.That(_rig.Policy.Validated, Has.Count.EqualTo(validations), "not even the policy is asked");
            Assert.That(second.Category, Is.EqualTo(EmailEventCategories.ConnectionFailed), "the turned away e-mails report the cause that opened the breaker");
            Assert.That(second.RetryAfter, Is.EqualTo(TimeSpan.FromMinutes(15)), "they wait until the breaker's period is over");
            Assert.That(third.RetryAfter, Is.Not.Null);
            Assert.That(_rig.Instance.Calls, Is.Empty, "nothing goes through another server meanwhile");
        });
    }

    [Test]
    public async Task AfterTheBreakerPeriod_OneEmailTriesTheServerAgain_AndSuccessClosesTheBreaker()
    {
        _rig.Own.OnConnect = _ => throw new SocketException((int)SocketError.ConnectionRefused);
        await FailureAsync(_rig.NewMessage());
        _rig.Own.OnConnect = null;
        _rig.Time.Advance(TimeSpan.FromMinutes(14));
        var before = await FailureAsync(_rig.NewMessage());
        _rig.Time.Advance(TimeSpan.FromMinutes(1));

        var trial = await _rig.Sender.SendAsync(_rig.NewMessage());
        var after = await _rig.Sender.SendAsync(_rig.NewMessage());

        Assert.Multiple(() =>
        {
            Assert.That(before.RetryAfter, Is.EqualTo(TimeSpan.FromMinutes(1)), "still open after 14 minutes");
            Assert.That(trial.Route, Is.EqualTo(EmailRoute.OwnSmtp), "the trial");
            Assert.That(after.Route, Is.EqualTo(EmailRoute.OwnSmtp), "closed");
        });
    }

    [Test]
    public async Task WhileOneEmailTriesTheServer_TheOthersWaitBriefly()
    {
        _rig.Own.OnConnect = _ => throw new SocketException((int)SocketError.ConnectionRefused);
        await FailureAsync(_rig.NewMessage());
        _rig.Time.Advance(TimeSpan.FromMinutes(15));
        var trialStarted = new TaskCompletionSource();
        var releaseTrial = new TaskCompletionSource();
        _rig.Own.OnConnect = async _ =>
        {
            trialStarted.SetResult();
            await releaseTrial.Task;
        };
        var trial = _rig.Sender.SendAsync(_rig.NewMessage());
        await trialStarted.Task;

        var other = await FailureAsync(_rig.NewMessage());
        releaseTrial.SetResult();

        Assert.Multiple(() =>
        {
            Assert.That(other.Category, Is.EqualTo(EmailEventCategories.ConnectionFailed));
            Assert.That(other.RetryAfter, Is.EqualTo(TimeSpan.FromSeconds(10)), "one trial at a time; its result decides for the rest");
        });
        Assert.That((await trial).Route, Is.EqualTo(EmailRoute.OwnSmtp));
    }

    [Test]
    public async Task FailedTrial_OpensTheBreakerAgain()
    {
        _rig.Own.OnConnect = _ => throw new SocketException((int)SocketError.ConnectionRefused);
        await FailureAsync(_rig.NewMessage());
        _rig.Time.Advance(TimeSpan.FromMinutes(15));
        _rig.Own.OnConnect = _ => throw new IOException("reset");
        var trial = await FailureAsync(_rig.NewMessage());
        _rig.Own.OnConnect = null;

        var turnedAway = await FailureAsync(_rig.NewMessage());

        Assert.Multiple(() =>
        {
            Assert.That((trial.Category, trial.RetryAfter), Is.EqualTo((EmailEventCategories.ConnectionFailed, (TimeSpan?)null)), "the trial was a real attempt");
            Assert.That(turnedAway.RetryAfter, Is.Not.Null);
            Assert.That(_rig.Own.Calls.Count(c => c.StartsWith("Connect")), Is.EqualTo(2), "the first failure and the trial, not the e-mail after it");
        });
    }

    [Test]
    public async Task OtherServersOfOtherOrganizers_AreNotAffectedByTheBreaker()
    {
        _rig.Own.OnConnect = _ => throw new SocketException((int)SocketError.ConnectionRefused);
        await FailureAsync(_rig.NewMessage());
        _rig.Own.OnConnect = null;
        var other = _rig.NewMessage();
        other.Transport!.Username = "jiny@example.cz";
        other.Transport.PasswordCipher = _rig.Secrets.Encrypt("jine-heslo");

        var result = await _rig.Sender.SendAsync(other);

        Assert.That(result.Route, Is.EqualTo(EmailRoute.OwnSmtp));
    }

    // ===== what is no reason to open the breaker =====

    [TestCase(MailHostRejection.AddressNotAllowed)]
    [TestCase(MailHostRejection.InternalHostName)]
    [TestCase(MailHostRejection.PortNotAllowed)]
    [TestCase(MailHostRejection.NotResolvable)]
    [TestCase(MailHostRejection.InvalidHost)]
    public async Task HostNotAllowed_TheEmailFails_NoConnectionAndNoBreaker(MailHostRejection rejection)
    {
        _rig.Policy.Reject = rejection;

        var first = await FailureAsync(_rig.NewMessage());
        var second = await FailureAsync(_rig.NewMessage());

        Assert.Multiple(() =>
        {
            Assert.That(first.Category, Is.EqualTo(EmailEventCategories.HostNotAllowed));
            Assert.That(first.RetryAfter, Is.Null);
            Assert.That(second.Category, Is.EqualTo(EmailEventCategories.HostNotAllowed));
            Assert.That(_rig.Own.Calls, Is.Empty, "no client is touched for a host the guard refused");
            Assert.That(_rig.Policy.Validated, Has.Count.EqualTo(2), "the guard decides every time, nothing is cached in the breaker");
            Assert.That(_rig.Instance.Calls, Is.Empty);
        });
    }

    [Test]
    public async Task PasswordEncryptedWithAnUnknownKey_TheEmailFails_AsPasswordUnavailable()
    {
        var message = _rig.NewMessage();
        message.Transport!.PasswordCipher = OwnSmtpRig.OtherProtector().Encrypt(Password);

        var thrown = await FailureAsync(message);

        Assert.Multiple(() =>
        {
            Assert.That(thrown.Category, Is.EqualTo(EmailEventCategories.PasswordUnavailable));
            Assert.That(_rig.Own.Calls, Is.Empty);
            Assert.That(_rig.Instance.Calls, Is.Empty);
        });
    }

    [Test]
    public async Task DamagedPasswordText_TheEmailFails_AsPasswordUnavailable()
    {
        var message = _rig.NewMessage();
        message.Transport!.PasswordCipher = "v1.garbage";

        var thrown = await FailureAsync(message);

        Assert.That(thrown.Category, Is.EqualTo(EmailEventCategories.PasswordUnavailable));
    }

    [Test]
    public async Task InstanceWithoutTheSecretsKey_TheEmailFails_AsSecretsNotConfigured()
    {
        using var rig = new OwnSmtpRig(configured: false);

        var thrown = (await Assert.CatchAsync<EmailSendException>(() => rig.Sender.SendAsync(rig.NewMessage())))!;

        Assert.Multiple(() =>
        {
            Assert.That(thrown.Category, Is.EqualTo(EmailEventCategories.SecretsNotConfigured));
            Assert.That(rig.Own.Calls, Is.Empty);
            Assert.That(rig.Instance.Calls, Is.Empty);
        });
    }

    [Test]
    public async Task SenderWithoutTheOwnSmtpMailer_TheEmailFails_AsSecretsNotConfigured()
    {
        var sender = new SmtpEmailSender(Options.Create(_rig.InstanceSettings), new RecordingLogger<SmtpEmailSender>(), () => _rig.Instance);

        var thrown = (await Assert.CatchAsync<EmailSendException>(() => sender.SendAsync(_rig.NewMessage())))!;

        Assert.Multiple(() =>
        {
            Assert.That(thrown.Category, Is.EqualTo(EmailEventCategories.SecretsNotConfigured));
            Assert.That(_rig.Instance.Calls, Is.Empty);
        });
    }

    [TestCase("", 587, EmailTransportSecurity.StartTls, "tabor@example.cz")]
    [TestCase("   ", 587, EmailTransportSecurity.StartTls, "tabor@example.cz")]
    [TestCase("smtp.example.cz", 0, EmailTransportSecurity.StartTls, "tabor@example.cz")]
    [TestCase("smtp.example.cz", 70000, EmailTransportSecurity.StartTls, "tabor@example.cz")]
    [TestCase("smtp.example.cz", 587, (EmailTransportSecurity)7, "tabor@example.cz")]
    [TestCase("smtp.example.cz", 587, EmailTransportSecurity.StartTls, "")]
    [TestCase("smtp.example.cz", 587, EmailTransportSecurity.StartTls, "not an address")]
    [TestCase("smtp.example.cz", 587, EmailTransportSecurity.StartTls, "tabor@")]
    public async Task UnusableTransport_TheEmailFails_AsInvalidTransport(string host, int port, EmailTransportSecurity security, string from)
    {
        var message = _rig.NewMessage();
        message.Transport!.Host = host;
        message.Transport.Port = port;
        message.Transport.Security = security;
        message.Transport.FromEmail = from;

        var thrown = await FailureAsync(message);

        Assert.Multiple(() =>
        {
            Assert.That(thrown.Category, Is.EqualTo(EmailEventCategories.InvalidTransport));
            Assert.That(_rig.Own.Calls, Is.Empty);
            Assert.That(_rig.Policy.Validated, Is.Empty);
        });
    }

    // ===== what is the message's fault, not the server's =====

    [Test]
    public async Task InvalidAttachment_IsTheMessagesFault_NotAServerFailure()
    {
        var message = _rig.NewMessage();
        message.Attachments = [new EmailAttachment { FileName = "a.pdf", ContentType = "application/pdf", Base64Content = "***not base64***" }];

        await Assert.ThrowsAsync<InvalidEmailMessageException>(() => _rig.Sender.SendAsync(message));

        Assert.Multiple(() =>
        {
            Assert.That(_rig.Own.Calls, Is.Empty);
            Assert.That(_rig.Instance.Calls, Is.Empty);
        });
    }

    // The API is stopping: not a failure of the server (the lease runs out and the e-mail is sent again), and the breaker stays closed.
    [Test]
    public async Task CancelledByTheCaller_Propagates_WithoutOpeningTheBreaker()
    {
        using var cts = new CancellationTokenSource();
        _rig.Own.OnSend = (_, token) =>
        {
            cts.Cancel();
            token.ThrowIfCancellationRequested();
            return Task.FromResult<string?>(null);
        };

        await Assert.CatchAsync<OperationCanceledException>(() => _rig.Sender.SendAsync(_rig.NewMessage(), cts.Token));
        _rig.Own.OnSend = null;
        var next = await _rig.Sender.SendAsync(_rig.NewMessage());

        Assert.Multiple(() =>
        {
            Assert.That(_rig.Instance.Calls, Is.Empty);
            Assert.That(next.Route, Is.EqualTo(EmailRoute.OwnSmtp), "the breaker was not opened by the shutdown");
        });
    }

    [Test]
    public async Task MessageWithoutTransport_GoesThroughTheServerOfTheInstance_AndTheOwnSmtpIsNotTouched()
    {
        var message = _rig.NewMessage();
        message.Transport = null;

        var result = await _rig.Sender.SendAsync(message);

        Assert.Multiple(() =>
        {
            Assert.That(result, Is.EqualTo(new EmailSendResult(EmailRoute.Instance)));
            Assert.That(_rig.Own.Calls, Is.Empty);
            Assert.That(_rig.Policy.Validated, Is.Empty);
        });
    }

    // ===== the password stays out of every log =====

    // Whatever happens to the e-mail, the plain password, the encrypted text and the login are in no log entry (message, the values the
    // message was made of, the exception with its inner exceptions).
    private static IEnumerable<TestCaseData> LoggedScenarios()
    {
        yield return new TestCaseData("success", new Action<OwnSmtpRig>(_ => { }), true);
        yield return new TestCaseData("connection refused", new Action<OwnSmtpRig>(r => r.Own.OnConnect = _ => throw new SocketException((int)SocketError.ConnectionRefused)), true);
        // A server may name the login (or, badly written, even more) in its answer: the answer is not logged.
        yield return new TestCaseData("login refused", new Action<OwnSmtpRig>(r =>
            r.Own.OnAuthenticate = (user, password, _) => throw new MailKit.Security.AuthenticationException($"535 bad login {user} {password}")), true);
        yield return new TestCaseData("recipient refused", new Action<OwnSmtpRig>(r =>
            r.Own.OnSend = (_, _) => throw RecipientRefusal("550 5.1.1 No such user", SmtpStatusCode.MailboxUnavailable)), false);
        yield return new TestCaseData("host not allowed", new Action<OwnSmtpRig>(r => r.Policy.Reject = MailHostRejection.AddressNotAllowed), true);
        yield return new TestCaseData("password undecryptable", new Action<OwnSmtpRig>(r => r.CipherOverride = "v1.00000000.AAAA.AAAA.AAAA"), true);
        yield return new TestCaseData("breaker open", new Action<OwnSmtpRig>(r => r.Breaker.RecordFailure(r.BreakerKey, EmailEventCategories.Timeout)), true);
    }

    [TestCaseSource(nameof(LoggedScenarios))]
    public async Task NoLogEntry_HoldsThePasswordItsCipherTextOrTheLogin(string scenario, Action<OwnSmtpRig> arrange, bool logsSomething)
    {
        arrange(_rig);
        var message = _rig.NewMessage();

        Exception? thrown = null;
        try
        {
            await _rig.Sender.SendAsync(message);
        }
        catch (Exception ex) when (ex is SmtpCommandException or EmailSendException)
        {
            // The dispatcher logs and stores this one; the sender and the mailer log only what they did.
            thrown = ex;
        }

        var cipher = message.Transport!.PasswordCipher;
        var everything = _rig.AllLogEntries()
            .Select(e => string.Join(" | ", [e.Message, .. e.Properties.Select(p => $"{p.Key}={p.Value}"), e.Exception?.ToString() ?? string.Empty]))
            .ToList();
        var loggedAnything = everything.Count > 0;
        everything.Add(thrown?.ToString() ?? string.Empty);
        Assert.Multiple(() =>
        {
            Assert.That(loggedAnything, Is.EqualTo(logsSomething), $"{scenario}: the scenario logs (so the check below sees something)");
            Assert.That(everything, Has.None.Contain(Password), scenario);
            Assert.That(everything, Has.None.Contain(cipher), scenario);
            Assert.That(everything, Has.None.Contain("tabor@example.cz"), scenario + ": the login");
            Assert.That(everything, Has.None.Contain("rodic@example.com"), scenario + ": the recipient is masked");
        });
    }

    // ===== the rig =====

    /// <summary>The sending side of the own SMTP: a real mailer and breaker, fake SMTP clients, a fake host policy that points at a local listener.</summary>
    public sealed class OwnSmtpRig : IDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);

        public OwnSmtpRig(bool configured = true)
        {
            _listener.Start();
            Time = new FakeTimeProvider(new DateTimeOffset(2026, 12, 2, 8, 0, 0, TimeSpan.Zero));
            Secrets = new SecretProtector(Options.Create(new MailSecretsSettings { Key = configured ? KeyText(1) : "" }));
            Policy = new FakePolicy(Port);
            Breaker = new OwnSmtpCircuitBreaker(Time, Options.Create(Settings));
            Own = new FakeSmtpClient();
            Instance = new FakeSmtpClient();
            Mailer = new OwnSmtpMailer(Options.Create(Settings), Policy, Secrets, Breaker, () => Own, MailerLog);
            Sender = new SmtpEmailSender(Options.Create(InstanceSettings), SenderLog, () => Instance, Mailer);
            // The encryption side is another instance with the key: one without a key cannot encrypt.
            Encryptor = new SecretProtector(Options.Create(new MailSecretsSettings { Key = KeyText(1) }));
        }

        public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;
        public FakeTimeProvider Time { get; }
        public OwnSmtpSettings Settings { get; } = new();
        public SmtpSettings InstanceSettings { get; } = new()
        {
            Host = "smtp.instance.test", Port = 587, UseSsl = true, Username = "platform-user", Password = "platform-pass",
            FromEmail = "noreply@tabormat.cz", FromName = "Tábormat", TimeoutSeconds = 30
        };
        public SecretProtector Secrets { get; }
        public SecretProtector Encryptor { get; }
        public FakePolicy Policy { get; }
        public OwnSmtpCircuitBreaker Breaker { get; }
        public FakeSmtpClient Own { get; }
        public FakeSmtpClient Instance { get; }
        public RecordingLogger<OwnSmtpMailer> MailerLog { get; } = new();
        public RecordingLogger<SmtpEmailSender> SenderLog { get; } = new();
        public OwnSmtpMailer Mailer { get; }
        public SmtpEmailSender Sender { get; }

        /// <summary>Replaces the cipher text of the next <see cref="NewMessage"/> (a scenario of a password that cannot be read).</summary>
        public string? CipherOverride { get; set; }

        public string BreakerKey => OwnSmtpCircuitBreaker.KeyFor("smtp.example.cz", Port, "tabor@example.cz");

        public IEnumerable<RecordingLogger<OwnSmtpMailer>.Entry> AllLogEntries() =>
            MailerLog.Entries.Concat(SenderLog.Entries.Select(e =>
                new RecordingLogger<OwnSmtpMailer>.Entry(e.Level, e.Message, e.Properties, e.Exception)));

        public static SecretProtector OtherProtector() => new(Options.Create(new MailSecretsSettings { Key = KeyText(2) }));

        private static string KeyText(byte fill) => Convert.ToBase64String(Enumerable.Repeat(fill, 32).ToArray());

        public EmailMessage NewMessage() => new()
        {
            MessageId = Guid.NewGuid(),
            TemplateCode = "application_received",
            To = "rodic@example.com",
            ToName = "Rodič",
            Subject = "Přihláška přijata",
            Body = "<p>Dobrý den</p>",
            Transport = new EmailTransport
            {
                Host = "smtp.example.cz",
                Port = Port,
                Security = EmailTransportSecurity.SslOnConnect,
                Username = "tabor@example.cz",
                PasswordCipher = CipherOverride ?? Encryptor.Encrypt(Password),
                FromEmail = "tabor@example.cz",
                FromName = "Tábor Slunce"
            }
        };

        public void Dispose() => _listener.Stop();
    }

    /// <summary>The host policy: every host is the listener of the rig (the real policy is tested in <c>ExternalMailHostPolicyTests</c>).</summary>
    public sealed class FakePolicy(int port) : IExternalMailHostPolicy
    {
        public bool Relaxed { get; set; }
        public MailHostRejection? Reject { get; set; }
        public List<(string Host, int Port, MailProtocol Protocol)> Validated { get; } = [];

        public bool IsRelaxed => Relaxed;

        public Task<ValidatedMailEndpoint> ValidateAsync(string host, int requestedPort, MailProtocol protocol, CancellationToken cancellationToken = default)
        {
            Validated.Add((host, requestedPort, protocol));
            return Reject is { } rejection
                ? throw new MailHostNotAllowedException(rejection)
                : Task.FromResult(new ValidatedMailEndpoint(host, port, [IPAddress.Loopback]));
        }
    }

    /// <summary>An SMTP client that records what it was asked and does what the test scripts.</summary>
    public sealed class FakeSmtpClient : ISmtpClientWrapper
    {
        public List<string> Calls { get; } = [];
        public int Timeout { get => TimeoutSet; set { TimeoutSet = value; Calls.Add($"Timeout {value}"); } }
        public int TimeoutSet { get; private set; }

        public Func<CancellationToken, Task>? OnConnect { get; set; }
        public Func<string, string, CancellationToken, Task>? OnAuthenticate { get; set; }
        public Func<MimeMessage, CancellationToken, Task<string?>>? OnSend { get; set; }
        public Func<CancellationToken, Task>? OnDisconnect { get; set; }

        public bool ConnectedSocketWasConnected { get; private set; }
        public IPEndPoint? ConnectedRemote { get; private set; }
        public string? ConnectedHost { get; private set; }
        public SecureSocketOptions? ConnectedOptions { get; private set; }
        public string? AuthenticatedPassword { get; private set; }
        public MimeMessage? Sent { get; private set; }

        public Task ConnectAsync(string host, int port, SecureSocketOptions options, CancellationToken cancellationToken = default)
        {
            Calls.Add($"Connect {host}:{port} {options}");
            return OnConnect?.Invoke(cancellationToken) ?? Task.CompletedTask;
        }

        public Task ConnectAsync(Socket socket, string host, int port, SecureSocketOptions options, CancellationToken cancellationToken = default)
        {
            ConnectedSocketWasConnected = socket.Connected;
            ConnectedRemote = socket.RemoteEndPoint as IPEndPoint;
            ConnectedHost = host;
            ConnectedOptions = options;
            Calls.Add($"Connect {host}:{port} {options}");
            return OnConnect?.Invoke(cancellationToken) ?? Task.CompletedTask;
        }

        public Task AuthenticateAsync(string userName, string password, CancellationToken cancellationToken = default)
        {
            AuthenticatedPassword = password;
            Calls.Add($"Authenticate {userName}");
            return OnAuthenticate?.Invoke(userName, password, cancellationToken) ?? Task.CompletedTask;
        }

        public Task<string?> SendAsync(MimeMessage message, CancellationToken cancellationToken = default)
        {
            Sent = message;
            Calls.Add("Send");
            return OnSend?.Invoke(message, cancellationToken) ?? Task.FromResult<string?>(null);
        }

        public Task DisconnectAsync(bool quit, CancellationToken cancellationToken = default)
        {
            Calls.Add($"Disconnect quit={quit}");
            return OnDisconnect?.Invoke(cancellationToken) ?? Task.CompletedTask;
        }

        public void Dispose()
        {
        }
    }
}
