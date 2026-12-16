using Tabormat.Application.Services.InboundMail;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Repositories;
using Tabormat.Tests.TestDoubles;

namespace Tabormat.Tests.Application;

/// <summary>
/// The thread of a received message: from its headers alone, within one organizer, and never by connecting two threads. The mailbox is the real repository over EF InMemory; the same rules over
/// PostgreSQL, and the migration that filled the keys of older mail, are in <c>MailThreadBackfillTests</c>.
/// </summary>
[TestFixture]
public class MailThreadResolverTests
{
    private InboxFixture _f = null!;
    private MailThreadResolver _resolver = null!;

    [SetUp]
    public async Task SetUp()
    {
        _f = new InboxFixture();
        await _f.InitializeAsync();
        _resolver = new MailThreadResolver(new InboundMailRoutingRepository(_f.Db.Context));
    }

    [TearDown]
    public void TearDown() => _f.Dispose();

    private Task<Guid> ResolveAsync(string? messageId = null, string? inReplyTo = null, string[]? references = null, Guid? id = null, Guid? organizerId = null) =>
        _resolver.ResolveAsync(new InboundEmail
        {
            Id = id ?? Guid.NewGuid(), OrganizerId = organizerId ?? _f.OrganizerId, MessageIdHeader = messageId, InReplyTo = inReplyTo, References = string.Join(' ', references ?? [])
        });

    // ---------- without a known message ----------

    [Test]
    public async Task AMessageWithoutHeaders_StandsAlone()
    {
        var id = Guid.NewGuid();

        Assert.That(await ResolveAsync(id: id), Is.EqualTo(id));
    }

    [Test]
    public async Task AFirstMessage_HasTheKeyOfItsMessageId_WhichItsAnswersName_WhicheverComesFirst()
    {
        var first = await ResolveAsync(messageId: "first@mail.example.test");
        var answer = await ResolveAsync(messageId: "answer@mail.example.test", inReplyTo: "first@mail.example.test");
        var later = await ResolveAsync(messageId: "later@mail.example.test", inReplyTo: "answer@mail.example.test", references: ["first@mail.example.test", "answer@mail.example.test"]);

        // Nothing is stored here, so none of them knew another: the oldest identifier is enough.
        Assert.That(new[] { answer, later }, Is.All.EqualTo(first));
    }

    [Test]
    public async Task TwoAnswersToAMessageTheMailboxNeverGot_Meet()
    {
        Assert.That(
            await ResolveAsync(messageId: "a@x.test", inReplyTo: "outside@x.test", references: ["outside@x.test"]),
            Is.EqualTo(await ResolveAsync(messageId: "b@x.test", inReplyTo: "outside@x.test")));
    }

    [Test]
    public async Task ThePartOfAnIdentifierOfOurs_DecidesWhateverTheDomain()
    {
        var sent = Guid.NewGuid();

        Assert.That(await ResolveAsync(messageId: "a@x.test", inReplyTo: $"{sent:N}@one.example.test"), Is.EqualTo(sent));
        Assert.That(await ResolveAsync(messageId: "b@x.test", inReplyTo: $"{sent:N}@two.example.test"), Is.EqualTo(sent));
    }

    // ---------- the nearest known message ----------

    [Test]
    public async Task AnAnswer_JoinsTheThreadOfTheMessageItAnswers()
    {
        var known = await _f.AddEmailAsync(e => e.ThreadKey = Guid.NewGuid());

        Assert.That(await ResolveAsync(messageId: "a@x.test", inReplyTo: known.MessageIdHeader), Is.EqualTo(known.ThreadKey));
    }

    [Test]
    public async Task AnAnswerToAnAnswerSentFromTheMailbox_JoinsTheThreadOfTheMessageThatWasAnswered()
    {
        var known = await _f.AddEmailAsync(e => e.ThreadKey = Guid.NewGuid());
        var reply = await _f.AddReplyAsync(known);

        Assert.That(await ResolveAsync(messageId: "a@x.test", inReplyTo: $"{reply.EmailMessageId:N}@mail.example.test"), Is.EqualTo(known.ThreadKey));
    }

    [Test]
    public async Task AnAnswerToAnEmailAboutAnApplication_JoinsItsThread_AlsoByTheIdentifierOfSes()
    {
        var application = await _f.AddApplicationAsync("jana@example.test");
        var sent = await _f.AddSentEmailAsync(application, l => { l.ProviderMessageId = "0102018e1b2c3d4e-000000"; l.ThreadKey = Guid.NewGuid(); });

        Assert.That(await ResolveAsync(inReplyTo: $"{sent.EmailMessageId:N}@mail.example.test"), Is.EqualTo(sent.ThreadKey));
        Assert.That(await ResolveAsync(inReplyTo: "0102018e1b2c3d4e-000000@eu-central-1.amazonses.com"), Is.EqualTo(sent.ThreadKey));
        Assert.That(await ResolveAsync(inReplyTo: "0102018e1b2c3d4e-000000@mail.example.test"), Is.Not.EqualTo(sent.ThreadKey), "only an identifier of SES is one");
    }

