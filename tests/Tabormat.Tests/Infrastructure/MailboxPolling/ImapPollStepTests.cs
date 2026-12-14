using Tabormat.Infrastructure.MailboxPolling;
using static Tabormat.Tests.Infrastructure.MailboxPolling.MailboxPollingFakes;

namespace Tabormat.Tests.Infrastructure.MailboxPolling;

/// <summary>One round of an IMAP mailbox (E5, D-100): which messages are new, what is left out, where the cursor goes and what a failure leaves behind.</summary>
[TestFixture]
public class ImapPollStepTests
{
    private FakeImapSession _session = null!;
    private RecordingSink _sink = null!;

    [SetUp]
    public void SetUp()
    {
        _session = new FakeImapSession();
        _sink = new RecordingSink();
    }

    [TearDown]
    public async Task TearDown() => await _session.DisposeAsync();

    private Task<MailboxPollProgress> RunAsync(MailboxPollJob? job = null, int perRound = 50, CancellationToken cancellationToken = default) =>
        ImapPollStep.RunAsync(_session, job ?? Job(), _sink, Settings(perRound), MaxBytes, cancellationToken);

    [Test]
    public async Task NewMessages_AreStoredLowestFirst_EachMovingTheCursor()
    {
        _session.Add(8).Add(6).Add(7);

        var progress = await RunAsync(Job(lastUid: 5));

        Assert.Multiple(() =>
        {
            Assert.That(_sink.Writes, Is.EqualTo(new[] { "store 6", "store 7", "store 8" }));
            Assert.That(progress, Is.EqualTo(new MailboxPollProgress(3, 0, false)));
        });
    }

    [Test]
    public async Task MessagesAtOrBelowTheCursor_AreOldAndStayWhereTheyAre()
    {
        _session.Add(3).Add(4).Add(5);

        var progress = await RunAsync(Job(lastUid: 5));

        Assert.Multiple(() =>
        {
            Assert.That(_sink.Writes, Is.Empty);
            Assert.That(_session.Downloaded, Is.Empty, "nothing old is downloaded");
            Assert.That(progress, Is.EqualTo(MailboxPollProgress.Nothing));
        });
    }

