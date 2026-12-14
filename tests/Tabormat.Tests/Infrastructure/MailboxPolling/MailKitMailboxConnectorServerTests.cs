using MailKit.Net.Pop3;
using Microsoft.Extensions.Options;
using Tabormat.Application.Models;
using Tabormat.Application.Security;
using Tabormat.Application.Settings;
using Tabormat.Infrastructure.MailboxPolling;
using Tabormat.Shared;
using Tabormat.Shared.Enums;
using Tabormat.Tests.TestDoubles;

namespace Tabormat.Tests.Infrastructure.MailboxPolling;

/// <summary>
/// The real MailKit sessions of the connector against scripted servers (over a pipe, not a socket: the connection guard has its own tests and an antivirus
/// that filters mail protocols on the loopback would change the traffic): what the session asks the server for, that a message over the limit costs the
/// limit and not the message a server wants to send, and that nothing it sends changes the mailbox. The sizes the servers announce are lies on purpose:
/// they are the foreign input the limit is for.
/// </summary>
[TestFixture]
public class MailKitMailboxConnectorServerTests
{
    private const long Limit = 100 * 1024;

    // Far more than the memory of a test run could take if it were all buffered, and far less than a run that reads it would need to finish soon.
    private const long Huge = 300L * 1024 * 1024;

    /// <summary>What may reach the client of a message the server wants to send in full: the limit plus what the network buffers hold, never the message.</summary>
    private const long FarBelowHuge = 64L * 1024 * 1024;

    private static MailKitMailboxConnector Connector() => new(
        new ExternalMailHostPolicy(new DnsMailHostResolver(), Options.Create(new MailSecuritySettings { AllowPrivateHosts = true })),
        Options.Create(new MailboxPollingSettings()));

    private static MailboxConnection Connection(MailboxProtocol protocol) =>
        new(protocol, "mail.orlici.example", protocol == MailboxProtocol.Pop3 ? 110 : 143, OwnSmtpSecurity.StartTls, "tabor", "secret", "INBOX");

    private static CancellationToken Timeout() => new CancellationTokenSource(TimeSpan.FromSeconds(60)).Token;

    // ---- POP3 ----

    [Test]
    public async Task Pop3_AMessageWithinTheLimit_IsReadWhole()
    {
        await using var server = new ScriptedPop3Server(new ScriptedPop3Server.Message("u1", 7_200, 7_200));
        await using var session = await Connector().OpenPop3OnStreamAsync(await server.ConnectAsync(), Connection(MailboxProtocol.Pop3), Timeout());

        var listing = await session.ListAsync(100, Timeout());
        var raw = await session.DownloadAsync(listing.Single().Index, Limit, Timeout());

        Assert.Multiple(() =>
        {
            Assert.That(listing.Single().Uidl, Is.EqualTo("u1"));
            Assert.That(raw, Has.Length.EqualTo(7_200));
            Assert.That(session.Abandoned, Is.False);
            Assert.That(server.Commands, Has.None.StartsWith("DELE"), "a mailbox that is read is never changed");
        });
    }

    [Test]
    public async Task Pop3_AServerThatSaysSmallAndSendsHuge_IsCutOffAtTheLimit()
    {
        await using var server = new ScriptedPop3Server(new ScriptedPop3Server.Message("u1", 100, Huge));
        await using var session = await Connector().OpenPop3OnStreamAsync(await server.ConnectAsync(), Connection(MailboxProtocol.Pop3), Timeout());
        var listing = await session.ListAsync(100, Timeout());

        var raw = await session.DownloadAsync(listing.Single().Index, Limit, Timeout());

        Assert.Multiple(() =>
        {
            Assert.That(raw, Is.Null, "a message over the limit is left out");
            Assert.That(session.Abandoned, Is.True, "the connection was cut in the middle of an answer");
            Assert.That(server.BytesSent, Is.LessThan(FarBelowHuge), "the client stopped reading long before the end of the message");
        });
    }

