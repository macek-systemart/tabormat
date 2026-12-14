using System.Net.Sockets;
using MailKit;
using MailKit.Net.Imap;
using MailKit.Net.Pop3;
using MailKit.Security;
using Tabormat.Application.Security;
using Tabormat.Infrastructure.MailboxPolling;
using Tabormat.Shared;

namespace Tabormat.Tests.Infrastructure.MailboxPolling;

/// <summary>What a failure of a connection to an organizer's mailbox is called (E5, D-100): a category from what kind of exception it was, never from its text.</summary>
[TestFixture]
public class MailboxFailureClassifierTests
{
    private static IEnumerable<TestCaseData> Cases()
    {
        yield return new TestCaseData(new MailHostNotAllowedException(MailHostRejection.AddressNotAllowed), MailboxFailureCategories.HostNotAllowed);
        yield return new TestCaseData(new MailboxFolderNotFoundException(), MailboxFailureCategories.FolderNotFound);
        yield return new TestCaseData(new FolderNotFoundException("INBOX/x"), MailboxFailureCategories.FolderNotFound);
        yield return new TestCaseData(new MailboxUidlNotSupportedException(), MailboxFailureCategories.UidlNotSupported);
        yield return new TestCaseData(new MailboxTooLargeException(), MailboxFailureCategories.MailboxTooLarge);
        yield return new TestCaseData(new MailboxAnswerTooLargeException(), MailboxFailureCategories.AnswerTooLarge);
        yield return new TestCaseData(new MailboxUidValidityUnstableException(), MailboxFailureCategories.UidValidityUnstable);
        yield return new TestCaseData(new OperationCanceledException(), MailboxFailureCategories.Timeout);
        yield return new TestCaseData(new TimeoutException(), MailboxFailureCategories.Timeout);
        yield return new TestCaseData(new SocketException((int)SocketError.TimedOut), MailboxFailureCategories.Timeout);
        yield return new TestCaseData(new SocketException((int)SocketError.ConnectionRefused), MailboxFailureCategories.ConnectionFailed);
        yield return new TestCaseData(new SocketException((int)SocketError.HostNotFound), MailboxFailureCategories.ConnectionFailed);
        yield return new TestCaseData(new System.Security.Authentication.AuthenticationException("the certificate is not trusted"), MailboxFailureCategories.TlsFailed);
        yield return new TestCaseData(new AuthenticationException("[AUTHENTICATIONFAILED] Invalid credentials"), MailboxFailureCategories.AuthenticationFailed);
        yield return new TestCaseData(new ServiceNotAuthenticatedException("not authenticated"), MailboxFailureCategories.AuthenticationFailed);
        yield return new TestCaseData(new NotSupportedException("The POP3 server does not support the UIDL extension."), MailboxFailureCategories.UidlNotSupported);
        yield return new TestCaseData(new NotSupportedException("The IMAP server does not support the STARTTLS extension."), MailboxFailureCategories.TlsFailed);
        yield return new TestCaseData(new NotSupportedException("The server does not support any authentication mechanism."), MailboxFailureCategories.AuthenticationFailed);
        yield return new TestCaseData(new NotSupportedException("something else"), MailboxFailureCategories.Unknown);
        yield return new TestCaseData(new ImapCommandException(ImapCommandResponse.No, "the server said no"), MailboxFailureCategories.ServerRejected);
        yield return new TestCaseData(new Pop3CommandException("the server said -ERR"), MailboxFailureCategories.ServerRejected);
        yield return new TestCaseData(new ImapProtocolException("garbage"), MailboxFailureCategories.ProtocolError);
        yield return new TestCaseData(new Pop3ProtocolException("garbage"), MailboxFailureCategories.ProtocolError);
        yield return new TestCaseData(new ServiceNotConnectedException("closed"), MailboxFailureCategories.ConnectionFailed);
        yield return new TestCaseData(new IOException("connection reset"), MailboxFailureCategories.ConnectionFailed);
        yield return new TestCaseData(new InvalidOperationException("anything"), MailboxFailureCategories.Unknown);
    }

    [TestCaseSource(nameof(Cases))]
    public void AFailure_GetsTheCategoryOfItsKind(Exception failure, string expected)
    {
        Assert.That(MailboxFailureClassifier.Categorize(failure), Is.EqualTo(expected));
    }

