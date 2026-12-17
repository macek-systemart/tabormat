using Moq;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Services.InboundMail;
using Tabormat.Shared.Enums;

namespace Tabormat.Tests.Application;

/// <summary>
/// To which camp and application a stored inbound message goes (E2c, D-096, D-100): by the e-mail of ours it answers, nothing else. Over a
/// mocked lookup; that the lookup is bound to the organizer is tested against PostgreSQL.
/// </summary>
[TestFixture]
public class InboundMailRouterTests
{
    private const string MessageDomain = "mail.example.test";

    private static readonly Guid OrganizerId = Guid.NewGuid();
    private static readonly Guid CampA = Guid.NewGuid();
    private static readonly Guid CampB = Guid.NewGuid();
    private static readonly Guid AppA1 = Guid.NewGuid();
    private static readonly Guid AppA2 = Guid.NewGuid();
    private static readonly Guid AppB1 = Guid.NewGuid();

    private static readonly Guid SentToA1 = Guid.NewGuid();
    private static readonly Guid SentToA1Older = Guid.NewGuid();
    private static readonly Guid SentBulkA = Guid.NewGuid();
    private static readonly Guid SentBulkAB = Guid.NewGuid();

    // An answer from the mailbox to a message that is at no application (any more).
    private static readonly Guid AnswerOfNoApplication = Guid.NewGuid();

    private Mock<IInboundMailRoutingRepository> _routing = null!;
    private InboundMailRouter _router = null!;