    [Test]
    public async Task Pop3_AMessageJustOverTheLimit_IsLeftOut_NotReadWhole()
    {
        await using var server = new ScriptedPop3Server(new ScriptedPop3Server.Message("u1", Limit, 1_440 * ScriptedPop3Server.LineLength));
        await using var session = await Connector().OpenPop3OnStreamAsync(await server.ConnectAsync(), Connection(MailboxProtocol.Pop3), Timeout());
        var listing = await session.ListAsync(100, Timeout());

        var raw = await session.DownloadAsync(listing.Single().Index, Limit, Timeout());

        Assert.That(raw, Is.Null, "103 680 bytes are over 102 400");
    }

    // STAT is the only number compared with Pop3MaxMessages before the lists are read: a server that says one message and then lists many would get
    // them all into the seen set of the mailbox (and every round would load them). The lists have to be as long as STAT said.
    [Test]
    public async Task Pop3_AServerThatSaysOneMessageAndListsMany_IsAProtocolError()
    {
        await using var server = new ScriptedPop3Server(
            new ScriptedPop3Server.Message("u1", 100, 100), new ScriptedPop3Server.Message("u2", 100, 100), new ScriptedPop3Server.Message("u3", 100, 100))
        { ReportedCount = 1 };
        await using var session = await Connector().OpenPop3OnStreamAsync(await server.ConnectAsync(), Connection(MailboxProtocol.Pop3), Timeout());

        var failure = await Assert.ThrowsAsync<Pop3ProtocolException>(async () => await session.ListAsync(100, Timeout()));

        Assert.That(MailboxFailureClassifier.Categorize(failure!), Is.EqualTo(MailboxFailureCategories.ProtocolError));
    }

    [Test]
    public async Task Pop3_AServerThatListsFewerMessagesThanItSays_IsAProtocolError()
    {
        await using var server = new ScriptedPop3Server(new ScriptedPop3Server.Message("u1", 100, 100)) { ReportedCount = 5 };
        await using var session = await Connector().OpenPop3OnStreamAsync(await server.ConnectAsync(), Connection(MailboxProtocol.Pop3), Timeout());

        await Assert.ThrowsAsync<Pop3ProtocolException>(async () => await session.ListAsync(100, Timeout()));
    }

    [Test]
    public async Task Pop3_AServerThatSaysNoMessage_IsNotAskedForTheLists()
    {
        await using var server = new ScriptedPop3Server(new ScriptedPop3Server.Message("u1", 100, 100)) { ReportedCount = 0 };
        await using var session = await Connector().OpenPop3OnStreamAsync(await server.ConnectAsync(), Connection(MailboxProtocol.Pop3), Timeout());

        var listing = await session.ListAsync(100, Timeout());

        Assert.Multiple(() =>
        {
            Assert.That(listing, Is.Empty);
            Assert.That(server.Commands, Has.None.StartsWith("UIDL"));
        });
    }

    // RFC 1939: a UIDL is 1 to 70 characters from 0x21 to 0x7E. PostgreSQL refuses a NUL in text (22021), which would be a failure of the platform that never
    // counts and so repeats for ever; any other character a server should not send is the server's mistake, and counts as one.
    [TestCase("a\0b")]
    [TestCase("a\u0001b")]
    [TestCase("a\u007Fb")]
    public async Task Pop3_AUidlWithACharacterThatIsNoPartOfAUidl_IsAProtocolError(string uidl)
    {
        await using var server = new ScriptedPop3Server(new ScriptedPop3Server.Message(uidl, 100, 100));
        await using var session = await Connector().OpenPop3OnStreamAsync(await server.ConnectAsync(), Connection(MailboxProtocol.Pop3), Timeout());

        var failure = await Assert.ThrowsAsync<Pop3ProtocolException>(async () => await session.ListAsync(100, Timeout()));

        Assert.That(MailboxFailureClassifier.Categorize(failure!), Is.EqualTo(MailboxFailureCategories.ProtocolError));
    }