    [Test]
    public async Task InALongChain_TheNearestKnownMessageDecides_HoweverFarItIs()
    {
        var older = await _f.AddEmailAsync(e => { e.MessageIdHeader = "m3@x.test"; e.ThreadKey = Guid.NewGuid(); });
        var nearer = await _f.AddEmailAsync(e => { e.MessageIdHeader = "m40@x.test"; e.ThreadKey = Guid.NewGuid(); });
        var chain = Enumerable.Range(0, 100).Select(i => $"m{i}@x.test").ToArray();

        Assert.Multiple(async () =>
        {
            Assert.That(await ResolveAsync(references: chain), Is.EqualTo(nearer.ThreadKey));
            Assert.That(await ResolveAsync(references: chain[..40]), Is.EqualTo(older.ThreadKey));
            Assert.That(await ResolveAsync(references: chain[..3]), Is.EqualTo(MailThreadKey.Of("m0@x.test")));
        });
    }

    [Test]
    public async Task InReplyTo_GoesBeforeReferences()
    {
        var answered = await _f.AddEmailAsync(e => { e.MessageIdHeader = "answered@x.test"; e.ThreadKey = Guid.NewGuid(); });
        await _f.AddEmailAsync(e => { e.MessageIdHeader = "newest@x.test"; e.ThreadKey = Guid.NewGuid(); });

        Assert.That(await ResolveAsync(inReplyTo: "answered@x.test", references: ["answered@x.test", "newest@x.test"]), Is.EqualTo(answered.ThreadKey));
    }

    // ---------- what must not join ----------

    [Test]
    public async Task AMessageThatNamesTwoThreads_JoinsOne_AndConnectsNothing()
    {
        var one = await _f.AddEmailAsync(e => { e.MessageIdHeader = "one@x.test"; e.ThreadKey = Guid.NewGuid(); });
        var two = await _f.AddEmailAsync(e => { e.MessageIdHeader = "two@x.test"; e.ThreadKey = Guid.NewGuid(); });

        var key = await ResolveAsync(messageId: "stranger@evil.example", references: ["one@x.test", "two@x.test"]);

        var stored = await _f.Db.ReadAsync(c => Task.FromResult(c.InboundEmails.ToDictionary(e => e.Id, e => e.ThreadKey)));
        Assert.Multiple(() =>
        {
            Assert.That(key, Is.EqualTo(two.ThreadKey));
            Assert.That(stored[one.Id], Is.EqualTo(one.ThreadKey));
            Assert.That(stored[two.Id], Is.EqualTo(two.ThreadKey));
        });
    }

    [Test]
    public async Task AMessageOfAnotherOrganizer_IsNeverJoined()
    {
        var (foreign, camp) = await _f.AddForeignOrganizerAsync();
        var received = await _f.AddEmailAsync(e => { e.MessageIdHeader = "foreign@x.test"; e.ThreadKey = Guid.NewGuid(); }, organizerId: foreign.Id);
        var reply = await _f.AddReplyAsync(received);
        var sent = await _f.AddSentEmailAsync(await _f.AddApplicationAsync("petr@example.test", campId: camp.Id), l => l.ThreadKey = Guid.NewGuid());

        Assert.Multiple(async () =>
        {
            Assert.That(await ResolveAsync(inReplyTo: "foreign@x.test"), Is.Not.EqualTo(received.ThreadKey));
            Assert.That(await ResolveAsync(inReplyTo: $"{reply.EmailMessageId:N}@mail.example.test"), Is.Not.EqualTo(received.ThreadKey));
            Assert.That(await ResolveAsync(inReplyTo: $"{sent.EmailMessageId:N}@mail.example.test"), Is.Not.EqualTo(sent.ThreadKey));
            Assert.That(await ResolveAsync(inReplyTo: "foreign@x.test", organizerId: foreign.Id), Is.EqualTo(received.ThreadKey), "its own organizer finds it");
        });
    }

    // The mailbox stores a message with the Message-ID of another one without it (MessageIdHeader null): the copied identifier must not put it into that message's thread either.
    [Test]
    public async Task AMessageWhoseIdentifierWasTakenFromIt_StandsAlone()
    {
        var id = Guid.NewGuid();
        var original = await ResolveAsync(messageId: "copied@x.test");

        Assert.That(await ResolveAsync(messageId: null, id: id), Is.EqualTo(id).And.Not.EqualTo(original));
    }
}