    [SetUp]
    public void SetUp()
    {
        _routing = new Mock<IInboundMailRoutingRepository>();
        _routing.Setup(r => r.FindApplicationsBySentMessagesAsync(
                It.IsAny<Guid>(), It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new InboundSentMessages([], false));
        _routing.Setup(r => r.FindApplicationsBySentMessagesAsync(OrganizerId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid _, IReadOnlyCollection<Guid> ids, IReadOnlyCollection<string> providerIds, CancellationToken _) =>
                new InboundSentMessages([.. ids.SelectMany(SentTo), .. providerIds.SelectMany(SentViaSes)], ids.Contains(AnswerOfNoApplication)));

        _router = new InboundMailRouter(_routing.Object);
    }

    private static IEnumerable<InboundApplicationRef> SentTo(Guid emailMessageId)
    {
        if (emailMessageId == SentToA1 || emailMessageId == SentToA1Older)
        {
            yield return new InboundApplicationRef(AppA1, CampA);
        }
        else if (emailMessageId == SentBulkA)
        {
            yield return new InboundApplicationRef(AppA1, CampA);
            yield return new InboundApplicationRef(AppA2, CampA);
        }
        else if (emailMessageId == SentBulkAB)
        {
            yield return new InboundApplicationRef(AppA1, CampA);
            yield return new InboundApplicationRef(AppB1, CampB);
        }
    }

    // The identifier Amazon SES gave back for an e-mail to the parent of AppA1 (ApplicationEmailLog.ProviderMessageId).
    private const string SesId = "0102018e1b2c3d4e-000000";

    private static IEnumerable<InboundApplicationRef> SentViaSes(string providerMessageId)
    {
        if (providerMessageId == SesId)
        {
            yield return new InboundApplicationRef(AppA1, CampA);
        }
    }

    private static string Id(Guid emailMessageId) => $"{emailMessageId:N}@{MessageDomain}";

    private Task<InboundRouting> RouteAsync(string[]? inReplyTo = null, string[]? references = null) =>
        _router.RouteAsync(OrganizerId, inReplyTo ?? [], references ?? []);

    private static InboundRouting Nothing => new(null, null, InboundAssignmentSource.None);

    [Test]
    public async Task AMessageWithoutAThread_GoesNowhere_AndNothingIsLookedUp()
    {
        Assert.That(await RouteAsync(), Is.EqualTo(Nothing));
        _routing.Verify(r => r.FindApplicationsBySentMessagesAsync(It.IsAny<Guid>(), It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task AThreadThatNamesNoEmailOfOurs_GoesNowhere()
    {
        var routing = await RouteAsync(inReplyTo: [Id(Guid.NewGuid())], references: [Id(Guid.NewGuid())]);

        Assert.That(routing, Is.EqualTo(Nothing));
    }

    // The message is in the mailbox of one organizer; an e-mail of another one that it names is not a reason to look at his data.
    [Test]
    public async Task Thread_IsLookedUpOnlyForTheOrganizerOfTheMessage()
    {
        await RouteAsync(inReplyTo: [Id(SentToA1)]);

        _routing.Verify(r => r.FindApplicationsBySentMessagesAsync(OrganizerId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<CancellationToken>()), Times.Once);
        _routing.Verify(r => r.FindApplicationsBySentMessagesAsync(It.Is<Guid>(id => id != OrganizerId), It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task InReplyTo_ToAnEmailOfOurs_AssignsTheApplication()
    {
        var routing = await RouteAsync(inReplyTo: ["someone-else@mail.example.test", Id(SentToA1)]);

        Assert.That(routing, Is.EqualTo(new InboundRouting(CampA, AppA1, InboundAssignmentSource.Thread)));
    }

    [Test]
    public async Task References_NewestFirst_TheClosestEmailOfOursDecides()
    {
        var routing = await RouteAsync(references: ["outside@mail.example.test", Id(SentToA1), Id(SentBulkAB)]);

        Assert.That(routing, Is.EqualTo(new InboundRouting(CampA, AppA1, InboundAssignmentSource.Thread)));
    }

    [Test]
    public async Task References_AnEmailThatNamesNothing_IsSkipped_TheNextOneIsTried()
    {
        var unknown = Id(Guid.NewGuid());

        var routing = await RouteAsync(references: [unknown, Id(SentToA1Older)]);

        Assert.That(routing, Is.EqualTo(new InboundRouting(CampA, AppA1, InboundAssignmentSource.Thread)));
    }

    // The organizer took the answered message away from the application: the invoice the conversation began with must not bring the next one back.
    [TestCase(true)]
    [TestCase(false)]
    public async Task AnAnswerFromTheMailbox_ThatNamesNoApplication_Ends_TheSearch(bool inReplyTo)
    {
        var routing = await RouteAsync(inReplyTo: inReplyTo ? [Id(AnswerOfNoApplication)] : [], references: [Id(AnswerOfNoApplication), Id(SentToA1)]);

        Assert.That(routing, Is.EqualTo(Nothing));
    }

    [Test]
    public async Task InReplyTo_WinsOverReferences()
    {
        var routing = await RouteAsync(inReplyTo: [Id(SentBulkA)], references: [Id(SentToA1)]);

        Assert.That(routing, Is.EqualTo(new InboundRouting(CampA, null, InboundAssignmentSource.None)), "the parent names two applications; an older e-mail does not give the answer it could not");
    }

    [Test]
    public async Task AnswerToABulkEmail_OfOneCamp_GivesTheCampOnly()
    {
        var routing = await RouteAsync(inReplyTo: [Id(SentBulkA)]);

        Assert.That(routing, Is.EqualTo(new InboundRouting(CampA, null, InboundAssignmentSource.None)));
    }

    [Test]
    public async Task AnswerToABulkEmail_OfSeveralCamps_GivesNothing()
    {
        var routing = await RouteAsync(inReplyTo: [Id(SentBulkAB)]);

        Assert.That(routing, Is.EqualTo(Nothing));
    }

    [Test]
    public async Task Thread_IsLookedUpForAtMostTenEmailsOfOurs()
    {
        var chain = Enumerable.Range(0, 40).Select(_ => Id(Guid.NewGuid())).ToArray();

        var routing = await RouteAsync(references: chain);

        Assert.Multiple(() =>
        {
            Assert.That(routing, Is.EqualTo(Nothing));
            _routing.Verify(r => r.FindApplicationsBySentMessagesAsync(OrganizerId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<CancellationToken>()), Times.Exactly(InboundMailRouter.MaxThreadLookups));
        });
    }

    // Amazon SES replaces our Message-ID with <id@region.amazonses.com> and gives the same id back in its answer, so a reply to such an e-mail
    // names the application only by that id (E5, D-100).
    [TestCase("0102018e1b2c3d4e-000000@eu-central-1.amazonses.com")]
    [TestCase("0102018e1b2c3d4e-000000@email.amazonses.com")]
    [TestCase("0102018e1b2c3d4e-000000@AMAZONSES.COM")]
    public async Task ReplyToAnEmailSentThroughSes_IsAssignedByTheIdOfTheProvider(string messageId)
    {
        var routing = await RouteAsync(inReplyTo: [messageId]);

        Assert.That(routing, Is.EqualTo(new InboundRouting(CampA, AppA1, InboundAssignmentSource.Thread)));
    }

    [Test]
    public async Task ReplyToAnEmailSentThroughSes_InTheChainOfReferences_IsAssigned()
    {
        var routing = await RouteAsync(references: ["abc@mail.example.test", $"{SesId}@eu-central-1.amazonses.com"]);

        Assert.That(routing, Is.EqualTo(new InboundRouting(CampA, AppA1, InboundAssignmentSource.Thread)));
    }

    // Only the domain of SES makes the local part an identifier of the provider: the same text at another host is the identifier of that host.
    [TestCase("0102018e1b2c3d4e-000000@mail.example.test")]
    [TestCase("0102018e1b2c3d4e-000000@amazonses.com.evil.test")]
    [TestCase("0102018e1b2c3d4e-000000@notamazonses.com")]
    public async Task IdentifierOfSesShape_AtAnotherHost_IsNotLookedUp(string messageId)
    {
        var routing = await RouteAsync(inReplyTo: [messageId]);

        Assert.Multiple(() =>
        {
            Assert.That(routing, Is.EqualTo(Nothing));
            _routing.Verify(r => r.FindApplicationsBySentMessagesAsync(It.IsAny<Guid>(), It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<CancellationToken>()), Times.Never);
        });
    }

    [Test]
    public async Task OurOwnMessageId_AndTheIdOfTheProvider_AreLookedUpTogether()
    {
        await RouteAsync(inReplyTo: [Id(SentToA1), $"{SesId}@eu-central-1.amazonses.com"]);

        _routing.Verify(r => r.FindApplicationsBySentMessagesAsync(
            OrganizerId,
            It.Is<IReadOnlyCollection<Guid>>(ids => ids.Single() == SentToA1),
            It.Is<IReadOnlyCollection<string>>(ids => ids.Single() == SesId),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task Identifiers_ThatAreNotOurs_AreNeverLookedUp()
    {
        await RouteAsync(inReplyTo: ["abc@mail.example.test"], references: ["def@mail.example.test", "not-a-guid-at-all-xxxxxxxxxxxxxxxx@x.test"]);

        _routing.Verify(r => r.FindApplicationsBySentMessagesAsync(It.IsAny<Guid>(), It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<IReadOnlyCollection<string>>(), It.IsAny<CancellationToken>()), Times.Never);
    }
}