    [Test]
    public async Task Pop3_AUidlTooLongToKeep_IsAProtocolError()
    {
        await using var server = new ScriptedPop3Server(new ScriptedPop3Server.Message(new string('x', 256), 100, 100));
        await using var session = await Connector().OpenPop3OnStreamAsync(await server.ConnectAsync(), Connection(MailboxProtocol.Pop3), Timeout());

        await Assert.ThrowsAsync<Pop3ProtocolException>(async () => await session.ListAsync(100, Timeout()));
    }

    // The test of a mailbox goes through the same session: a lying server is a failed test with the category, and no starting point is recorded from it.
    [Test]
    public async Task Pop3_TheTestOfAServerThatListsMoreThanItSays_Fails_WithoutAStartingPoint()
    {
        await using var server = new ScriptedPop3Server(
            new ScriptedPop3Server.Message("u1", 100, 100), new ScriptedPop3Server.Message("u2", 100, 100)) { ReportedCount = 1 };
        var tester = new MailKitMailboxTester(
            new StreamConnector(Connector(), await server.ConnectAsync()),
            Options.Create(new MailboxPollingSettings()),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<MailKitMailboxTester>.Instance);

        var result = await tester.TestAsync(Connection(MailboxProtocol.Pop3), includeBaseline: true, Timeout());

        Assert.Multiple(() =>
        {
            Assert.That(result.Success, Is.False);
            Assert.That(result.Category, Is.EqualTo(MailboxFailureCategories.ProtocolError));
            Assert.That(result.Baseline, Is.Null);
        });
    }

    /// <summary>Opens the POP3 session over the stream of a scripted server instead of a socket.</summary>
    private sealed class StreamConnector(MailKitMailboxConnector connector, Stream pop3Stream) : IMailboxConnector
    {
        public Task<IImapSession> OpenImapAsync(MailboxConnection connection, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<IPop3Session> OpenPop3Async(MailboxConnection connection, CancellationToken cancellationToken) =>
            connector.OpenPop3OnStreamAsync(pop3Stream, connection, cancellationToken);
    }

    // ---- IMAP ----

    [Test]
    public async Task Imap_TheFolderIsOpenedReadOnly_AndAMessageIsAskedForByItsFirstBytesOnly()
    {
        await using var server = new ScriptedImapServer(new ScriptedImapServer.Message(1, 7_200, 7_200)) { HonourPartial = true };
        await using var session = await Connector().OpenImapOnStreamAsync(await server.ConnectAsync(), Connection(MailboxProtocol.Imap), Timeout());

        var raw = await session.DownloadAsync(1, Limit, Timeout());

        Assert.Multiple(() =>
        {
            Assert.That(session.Folder, Is.EqualTo(new ImapFolderInfo(7, 2, 1)));
            Assert.That(raw, Has.Length.EqualTo(7_200));
            Assert.That(server.Commands, Has.Some.Contain(" EXAMINE "), "EXAMINE: the server refuses every change of the folder");
            Assert.That(server.Commands, Has.None.Contain(" SELECT "));
            Assert.That(server.Commands, Has.Some.Contain($"BODY.PEEK[]<0.{Limit + 1}>"), "the part asked for is the limit and one byte more, peeked");
            Assert.That(server.Commands, Has.None.Contain(" STORE ").And.None.Contain(" EXPUNGE").And.None.Contain("\\Seen)").And.None.Contain(" COPY "));
        });
    }

    [Test]
    public async Task Imap_AServerThatHonoursThePartialRequest_CostsALongMessageOnlyTheLimit()
    {
        await using var server = new ScriptedImapServer(new ScriptedImapServer.Message(1, 100, Huge), new ScriptedImapServer.Message(2, 7_200, 7_200)) { HonourPartial = true };
        await using var session = await Connector().OpenImapOnStreamAsync(await server.ConnectAsync(), Connection(MailboxProtocol.Imap), Timeout());

        var longMessage = await session.DownloadAsync(1, Limit, Timeout());
        var next = await session.DownloadAsync(2, Limit, Timeout());

        Assert.Multiple(() =>
        {
            Assert.That(longMessage, Is.Null, "one byte over the limit is enough to leave it out");
            Assert.That(session.Abandoned, Is.False, "the answer ended in order, the connection goes on");
            Assert.That(next, Has.Length.EqualTo(7_200));
            Assert.That(server.BytesSent, Is.EqualTo(Limit + 1 + 7_200));
        });
    }

