using Tabormat.Infrastructure.MailboxPolling;
using Tabormat.Shared.Enums;
using static Tabormat.Tests.Infrastructure.MailboxPolling.MailboxPollingFakes;

namespace Tabormat.Tests.Infrastructure.MailboxPolling;

/// <summary>
/// One round of a POP3 mailbox (E5, D-100): a message is new when its UIDL has not been dealt with, nothing is ever deleted, and what the server lists is
/// handed to the store, whose clock forgets a UIDL only after it has been missing for a long time.
/// </summary>
[TestFixture]
public class Pop3PollStepTests
{
    private FakePop3Session _session = null!;
    private RecordingSink _sink = null!;
    private readonly MailboxPollJob _job = Job(MailboxProtocol.Pop3, uidValidity: null, lastUid: null);

    [SetUp]
    public void SetUp()
    {
        _session = new FakePop3Session();
        _sink = new RecordingSink();
    }

    [TearDown]
    public async Task TearDown() => await _session.DisposeAsync();

    private Task<MailboxPollProgress> RunAsync(int perRound = 50, CancellationToken cancellationToken = default) =>
        Pop3PollStep.RunAsync(_session, _job, _sink, Settings(perRound), MaxBytes, cancellationToken);

    [Test]
    public async Task MessagesWithAnUnseenUidl_AreStoredInTheOrderOfTheServer()
    {
        _sink.Seen.Add("old-1");
        _session.Add("old-1").Add("new-b").Add("new-a");

        var progress = await RunAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_sink.Writes, Is.EqualTo(new[] { "reconcile new-a,new-b,old-1", "store new-b", "store new-a" }));
            Assert.That(_sink.Seen, Is.EquivalentTo(new[] { "old-1", "new-b", "new-a" }));
            Assert.That(_session.Downloaded, Has.Count.EqualTo(2), "what was seen is not downloaded again");
            Assert.That(progress, Is.EqualTo(new MailboxPollProgress(2, 0, false)));
        });
    }

    [Test]
    public async Task AMessageIsNotStoredTwice_WhateverTheNumberItHasInTheSession()
    {
        _sink.Seen.Add("b");
        _session.Add("a").Add("b").Add("c");
        await RunAsync();
        _session.Messages.Clear();
        _session.Add("b").Add("c").Add("d"); // "a" was deleted by the organizer, so every number moved
        _sink.Writes.Clear();

        await RunAsync();

        Assert.That(_sink.Writes, Is.EqualTo(new[] { "reconcile b,c,d", "store d" }));
    }

    [Test]
    public async Task AUidlTheServerNoLongerLists_IsNotForgottenByTheStep_TheStoreStartsItsClock()
    {
        _sink.Seen.UnionWith(["gone-1", "kept", "gone-2"]);
        _session.Add("kept");

        var progress = await RunAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_sink.Writes, Is.EqualTo(new[] { "reconcile kept" }), "the listing is handed over; nothing is forgotten here and now");
            Assert.That(_sink.Seen, Is.EquivalentTo(new[] { "gone-1", "kept", "gone-2" }));
            Assert.That(progress, Is.EqualTo(MailboxPollProgress.Nothing));
        });
    }

    [Test]
    public async Task AnEmptyListing_StartsNoClock_AndStoresNothing()
    {
        // A server that lists nothing (it failed to, or the mailbox was emptied) says nothing about what it held: the UIDLs stay as they are.
        _sink.Seen.UnionWith(["a", "b"]);

        var progress = await RunAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_sink.Writes, Is.Empty);
            Assert.That(progress, Is.EqualTo(MailboxPollProgress.Nothing));
        });
    }

    [Test]
    public async Task AMailboxWithoutAnySeenUidl_HasNothingToReconcile()
    {
        _session.Add("a");

        await RunAsync();

        Assert.That(_sink.Writes, Is.EqualTo(new[] { "store a" }));
    }

    [Test]
    public async Task AMessageBiggerThanTheLimit_IsNotDownloaded_ItIsMarkedSeenAndCounted()
    {
        _session.Add("big", declaredSize: MaxBytes + 1).Add("small");

        var progress = await RunAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_sink.Writes, Is.EqualTo(new[] { "seen big", "store small" }));
            Assert.That(_session.Downloaded, Is.EqualTo(new[] { 2 }));
            Assert.That(progress, Is.EqualTo(new MailboxPollProgress(1, 1, false)));
        });
    }

    [Test]
    public async Task AMessageThatTurnsOutBigger_ThanTheServerSaid_IsLeftOut()
    {
        _session.Add("liar", declaredSize: 10, body: Raw((int)MaxBytes + 1));

        var progress = await RunAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_sink.Writes, Is.EqualTo(new[] { "seen liar" }));
            Assert.That(progress, Is.EqualTo(new MailboxPollProgress(0, 1, false)));
        });
    }

    [Test]
    public async Task ADownloadThatWasCutOff_EndsTheRound_AfterMarkingTheMessageSeen()
    {
        _session.AbandonOnTooLong = true;
        _session.Add("a").Add("liar", declaredSize: 10, body: Raw((int)MaxBytes + 1)).Add("c").Add("d");

        var progress = await RunAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_sink.Writes, Is.EqualTo(new[] { "store a", "seen liar" }), "the message is not asked for again in the next round");
            Assert.That(_session.Downloaded, Is.EqualTo(new[] { 1, 2 }), "no download on a connection that was cut off");
            Assert.That(progress, Is.EqualTo(new MailboxPollProgress(1, 1, false)));
        });
    }

    [Test]
    public async Task OneRound_StoresAtMostTheLimit_AndSaysThereIsMore()
    {
        foreach (var i in Enumerable.Range(1, 7))
        {
            _session.Add($"u{i}");
        }

        var progress = await RunAsync(perRound: 3);

        Assert.Multiple(() =>
        {
            Assert.That(_sink.Writes, Is.EqualTo(new[] { "store u1", "store u2", "store u3" }));
            Assert.That(progress, Is.EqualTo(new MailboxPollProgress(3, 0, true)));
        });
    }

    [Test]
    public async Task ExactlyTheLimitOfNewMessages_LeavesNothingForANextRound()
    {
        foreach (var i in Enumerable.Range(1, 3))
        {
            _session.Add($"u{i}");
        }

        var progress = await RunAsync(perRound: 3);

        Assert.That(progress, Is.EqualTo(new MailboxPollProgress(3, 0, false)));
    }

    [Test]
    public async Task TheListIsAskedWithTheLimitOfTheFollowedMailbox()
    {
        await RunAsync();

        Assert.That(_session.ListLimit, Is.EqualTo(Settings().Pop3MaxMessages));
    }

    [Test]
    public async Task AFailureInTheMiddle_LeavesTheEarlierMessagesSeen_AndStopsTheRound()
    {
        _session.Add("a").Add("b").Add("c");
        _session.FailDownload = uidl => uidl == "b" ? new IOException("the server hung up") : null;

        await Assert.ThrowsAsync<IOException>(() => RunAsync());

        Assert.Multiple(() =>
        {
            Assert.That(_sink.Writes, Is.EqualTo(new[] { "store a" }));
            Assert.That(_sink.Seen, Is.EquivalentTo(new[] { "a" }));
        });
    }

    [Test]
    public async Task ARoundThatWasOvertaken_StopsAtOnce()
    {
        _session.Add("a").Add("b").Add("c");
        _sink.SupersededAtWrite = 2;

        await Assert.ThrowsAsync<MailboxRoundSupersededException>(() => RunAsync());

        Assert.That(_session.Downloaded, Is.EqualTo(new[] { 1, 2 }));
    }
}
