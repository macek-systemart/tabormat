using MailKit.Security;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Application.Security;
using Tabormat.Application.Settings;
using Tabormat.Infrastructure.MailboxPolling;
using Tabormat.Shared;
using Tabormat.Shared.Enums;
using Tabormat.Tests.TestDoubles;
using static Tabormat.Tests.Infrastructure.MailboxPolling.MailboxPollingFakes;

namespace Tabormat.Tests.Infrastructure.MailboxPolling;

/// <summary>
/// How a round of a mailbox ends (E5, D-100): the outcome written for a success, for each kind of failure and for a round that was overtaken or cut short by
/// the host, and that neither the password nor the text a server answered ever reaches the log.
/// </summary>
[TestFixture]
public class MailboxPollingRunnerTests
{
    private const string Password = "S3cret-Passw0rd-ZZ";
    private const string ServerText = "secret-banner-ZZ internal-host.victim.test";

    private FakePollStore _store = null!;
    private RecordingSink _sink = null!;
    private FakeConnector _connector = null!;
    private FakeNotifier _notifier = null!;
    private Mock<ISecretProtector> _secrets = null!;
    private RecordingLogger<MailboxPollingRunner> _log = null!;
    private MailboxPollingSettings _settings = null!;

    [SetUp]
    public void SetUp()
    {
        _store = new FakePollStore();
        _sink = new RecordingSink();
        _connector = new FakeConnector();
        _notifier = new FakeNotifier();
        _secrets = new Mock<ISecretProtector>();
        _secrets.SetupGet(s => s.IsConfigured).Returns(true);
        _secrets.Setup(s => s.Decrypt("cipher")).Returns(Password);
        _log = new RecordingLogger<MailboxPollingRunner>();
        _settings = new MailboxPollingSettings();
    }

    private MailboxPollingRunner Runner() =>
        new(_store, _sink, _connector, _notifier, _secrets.Object, Options.Create(_settings), _log);

    // ---- A round that goes through ----