    [Test]
    public async Task Imap_AServerThatIgnoresThePartialRequestAndSendsHuge_IsCutOffAtTheLimit()
    {
        await using var server = new ScriptedImapServer(new ScriptedImapServer.Message(1, 100, Huge)) { HonourPartial = false };
        await using var session = await Connector().OpenImapOnStreamAsync(await server.ConnectAsync(), Connection(MailboxProtocol.Imap), Timeout());

        var raw = await session.DownloadAsync(1, Limit, Timeout());

        Assert.Multiple(() =>
        {
            Assert.That(raw, Is.Null);
            Assert.That(session.Abandoned, Is.True);
            Assert.That(server.BytesSent, Is.LessThan(FarBelowHuge), "the client stopped reading long before the end of the message");
        });
    }

    // Never "n:*": a folder with hundreds of thousands of messages would answer with all of them.
    [Test]
    public async Task Imap_TheMessagesAreListedInWindowsUpToTheLastUid_NeverToTheEndOfTheFolder()
    {
        await using var server = new ScriptedImapServer(
            new ScriptedImapServer.Message(1, 10, 72), new ScriptedImapServer.Message(2, 10, 72), new ScriptedImapServer.Message(3, 10, 72));
        await using var session = await Connector().OpenImapOnStreamAsync(await server.ConnectAsync(), Connection(MailboxProtocol.Imap), Timeout());

        var listing = await session.ListAfterAsync(1, 50, Timeout());

        Assert.Multiple(() =>
        {
            Assert.That(listing.Select(m => m.Uid), Is.EqualTo(new long[] { 2, 3 }));
            Assert.That(server.Commands.Where(c => c.Contains("UID FETCH")), Has.All.Contain("UID FETCH 2:3 "));
            Assert.That(server.Commands, Has.None.Contain(":*"));
        });
    }

    [Test]
    public async Task Imap_AnAnswerIsTheNextMessagesOfTheRound_NotAllOfThem()
    {
        var messages = Enumerable.Range(1, 40).Select(uid => new ScriptedImapServer.Message(uid, 10, 72)).ToArray();
        await using var server = new ScriptedImapServer(messages);
        await using var session = await Connector().OpenImapOnStreamAsync(await server.ConnectAsync(), Connection(MailboxProtocol.Imap), Timeout());

        var listing = await session.ListAfterAsync(0, 5, Timeout());

        Assert.That(listing.Select(m => m.Uid), Is.EqualTo(new long[] { 1, 2, 3, 4, 5 }));
    }

    [Test]
    public async Task Imap_AStretchOfUidsWithNoMessage_IsCrossedInFewRequests()
    {
        // The UIDs the organizer's deleted mail used up: the next message has a UID far above the cursor.
        await using var server = new ScriptedImapServer(new ScriptedImapServer.Message(100_000, 10, 72)) { UidNext = 100_001 };
        await using var session = await Connector().OpenImapOnStreamAsync(await server.ConnectAsync(), Connection(MailboxProtocol.Imap), Timeout());

        var listing = await session.ListAfterAsync(0, 5, Timeout());

        Assert.Multiple(() =>
        {
            Assert.That(listing.Select(m => m.Uid), Is.EqualTo(new long[] { 100_000 }));
            Assert.That(server.Commands.Count(c => c.Contains("UID FETCH")), Is.LessThan(30), "the windows widen over an empty stretch");
            Assert.That(server.Commands, Has.None.Contain(":*"));
        });
    }

    // ---- The answers of the server are bounded (B-267) ----