    [Test]
    public async Task AMessageBiggerThanTheLimit_IsNotDownloaded_ItIsCountedAndTheCursorMovesPastIt()
    {
        _session.Add(6).Add(7, declaredSize: MaxBytes + 1).Add(8);

        var progress = await RunAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_sink.Writes, Is.EqualTo(new[] { "store 6", "advance 7", "store 8" }));
            Assert.That(_session.Downloaded, Is.EqualTo(new long[] { 6, 8 }), "the declared size spares the download");
            Assert.That(progress, Is.EqualTo(new MailboxPollProgress(2, 1, false)));
        });
    }

    // The declared size is the server's claim: a message that turns out bigger than it said is left out the same way.
    [Test]
    public async Task AMessageThatTurnsOutBigger_ThanTheServerSaid_IsLeftOut()
    {
        _session.Add(6, declaredSize: 10, body: Raw((int)MaxBytes + 1));

        var progress = await RunAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_sink.Writes, Is.EqualTo(new[] { "advance 6" }));
            Assert.That(progress, Is.EqualTo(new MailboxPollProgress(0, 1, false)));
        });
    }

    // A server that said 10 bytes and sends 30 MB is cut off in the middle of its answer; that connection is not used again: the message is left out
    // (the cursor moves past it, so it is not fetched again and again), nothing more is downloaded in this round and the rest waits for the next one.
    [Test]
    public async Task ADownloadThatWasCutOff_EndsTheRound_AfterRecordingTheMessageAsLeftOut()
    {
        _session.AbandonOnTooLong = true;
        _session.Add(6).Add(7, declaredSize: 10, body: Raw((int)MaxBytes + 1)).Add(8).Add(9);

        var progress = await RunAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_sink.Writes, Is.EqualTo(new[] { "store 6", "advance 7" }));
            Assert.That(_session.Downloaded, Is.EqualTo(new long[] { 6, 7 }), "no download on a connection that was cut off");
            Assert.That(progress, Is.EqualTo(new MailboxPollProgress(1, 1, false)), "the rest waits for the usual interval, not for an immediate round");
        });
    }

    [Test]
    public async Task OneRound_StoresAtMostTheLimit_AndSaysThereIsMore()
    {
        foreach (var uid in Enumerable.Range(6, 7))
        {
            _session.Add(uid);
        }

        var progress = await RunAsync(perRound: 3);

        Assert.Multiple(() =>
        {
            Assert.That(_sink.Writes, Is.EqualTo(new[] { "store 6", "store 7", "store 8" }));
            Assert.That(progress, Is.EqualTo(new MailboxPollProgress(3, 0, true)));
        });
    }

    [Test]
    public async Task LeftOutMessages_CountTowardsTheLimitOfTheRound()
    {
        _session.Add(6, declaredSize: MaxBytes + 1).Add(7, declaredSize: MaxBytes + 1).Add(8).Add(9);

        var progress = await RunAsync(perRound: 3);

        Assert.Multiple(() =>
        {
            Assert.That(_sink.Writes, Is.EqualTo(new[] { "advance 6", "advance 7", "store 8" }));
            Assert.That(progress, Is.EqualTo(new MailboxPollProgress(1, 2, true)));
        });
    }

    [Test]
    public async Task TheSameValidity_NeitherResetsNorSearchesByDate()
    {
        _session.Folder = new(100, 9, 3);
        _session.Add(6);

        await RunAsync(Job(uidValidity: 100));

        Assert.Multiple(() =>
        {
            Assert.That(_sink.Writes, Is.EqualTo(new[] { "store 6" }));
            Assert.That(_session.SinceAsked, Is.Null);
        });
    }

    // The server renumbered the folder: the UIDs of the cursor mean nothing, the mail of the last day before the last success is looked at again.
    [Test]
    public async Task AChangedValidity_ReloadsFromTheLastSuccessMinusOneDay()
    {
        _session.Folder = new(200, 40, 3);
        _session.Add(10).Add(11).Add(12);
        _session.FirstUidSince = 11;
        var lastSuccess = Now.AddHours(-2);

        var progress = await RunAsync(Job(uidValidity: 100, lastUid: 90, lastSuccessAt: lastSuccess));

        Assert.Multiple(() =>
        {
            Assert.That(_session.SinceAsked, Is.EqualTo(lastSuccess.AddDays(-1)));
            Assert.That(_sink.Writes, Is.EqualTo(new[] { "reset 200 10", "store 11", "store 12" }));
            Assert.That(progress.Stored, Is.EqualTo(2));
        });
    }

    // A server that renumbers the folder at every session would have its last day read again at every round (the deduplication catches only the same bytes):
    // a second change soon after the restart of the cursor is a failure of the server instead.
    [Test]
    public async Task AChangedValidity_SoonAfterTheLastRestart_IsAnUnstableServer_AndNothingIsReadOrWritten()
    {
        _session.Folder = new(300, 40, 3);
        _session.Add(10).Add(11).Add(12);
        _session.FirstUidSince = 10;
        var job = Job(uidValidity: 200, lastUid: 10, lastSuccessAt: Now.AddMinutes(-5), uidValidityResetAt: Now.AddMinutes(-5));

        await Assert.ThrowsAsync<MailboxUidValidityUnstableException>(async () => await RunAsync(job));

        Assert.Multiple(() =>
        {
            Assert.That(_sink.Writes, Is.Empty, "no restart of the cursor, no message");
            Assert.That(_session.SinceAsked, Is.Null);
            Assert.That(_session.Downloaded, Is.Empty);
        });
    }

    [Test]
    public async Task AChangedValidity_LongAfterTheLastRestart_IsAnOrdinaryRenumbering()
    {
        _session.Folder = new(300, 40, 3);
        _session.Add(10);
        _session.FirstUidSince = 10;
        var job = Job(uidValidity: 200, lastUid: 10, lastSuccessAt: Now.AddDays(-2), uidValidityResetAt: Now - ImapPollStep.UidValidityRestartCooldown.Add(TimeSpan.FromMinutes(1)));

        await RunAsync(job);

        Assert.That(_sink.Writes, Is.EqualTo(new[] { "reset 300 9", "store 10" }));
    }

    [Test]
    public async Task AChangedValidity_NeverGoesBackBeforeTheDayTheDownloadStarted()
    {
        _session.Folder = new(200, 40, 1);
        _session.Add(10);
        _session.FirstUidSince = 10;
        var baseline = new DateTime(2026, 11, 30, 15, 0, 0, DateTimeKind.Utc);

        await RunAsync(Job(uidValidity: 100, baselineAt: baseline, lastSuccessAt: baseline.AddHours(3)));

        Assert.That(_session.SinceAsked, Is.EqualTo(new DateTime(2026, 11, 30, 0, 0, 0, DateTimeKind.Utc)), "mail from before the download was switched on stays");
    }

    [Test]
    public async Task AChangedValidity_WithoutAnySuccessYet_StartsFromTheStartingPoint()
    {
        _session.Folder = new(200, 40, 1);
        _session.Add(10);
        _session.FirstUidSince = 10;
        var baseline = new DateTime(2026, 11, 30, 15, 0, 0, DateTimeKind.Utc);

        await RunAsync(Job(uidValidity: 100, baselineAt: baseline, lastSuccessAt: null));

        Assert.That(_session.SinceAsked, Is.EqualTo(new DateTime(2026, 11, 30, 0, 0, 0, DateTimeKind.Utc)));
    }

    [Test]
    public async Task AChangedValidity_WithNothingSinceThen_TakesNothingOld_AndOnlyWhatComesAfter()
    {
        _session.Folder = new(200, 40, 3);
        _session.Add(10).Add(11).Add(12);
        _session.FirstUidSince = null;

        var progress = await RunAsync(Job(uidValidity: 100, lastUid: 90, lastSuccessAt: Now));

        Assert.Multiple(() =>
        {
            Assert.That(_sink.Writes, Is.EqualTo(new[] { "reset 200 12" }));
            Assert.That(progress, Is.EqualTo(MailboxPollProgress.Nothing));
        });
    }

    [Test]
    public async Task AChangedValidity_OfAnEmptyFolder_StartsAtZero()
    {
        _session.Folder = new(200, 1, 0);
        _session.FirstUidSince = null;

        await RunAsync(Job(uidValidity: 100, lastSuccessAt: Now));

        Assert.That(_sink.Writes, Is.EqualTo(new[] { "reset 200 0" }));
    }

    [Test]
    public async Task AMailboxWithoutAStoredValidity_IsTreatedAsRenumbered()
    {
        _session.Add(10);
        _session.FirstUidSince = 10;

        await RunAsync(Job(uidValidity: null, lastUid: null, lastSuccessAt: Now));

        Assert.That(_sink.Writes.First(), Is.EqualTo("reset 100 9"));
    }

    // A failure in the middle loses nothing and stores nothing twice: what was stored before it stays (its cursor moved with it), the rest comes next round.
    [Test]
    public async Task AFailureInTheMiddle_LeavesTheEarlierMessagesStored_AndStopsTheRound()
    {
        _session.Add(6).Add(7).Add(8);
        _session.FailDownload = uid => uid == 7 ? new IOException("the server hung up") : null;

        await Assert.ThrowsAsync<IOException>(() => RunAsync());

        Assert.That(_sink.Writes, Is.EqualTo(new[] { "store 6" }));
    }

    [Test]
    public async Task ARoundThatWasOvertaken_StopsAtOnce_AndDownloadsNothingMore()
    {
        _session.Add(6).Add(7).Add(8);
        _sink.SupersededAtWrite = 2;

        await Assert.ThrowsAsync<MailboxRoundSupersededException>(() => RunAsync());

        Assert.Multiple(() =>
        {
            Assert.That(_sink.Writes, Is.EqualTo(new[] { "store 6" }));
            Assert.That(_session.Downloaded, Is.EqualTo(new long[] { 6, 7 }));
        });
    }

    [Test]
    public async Task ACancelledRound_StopsBeforeTheNextMessage()
    {
        _session.Add(6).Add(7);
        using var cancel = new CancellationTokenSource();
        await cancel.CancelAsync();

        await Assert.ThrowsAsync<OperationCanceledException>(() => RunAsync(cancellationToken: cancel.Token));

        Assert.That(_sink.Writes, Is.Empty);
    }

    // The session has no member that changes anything on the server: a mailbox of an organizer is only read (IMAP in a read-only folder, a message fetched
    // without setting a flag). The connector's own use of FolderAccess.ReadOnly is proved against a real server (GreenMail).
    [Test]
    public void TheSessions_HaveNoMemberThatChangesTheMailbox()
    {
        var members = new[] { typeof(IImapSession), typeof(IPop3Session) }
            .SelectMany(type => type.GetMethods())
            .Select(method => method.Name)
            .ToList();

        Assert.That(members, Has.None.Matches<string>(name =>
            System.Text.RegularExpressions.Regex.IsMatch(name ?? string.Empty, "Delete|Dele|Expunge|Store|Flag|Seen|Move|Copy|Append|Create|Rename|Set")),
            "an IMAP/POP3 session only reads");
    }
}
