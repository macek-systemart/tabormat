using System.Text.Json;
using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Logging;
using MimeKit;
using Tabormat.Application.Models;
using Tabormat.Infrastructure.MailSending;
using Tabormat.Tests.TestDoubles;

namespace Tabormat.Tests.MailSending;

/// <summary>
/// The text the organizer's own SMTP server answers is foreign input: it echoes the recipient, a login, a host name, whatever the server
/// likes. None of it may reach what the API keeps (the logs, <c>EmailOutboxMessage.LastError</c>, the delivery event), however the e-mail ends:
/// refused for good or tried again later. Every scenario here goes through the real <see cref="SmtpEmailSender"/> and the real
/// <see cref="OwnSmtpMailer"/>; only the SMTP client is scripted. What the dispatcher stores from the failure is
/// <see cref="EmailSendFailures"/> of the exception, which is checked here too; the dispatcher's own use of it is in the integration tests.
/// </summary>
[TestFixture]
public class OwnSmtpForeignServerTextTests
{
    // What the scripted server writes: a banner, the recipient (the real one and a stranger), the server's own host name.
    private const string Banner = "secret-banner-ZZ";
    private static readonly string[] Markers = [Banner, "rodic@example.com", "other@victim.test", "mx.victim.test"];

    public enum Ending { Permanent, TriedAgain }

    private static SmtpCommandException Recipient(string reply, SmtpStatusCode status) =>
        new(SmtpErrorCode.RecipientNotAccepted, status, new MailboxAddress("", "other@victim.test"), reply);

    private static TestCaseData Case(string name, Action<OwnSmtpMailerTests.FakeSmtpClient> script, Ending ending, string category) =>
        new TestCaseData(script, ending, category).SetArgDisplayNames(name);

    private static IEnumerable<TestCaseData> Scenarios()
    {
        // the recipient is refused: the dispatcher decides by the codes (5xx failed for good, 4xx tried again)
        yield return Case("recipient refused for good, 550 5.1.1",
            own => own.OnSend = (_, _) => throw Recipient($"550 5.1.1 <other@victim.test>: Recipient address rejected: {Banner} mx.victim.test rodic@example.com", SmtpStatusCode.MailboxUnavailable),
            Ending.Permanent, EmailEventCategories.RecipientRejected);
        yield return Case("recipient refused for now, 450 4.2.1",
            own => own.OnSend = (_, _) => throw Recipient($"450 4.2.1 <other@victim.test> {Banner} mailbox of rodic@example.com busy at mx.victim.test", SmtpStatusCode.MailboxBusy),
            Ending.TriedAgain, EmailEventCategories.ServerRejected);

        // every other failure of the organizer's server: tried again, the category only
        yield return Case("policy refusal of the recipient, 5.7.1",
            own => own.OnSend = (_, _) => throw Recipient($"550 5.7.1 <other@victim.test>: Relay access denied {Banner} rodic@example.com", SmtpStatusCode.MailboxUnavailable),
            Ending.TriedAgain, EmailEventCategories.ServerRejected);
        yield return Case("sender refused",
            own => own.OnSend = (_, _) => throw new SmtpCommandException(SmtpErrorCode.SenderNotAccepted, SmtpStatusCode.MailboxUnavailable,
                new MailboxAddress("", "other@victim.test"), $"550 5.7.1 {Banner}: sender other@victim.test not allowed at mx.victim.test"),
            Ending.TriedAgain, EmailEventCategories.ServerRejected);
        yield return Case("message refused",
            own => own.OnSend = (_, _) => throw new SmtpCommandException(SmtpErrorCode.MessageNotAccepted, SmtpStatusCode.TransactionFailed,
                $"554 5.6.0 {Banner} rodic@example.com mx.victim.test"),
            Ending.TriedAgain, EmailEventCategories.ServerRejected);
        yield return Case("login refused",
            own => own.OnAuthenticate = (_, _, _) => throw new MailKit.Security.AuthenticationException($"535 5.7.8 {Banner}: login of other@victim.test refused by mx.victim.test"),
            Ending.TriedAgain, EmailEventCategories.AuthenticationFailed);
        yield return Case("no login offered",
            own => own.OnAuthenticate = (_, _, _) => throw new NotSupportedException($"The SMTP server does not support authentication. {Banner} mx.victim.test"),
            Ending.TriedAgain, EmailEventCategories.AuthenticationFailed);
        yield return Case("connection failed",
            own => own.OnConnect = _ => throw new IOException($"{Banner}: connection to mx.victim.test closed, rodic@example.com"),
            Ending.TriedAgain, EmailEventCategories.ConnectionFailed);
        yield return Case("TLS failed",
            own => own.OnConnect = _ => throw new SslHandshakeException($"{Banner}: the certificate of mx.victim.test (other@victim.test) is not valid",
                new InvalidOperationException($"inner {Banner} rodic@example.com")),
            Ending.TriedAgain, EmailEventCategories.TlsFailed);
        yield return Case("no STARTTLS offered",
            own => own.OnConnect = _ => throw new NotSupportedException($"The SMTP server does not support the STARTTLS extension. {Banner} mx.victim.test"),
            Ending.TriedAgain, EmailEventCategories.TlsFailed);
        yield return Case("protocol error",
            own => own.OnSend = (_, _) => throw new SmtpProtocolException($"{Banner}: unexpected answer from mx.victim.test about other@victim.test"),
            Ending.TriedAgain, EmailEventCategories.ProtocolError);
        yield return Case("timeout",
            own => own.OnSend = (_, _) => throw new TimeoutException($"{Banner} mx.victim.test did not answer"),
            Ending.TriedAgain, EmailEventCategories.Timeout);
        yield return Case("anything else",
            own => own.OnSend = (_, _) => throw new InvalidOperationException($"{Banner} rodic@example.com other@victim.test mx.victim.test"),
            Ending.TriedAgain, EmailEventCategories.Unknown);
    }