    // MailKit reads an answer whole into memory before the session sees any of it (the UIDs of a search, the lines of a listing, a line however long), so a
    // server that answers without end filled the memory. A step that gets more than its budget fails as a category the organizer understands.
    [Test]
    public async Task Imap_ASearchAnsweredWithoutEnd_IsCutOff_AsAnAnswerTooLarge()
    {
        await using var server = new ScriptedImapServer(new ScriptedImapServer.Message(1, 10, 72)) { SearchAnswerBytes = Huge };
        await using var session = await Connector().OpenImapOnStreamAsync(await server.ConnectAsync(), Connection(MailboxProtocol.Imap), Timeout());

        var failure = await Assert.ThrowsAsync<MailboxAnswerTooLargeException>(() => session.FirstUidSinceAsync(new DateTime(2026, 6, 1), Timeout()));

        Assert.Multiple(() =>
        {
            Assert.That(MailboxFailureClassifier.Categorize(failure!), Is.EqualTo(MailboxFailureCategories.AnswerTooLarge));
            Assert.That(server.BytesSent, Is.LessThan(FarBelowHuge), "the client stopped reading long before the end of the answer");
            Assert.That(server.BytesSent, Is.GreaterThan(MailKitMailboxConnector.AnswerLimitBytes / 2), "an answer within the budget is read");
        });
    }

    [Test]
    public async Task Imap_AListingAnsweredWithoutEnd_IsCutOff_AsAnAnswerTooLarge()
    {
        await using var server = new ScriptedImapServer(new ScriptedImapServer.Message(1, 10, 72)) { ListingAnswerBytes = Huge };
        await using var session = await Connector().OpenImapOnStreamAsync(await server.ConnectAsync(), Connection(MailboxProtocol.Imap), Timeout());

        await Assert.ThrowsAsync<MailboxAnswerTooLargeException>(() => session.ListAfterAsync(0, 50, Timeout()));
        Assert.That(server.BytesSent, Is.LessThan(FarBelowHuge));
    }

    [Test]
    public async Task Imap_ASearchWithinTheBudget_IsAnswered()
    {
        await using var server = new ScriptedImapServer(new ScriptedImapServer.Message(5, 10, 72), new ScriptedImapServer.Message(9, 10, 72));
        await using var session = await Connector().OpenImapOnStreamAsync(await server.ConnectAsync(), Connection(MailboxProtocol.Imap), Timeout());

        Assert.That(await session.FirstUidSinceAsync(new DateTime(2026, 6, 1), Timeout()), Is.EqualTo(5));
    }

    // The budget is one for the round, not one for every step: a server that answers each search (or each window of a listing) just within it would
    // otherwise keep the round reading as long as it likes.
    [Test]
    public async Task Imap_TheAnswersOfARoundAddUp_ThreeSearchesOfSixMiB_AreCutOffAtTheThird()
    {
        const long sixMiB = 6L * 1024 * 1024;
        await using var server = new ScriptedImapServer(new ScriptedImapServer.Message(1, 10, 72)) { SearchAnswerBytes = sixMiB };
        await using var session = await Connector().OpenImapOnStreamAsync(await server.ConnectAsync(), Connection(MailboxProtocol.Imap), Timeout());

        Assert.That(await session.FirstUidSinceAsync(new DateTime(2026, 6, 1), Timeout()), Is.EqualTo(1));
        Assert.That(await session.FirstUidSinceAsync(new DateTime(2026, 6, 1), Timeout()), Is.EqualTo(1), "12 MiB in the round are still within 16 MiB");

        await Assert.ThrowsAsync<MailboxAnswerTooLargeException>(() => session.FirstUidSinceAsync(new DateTime(2026, 6, 1), Timeout()));
        Assert.That(server.BytesSent, Is.LessThan(3 * sixMiB), "the third answer is not read to its end");
    }