    [Test]
    public async Task AnImapRound_StoresTheNewMessages_AndRecordsTheSuccess()
    {
        var session = new FakeImapSession().Add(6).Add(7);
        _connector.Imap = (_, _) => Task.FromResult<IImapSession>(session);
        var job = Job(lastUid: 5);

        await Runner().RunJobAsync(job, CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(_sink.Writes, Is.EqualTo(new[] { "store 6", "store 7" }));
            Assert.That(_store.Calls, Is.EqualTo(new[] { "success 2 0 False" }));
            Assert.That(_connector.Opened.Single().Password, Is.EqualTo(Password), "the stored cipher text is decrypted for the connection");
            Assert.That(_connector.Opened.Single().Host, Is.EqualTo("imap.orlici.example"));
        });
    }

    [Test]
    public async Task APop3Round_StoresTheNewMessages_AndRecordsTheSuccess()
    {
        var session = new FakePop3Session().Add("a").Add("b");
        _connector.Pop3 = (_, _) => Task.FromResult<IPop3Session>(session);

        await Runner().RunJobAsync(Job(MailboxProtocol.Pop3, uidValidity: null, lastUid: null), CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(_sink.Writes, Is.EqualTo(new[] { "store a", "store b" }));
            Assert.That(_store.Calls, Is.EqualTo(new[] { "success 2 0 False" }));
        });
    }

    [Test]
    public async Task AFullRound_IsRecordedWithMoreWaiting()
    {
        _settings.MaxMessagesPerRound = 2;
        var session = new FakeImapSession().Add(6).Add(7).Add(8);
        _connector.Imap = (_, _) => Task.FromResult<IImapSession>(session);

        await Runner().RunJobAsync(Job(lastUid: 5), CancellationToken.None);

        Assert.That(_store.Calls, Is.EqualTo(new[] { "success 2 0 True" }));
    }

    // The size limit of a message is the one of MailboxPolling:MaxMessageSizeMB (the only setting of it, D-100): a message over it is not downloaded, one under it is.
    [TestCase(1, "advance 6", true, Description = "2 MB over a limit of 1 MB")]
    [TestCase(25, "store 6", false, Description = "2 MB under the default limit")]
    public async Task TheSizeLimitOfAMessage_IsTheOneOfTheSettings(int limitMb, string write, bool leftOut)
    {
        _settings.MaxMessageSizeMB = limitMb;
        var session = new FakeImapSession().Add(6, declaredSize: 2L * 1024 * 1024);
        _connector.Imap = (_, _) => Task.FromResult<IImapSession>(session);

        await Runner().RunJobAsync(Job(lastUid: 5), CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(_sink.Writes, Is.EqualTo(new[] { write }));
            Assert.That(session.Downloaded, Has.Count.EqualTo(leftOut ? 0 : 1), "a message over the limit is not downloaded at all");
        });
    }

    // ---- A round that fails: the category of the failure is all that is kept ----

    private static IEnumerable<TestCaseData> FailuresOfTheServer()
    {
        yield return new TestCaseData(new AuthenticationException(ServerText), MailboxFailureCategories.AuthenticationFailed);
        yield return new TestCaseData(new IOException(ServerText), MailboxFailureCategories.ConnectionFailed);
        yield return new TestCaseData(new MailboxFolderNotFoundException(), MailboxFailureCategories.FolderNotFound);
        yield return new TestCaseData(new MailboxUidlNotSupportedException(), MailboxFailureCategories.UidlNotSupported);
        yield return new TestCaseData(new MailboxTooLargeException(), MailboxFailureCategories.MailboxTooLarge);
        yield return new TestCaseData(new MailboxAnswerTooLargeException(), MailboxFailureCategories.AnswerTooLarge);
        yield return new TestCaseData(new MailHostNotAllowedException(MailHostRejection.AddressNotAllowed), MailboxFailureCategories.HostNotAllowed);
        yield return new TestCaseData(new InvalidOperationException(ServerText), MailboxFailureCategories.Unknown);
    }

    [TestCaseSource(nameof(FailuresOfTheServer))]
    public async Task AFailureOfTheServer_IsRecordedByItsCategory_AndNothingMoreIsWritten(Exception failure, string category)
    {
        _connector.Imap = (_, _) => throw failure;

        await Runner().RunJobAsync(Job(), CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(_store.Calls, Is.EqualTo(new[] { $"failure {category}" }));
            Assert.That(_sink.Writes, Is.Empty);
        });
    }

    // ---- The organizer is told when the download is switched off (B-265) ----

    [Test]
    public async Task TheFailureThatSwitchesTheDownloadOff_TellsTheOrganizerOnce_WithTheCategoryOnly()
    {
        _store.SwitchesOff = true;
        _connector.Imap = (_, _) => throw new AuthenticationException(ServerText);
        var job = Job(failures: 9);

        await Runner().RunJobAsync(job, CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(_notifier.Notified, Is.EqualTo(new[] { (job.OrganizerId, MailboxFailureCategories.AuthenticationFailed) }));
            Assert.That(_log.Entries.Select(e => e.Message), Has.None.Contain("secret-banner").And.None.Contain("imap.orlici.example"));
        });
    }

    [Test]
    public async Task AFailureThatDoesNotSwitchTheDownloadOff_TellsNobody()
    {
        _store.SwitchesOff = false;
        _connector.Imap = (_, _) => throw new AuthenticationException(ServerText);

        await Runner().RunJobAsync(Job(failures: 3), CancellationToken.None);

        Assert.That(_notifier.Notified, Is.Empty, "the next attempt of a mailbox that is not off, and the ones of a mailbox that is off already, are no change of the state");
    }

    [Test]
    public async Task ARoundThatCouldNotWriteItsOutcome_TellsNobody()
    {
        _store.SwitchesOff = true;
        _store.FailOutcome = new InvalidOperationException("the database is away");
        _connector.Imap = (_, _) => throw new IOException(ServerText);

        await Runner().RunJobAsync(Job(failures: 9), CancellationToken.None);

        Assert.That(_notifier.Notified, Is.Empty, "the mailbox is not known to be off");
    }

    [Test]
    public async Task ANotificationThatFails_NeverUndoesTheSwitchOff_NorLeaksIntoTheLog()
    {
        _store.SwitchesOff = true;
        _notifier.Fails = new InvalidOperationException("the queue is away: " + ServerText);
        _connector.Imap = (_, _) => throw new IOException(ServerText);

        await Runner().RunJobAsync(Job(failures: 9), CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(_store.Calls, Is.EqualTo(new[] { $"failure {MailboxFailureCategories.ConnectionFailed}" }));
            Assert.That(_log.At(LogLevel.Warning).Select(e => e.Message), Has.Some.Contain(nameof(InvalidOperationException)));
            Assert.That(_log.Entries.Select(e => e.Message), Has.None.Contain(ServerText));
            Assert.That(_log.Entries.Select(e => e.Exception), Has.All.Null);
        });
    }

    [Test]
    public async Task AFailureOnThePlatformsSide_IsALocalError_AndItsExceptionIsLoggedWhole()
    {
        var disk = new IOException("disk full");
        var session = new FakeImapSession().Add(6);
        _connector.Imap = (_, _) => Task.FromResult<IImapSession>(session);
        _sink.FailWith = new MailboxLocalException(disk);

        await Runner().RunJobAsync(Job(lastUid: 5), CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(_store.Calls, Is.EqualTo(new[] { $"failure {MailboxFailureCategories.LocalError}" }));
            Assert.That(_log.At(LogLevel.Error).Single().Exception, Is.SameAs(disk));
        });
    }

    [Test]
    public async Task ADatabaseFailureWhileTheSuccessIsWritten_IsALocalError_NotACountedFailureOfTheServer()
    {
        var session = new FakeImapSession().Add(6);
        _connector.Imap = (_, _) => Task.FromResult<IImapSession>(session);
        _store.FailSuccess = new MailboxLocalException(new TimeoutException("the database is away"));

        await Runner().RunJobAsync(Job(lastUid: 5), CancellationToken.None);

        Assert.That(_store.Calls, Is.EqualTo(new[] { "success 1 0 False", $"failure {MailboxFailureCategories.LocalError}" }));
    }

    [Test]
    public async Task ARoundThatWasOvertaken_WritesNothingMore_NeitherOutcomeNorRelease()
    {
        var session = new FakeImapSession().Add(6);
        _connector.Imap = (_, _) => Task.FromResult<IImapSession>(session);
        _sink.FailWith = new MailboxRoundSupersededException();

        await Runner().RunJobAsync(Job(lastUid: 5), CancellationToken.None);

        Assert.That(_store.Calls, Is.Empty, "the mailbox belongs to whoever changed it or took it");
    }

    [Test]
    public async Task AnUnreadablePassword_IsItsOwnCategory_AndTheServerIsNeverCalled()
    {
        _secrets.Setup(s => s.Decrypt("cipher")).Throws(new SecretProtectionException(SecretProtectionFailure.UnknownKey));

        await Runner().RunJobAsync(Job(), CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(_store.Calls, Is.EqualTo(new[] { $"failure {MailboxFailureCategories.PasswordUnavailable}" }));
            Assert.That(_connector.Opened, Is.Empty);
        });
    }

    [Test]
    public async Task AMailboxWithoutAStoredPassword_IsAnUnreadablePassword()
    {
        await Runner().RunJobAsync(Job(passwordCipher: null), CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(_store.Calls, Is.EqualTo(new[] { $"failure {MailboxFailureCategories.PasswordUnavailable}" }));
            Assert.That(_connector.Opened, Is.Empty);
        });
    }

    // ---- A round that is cut short ----

    [Test]
    public async Task ARoundThatTakesTooLong_FailsWithATimeout()
    {
        _settings.RoundTimeoutSeconds = 1;
        _connector.Imap = async (_, ct) =>
        {
            await Task.Delay(Timeout.Infinite, ct);
            return new FakeImapSession();
        };

        await Runner().RunJobAsync(Job(), CancellationToken.None);

        Assert.That(_store.Calls, Is.EqualTo(new[] { $"failure {MailboxFailureCategories.Timeout}" }));
    }

    [Test]
    public async Task WhenTheHostStops_TheLeaseIsReleased_AndNoOutcomeIsRecorded()
    {
        using var host = new CancellationTokenSource();
        _connector.Imap = async (_, ct) =>
        {
            await host.CancelAsync();
            await Task.Delay(Timeout.Infinite, ct);
            return new FakeImapSession();
        };

        await Runner().RunJobAsync(Job(), host.Token);

        Assert.That(_store.Calls, Is.EqualTo(new[] { "release" }));
    }

    [Test]
    public async Task AnOutcomeThatCannotBeWritten_DoesNotThrow_TheLeaseRunsOut()
    {
        _store.FailOutcome = new InvalidOperationException("the database is away: " + ServerText);
        _connector.Imap = (_, _) => throw new IOException(ServerText);

        await Runner().RunJobAsync(Job(), CancellationToken.None);

        Assert.That(_log.At(LogLevel.Error).Single().Message, Does.Contain("InvalidOperationException").And.Not.Contain(ServerText));
    }

    [Test]
    public async Task TheSessionIsClosed_AlsoWhenTheRoundFails()
    {
        var session = new FakeImapSession().Add(6);
        _connector.Imap = (_, _) => Task.FromResult<IImapSession>(session);
        _sink.FailWith = new IOException(ServerText);

        await Runner().RunJobAsync(Job(lastUid: 5), CancellationToken.None);

        Assert.That(session.Disposed, Is.True);
    }

    // ---- What the log may say ----

    [Test]
    public async Task NeitherThePassword_NorTheTextOfAServer_NorAnExceptionReachesTheLog()
    {
        _connector.Imap = (_, _) => throw new IOException(ServerText + " " + Password);

        await Runner().RunJobAsync(Job(), CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(_log.Entries, Is.Not.Empty);
            Assert.That(_log.Entries.Select(e => e.Message), Has.None.Contain(Password).And.None.Contain("secret-banner"));
            Assert.That(_log.Entries.SelectMany(e => e.Properties.Values.Select(v => v?.ToString())), Has.None.Contain(Password).And.None.Contain("secret-banner"));
            Assert.That(_log.Entries.Select(e => e.Exception), Has.All.Null, "the exception of a server is never handed to the logger");
            Assert.That(_log.Entries.Single().Message, Does.Contain(MailboxFailureCategories.ConnectionFailed).And.Contain(nameof(IOException)));
        });
    }

    // ---- RunDueAsync ----

    [Test]
    public async Task WithoutTheKeyForPasswords_NothingIsClaimed()
    {
        _secrets.SetupGet(s => s.IsConfigured).Returns(false);

        var count = await Runner().RunDueAsync(CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(count, Is.Zero);
            Assert.That(_store.Calls, Is.Empty);
        });
    }

    [Test]
    public async Task TheClaimedMailboxes_AreAllRun_AndCounted()
    {
        _settings.MaxConcurrency = 2;
        _store.Due = [Job(), Job()];
        _connector.Imap = (_, _) => Task.FromResult<IImapSession>(new FakeImapSession());

        var runner = Runner();
        var count = await runner.RunDueAsync(CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(runner.BatchSize, Is.EqualTo(2));
            Assert.That(_store.ClaimedLimit, Is.EqualTo(2));
            Assert.That(count, Is.EqualTo(2));
            Assert.That(_store.Calls, Is.EqualTo(new[] { "success 0 0 False", "success 0 0 False" }));
        });
    }

    [Test]
    public async Task NothingDue_RunsNothing()
    {
        var count = await Runner().RunDueAsync(CancellationToken.None);

        Assert.That(count, Is.Zero);
    }

    // ---- Doubles ----

    private sealed class FakePollStore : IMailboxPollStore
    {
        private readonly object _lock = new();

        public List<string> Calls { get; } = [];

        public IReadOnlyList<MailboxPollJob> Due { get; set; } = [];

        public int? ClaimedLimit { get; private set; }

        public Exception? FailOutcome { get; set; }

        /// <summary>Thrown when the success of a round is written (the database failed at the very end of a round that went through).</summary>
        public Exception? FailSuccess { get; set; }

        public Task<IReadOnlyList<MailboxPollJob>> ClaimDueAsync(int limit, CancellationToken cancellationToken)
        {
            ClaimedLimit = limit;
            return Task.FromResult(Due);
        }

        public Task CompleteSuccessAsync(MailboxPollJob job, MailboxPollProgress progress, CancellationToken cancellationToken)
        {
            Record($"success {progress.Stored} {progress.SkippedTooLarge} {progress.HasMore}");
            return FailSuccess is { } failure ? Task.FromException(failure) : Task.CompletedTask;
        }

        /// <summary>What the store answers when a failure is written: whether this very call switched the download off.</summary>
        public bool SwitchesOff { get; set; }

        public Task<bool> CompleteFailureAsync(MailboxPollJob job, string category, CancellationToken cancellationToken)
        {
            Record($"failure {category}");
            return FailOutcome is { } failure ? Task.FromException<bool>(failure) : Task.FromResult(SwitchesOff);
        }

        public Task ReleaseAsync(MailboxPollJob job, CancellationToken cancellationToken)
        {
            Record("release");
            return Task.CompletedTask;
        }

        private void Record(string call)
        {
            lock (_lock)
            {
                Calls.Add(call);
            }
        }
    }

    private sealed class FakeNotifier : IMailboxDisabledNotifier
    {
        public List<(Guid OrganizerId, string Category)> Notified { get; } = [];

        public Exception? Fails { get; set; }

        public Task<MailboxDisabledNotificationOutcome> NotifyAsync(Guid organizerId, string category, CancellationToken cancellationToken)
        {
            Notified.Add((organizerId, category));
            return Fails is { } failure
                ? Task.FromException<MailboxDisabledNotificationOutcome>(failure)
                : Task.FromResult(MailboxDisabledNotificationOutcome.Sent);
        }
    }

    private sealed class FakeConnector : IMailboxConnector
    {
        public List<MailboxConnection> Opened { get; } = [];

        public Func<MailboxConnection, CancellationToken, Task<IImapSession>> Imap { get; set; } =
            (_, _) => throw new InvalidOperationException("an IMAP session was not expected");

        public Func<MailboxConnection, CancellationToken, Task<IPop3Session>> Pop3 { get; set; } =
            (_, _) => throw new InvalidOperationException("a POP3 session was not expected");

        public Task<IImapSession> OpenImapAsync(MailboxConnection connection, CancellationToken cancellationToken)
        {
            Opened.Add(connection);
            return Imap(connection, cancellationToken);
        }

        public Task<IPop3Session> OpenPop3Async(MailboxConnection connection, CancellationToken cancellationToken)
        {
            Opened.Add(connection);
            return Pop3(connection, cancellationToken);
        }
    }
}