    [TestCaseSource(nameof(Scenarios))]
    public async Task TheTextOfTheOrganizersServer_NeverReachesTheLogsTheStoredErrorOrTheEvent(
        Action<OwnSmtpMailerTests.FakeSmtpClient> script, Ending ending, string category)
    {
        using var rig = new OwnSmtpMailerTests.OwnSmtpRig();
        script(rig.Own);

        var thrown = (await Assert.CatchAsync<Exception>(() => rig.Sender.SendAsync(rig.NewMessage())))!;

        // what the dispatcher keeps of the failure: the category and the description (LastError), the final category, the event
        var permanent = EmailSendFailures.IsPermanent(thrown);
        var (attemptCategory, failure) = EmailSendFailures.Classify(thrown);
        var finalCategory = permanent ? EmailSendFailures.FinalCategory(thrown, permanent) : attemptCategory;
        var evt = new EmailEvent { Status = EmailEventStatus.Failed, Category = finalCategory };
        Assert.Multiple(() =>
        {
            AssertClean("the log of the own SMTP", string.Join("\n", Texts(rig.MailerLog)));
            AssertClean("the log of the sender", string.Join("\n", Texts(rig.SenderLog)));
            AssertClean("the exception the dispatcher logs", thrown.ToString());
            AssertClean("LastError", $"{attemptCategory}: {failure}");
            AssertClean("the event", JsonSerializer.Serialize(evt));

            Assert.That(permanent, Is.EqualTo(ending == Ending.Permanent));
            Assert.That(finalCategory, Is.EqualTo(category), "the category is one of the constants, never a text of the server");
            Assert.That(finalCategory, Is.AnyOf(KnownCategories()));
            Assert.That(rig.Instance.Calls, Is.Empty, "nobody else sends what the organizer's server refused");
        });

        if (permanent)
        {
            // what is kept instead: the codes, in words of our own
            Assert.That(thrown.Message, Does.Contain("refused the recipient").And.Contain("550"));
        }
    }

    // The check above is only worth something if it can see a text that was kept: a server text in a log, an exception and an event.
    [Test]
    public void TheCheck_SeesAServerTextInALogAnExceptionAndAnEvent()
    {
        var log = new RecordingLogger<SmtpEmailSender>();
        log.LogWarning("plain {Value}", $"x {Banner}");
        var withException = new RecordingLogger<SmtpEmailSender>();
        withException.LogError(new InvalidOperationException(Banner), "failed");

        Assert.Multiple(() =>
        {
            Assert.That(string.Join("\n", Texts(log)), Does.Contain(Banner));
            Assert.That(string.Join("\n", Texts(withException)), Does.Contain(Banner));
            Assert.That(JsonSerializer.Serialize(new EmailEvent { Category = Banner }), Does.Contain(Banner));
            Assert.That(EmailSendFailures.Classify(new InvalidOperationException(Banner)).Failure, Does.Not.Contain(Banner), "and Classify keeps the type only");
        });
    }

    private static void AssertClean(string what, string text)
    {
        foreach (var marker in Markers)
        {
            Assert.That(text, Does.Not.Contain(marker), $"{what} holds what the organizer's server wrote ('{marker}')");
        }
    }

    private static IEnumerable<string> Texts<T>(RecordingLogger<T> log) => log.Entries.SelectMany(e =>
    {
        var texts = new List<string> { e.Message };
        texts.AddRange(e.Properties.Values.Select(v => v?.ToString() ?? string.Empty));
        if (e.Exception is not null)
        {
            texts.Add(e.Exception.ToString());
        }

        return texts;
    });

    private static string[] KnownCategories() => typeof(EmailEventCategories)
        .GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)
        .Where(f => f.IsLiteral && f.FieldType == typeof(string))
        .Select(f => (string)f.GetRawConstantValue()!)
        .ToArray();
}