    // A message has its own bytes on top of the round's: three messages of 10 MB go through a round whose other answers may take 16 MiB.
    [Test]
    public async Task Imap_MessagesHaveTheirOwnBytes_OnTopOfTheRound()
    {
        var messages = Enumerable.Range(1, 3).Select(uid => new ScriptedImapServer.Message(uid, 10, 10 * 1024 * 1024 / ScriptedImapServer.LineLength * ScriptedImapServer.LineLength)).ToArray();
        await using var server = new ScriptedImapServer(messages) { HonourPartial = true };
        await using var session = await Connector().OpenImapOnStreamAsync(await server.ConnectAsync(), Connection(MailboxProtocol.Imap), Timeout());

        var sizes = new List<int?>();
        foreach (var message in await session.ListAfterAsync(0, 50, Timeout()))
        {
            sizes.Add((await session.DownloadAsync(message.Uid, 25L * 1024 * 1024, Timeout()))?.Length);
        }

        Assert.That(sizes, Has.Count.EqualTo(3).And.All.EqualTo(messages[0].BodyLength), "30 MB of messages in one round");
    }

    [Test]
    public async Task Pop3_AUidlListingAnsweredWithoutEnd_IsCutOff_AsAnAnswerTooLarge()
    {
        await using var server = new ScriptedPop3Server(new ScriptedPop3Server.Message("u1", 72, 72)) { UidlAnswerBytes = Huge };
        await using var session = await Connector().OpenPop3OnStreamAsync(await server.ConnectAsync(), Connection(MailboxProtocol.Pop3), Timeout());

        var failure = await Assert.ThrowsAsync<MailboxAnswerTooLargeException>(() => session.ListAsync(100, Timeout()));

        Assert.Multiple(() =>
        {
            Assert.That(MailboxFailureClassifier.Categorize(failure!), Is.EqualTo(MailboxFailureCategories.AnswerTooLarge));
            Assert.That(server.BytesSent, Is.LessThan(FarBelowHuge), "the client stopped reading long before the end of the line");
        });
    }

    // ---- The guard itself ----

    [Test]
    public void TheGuard_CutsTheDownloadOff_AsSoonAsMoreThanTheLimitIsAnnouncedOrArrives()
    {
        using var announced = new MailKitMailboxConnector.SizeGuard(100, CancellationToken.None);
        using var arrived = new MailKitMailboxConnector.SizeGuard(100, CancellationToken.None);
        using var withinTheLimit = new MailKitMailboxConnector.SizeGuard(100, CancellationToken.None);

        announced.Report(0, 101);
        arrived.Report(101);
        withinTheLimit.Report(100, 100);
        withinTheLimit.Report(100);

        Assert.Multiple(() =>
        {
            Assert.That(announced.Exceeded, Is.True);
            Assert.That(announced.Token.IsCancellationRequested, Is.True);
            Assert.That(arrived.Exceeded, Is.True);
            Assert.That(withinTheLimit.Exceeded, Is.False);
            Assert.That(withinTheLimit.Token.IsCancellationRequested, Is.False);
        });
    }

    [Test]
    public async Task TheGuard_DoesNotTakeTheCallersOwnCancellationForItsOwn()
    {
        using var caller = new CancellationTokenSource();
        using var guard = new MailKitMailboxConnector.SizeGuard(100, caller.Token);

        await caller.CancelAsync();
        guard.Report(1_000);

        Assert.Multiple(() =>
        {
            Assert.That(guard.Token.IsCancellationRequested, Is.True);
            Assert.That(guard.Exceeded, Is.False, "the round was cancelled from outside; that is not a message that is too long");
        });
    }

    [Test]
    public async Task Imap_NothingAboveTheCursor_AsksNothing()
    {
        await using var server = new ScriptedImapServer(new ScriptedImapServer.Message(1, 10, 72), new ScriptedImapServer.Message(2, 10, 72));
        await using var session = await Connector().OpenImapOnStreamAsync(await server.ConnectAsync(), Connection(MailboxProtocol.Imap), Timeout());

        var listing = await session.ListAfterAsync(2, 50, Timeout());

        Assert.Multiple(() =>
        {
            Assert.That(listing, Is.Empty);
            Assert.That(server.Commands, Has.None.Contain("UID FETCH"));
        });
    }
}