    [Test]
    public void TheCategory_NeverDependsOnTheTextOfTheServer()
    {
        // A server can word its refusal as it likes, so that it reads like a different failure: the kind of the exception decides.
        Assert.Multiple(() =>
        {
            Assert.That(MailboxFailureClassifier.Categorize(new IOException("AUTHENTICATIONFAILED STARTTLS UIDL")), Is.EqualTo(MailboxFailureCategories.ConnectionFailed));
            Assert.That(MailboxFailureClassifier.Categorize(new Pop3CommandException("-ERR UIDL not supported")), Is.EqualTo(MailboxFailureCategories.ServerRejected));
        });
    }

    [Test]
    public void TheDescriptionForTheLog_HasTheTypeAndForARefusedImapCommandItsResponseKind_ButNotTheText()
    {
        var refused = new ImapCommandException(ImapCommandResponse.No, "secret-banner-ZZ internal-host.victim.test");
        var plain = new IOException("secret-banner-ZZ internal-host.victim.test");

        Assert.Multiple(() =>
        {
            Assert.That(MailboxFailureClassifier.Describe(refused), Is.EqualTo("ImapCommandException No"));
            Assert.That(MailboxFailureClassifier.Describe(plain), Is.EqualTo("IOException"));
        });
    }

    [Test]
    public void EveryCategoryTheClassifierGives_HasWordsForTheOrganizer()
    {
        var categories = Cases().Select(c => (string)c.Arguments[1]!).Distinct().Where(c => c != MailboxFailureCategories.Unknown);

        Assert.That(categories, Has.All.Matches<string>(c => MailboxFailureText.KnownCategories.Contains(c)), "a category without its own text would show the general one");
    }

    // The instance has no forwarding of mail (mail comes only by the download of the organizer's mailbox), so no advice may send the organizer there:
    // what helps is IMAP with an own folder, another folder or another mailbox.
    [Test]
    public void NoTextAdvisesAForwardingOfMail_WhichTheInstanceDoesNotHave()
    {
        var texts = MailboxFailureText.KnownCategories.Select(MailboxFailureText.For).Append(MailboxFailureText.For(null)).ToList();

        Assert.Multiple(() =>
        {
            Assert.That(texts.Select(t => t.Title + " " + t.Advice), Has.None.Contain("přesměr"));
            Assert.That(MailboxFailureText.For(MailboxFailureCategories.UidlNotSupported).Advice, Does.Contain("IMAP"));
            Assert.That(MailboxFailureText.For(MailboxFailureCategories.MailboxTooLarge).Advice, Does.Contain("IMAP s vlastní složkou"));
            Assert.That(MailboxFailureText.For(MailboxFailureCategories.UidValidityUnstable).Advice, Does.Contain("jinou složku").And.Contain("jinou schránku"));
        });
    }

    [Test]
    public void OnlyThePlatformsOwnProblems_DoNotCountAgainstTheMailbox()
    {
        Assert.Multiple(() =>
        {
            Assert.That(MailboxFailureCategories.CountsAsFailure(MailboxFailureCategories.LocalError), Is.False);
            Assert.That(MailboxFailureCategories.CountsAsFailure(MailboxFailureCategories.SecretsNotConfigured), Is.False);
            Assert.That(MailboxFailureCategories.CountsAsFailure(MailboxFailureCategories.AuthenticationFailed), Is.True);
            Assert.That(MailboxFailureCategories.CountsAsFailure(MailboxFailureCategories.Timeout), Is.True);
            Assert.That(MailboxFailureCategories.CountsAsFailure(MailboxFailureCategories.UidValidityUnstable), Is.True, "after ten rounds the platform stops asking a server that renumbers all the time");
            Assert.That(MailboxFailureCategories.CountsAsFailure(MailboxFailureCategories.PasswordUnavailable), Is.False, "a changed key of the platform must not switch off every mailbox");
            Assert.That(MailboxFailureCategories.CountsAsFailure(MailboxFailureCategories.Unknown), Is.True);
        });
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("ACategoryOfANewerVersion")]
    public void AnUnknownCategory_GetsTheGeneralText(string? category)
    {
        var general = MailboxFailureText.For(null);

        Assert.That(MailboxFailureText.For(category), Is.EqualTo(general));
    }
}
