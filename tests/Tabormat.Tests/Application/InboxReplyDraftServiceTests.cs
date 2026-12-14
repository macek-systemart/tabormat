using Moq;
using Microsoft.EntityFrameworkCore;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Application.Services;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Repositories;
using Tabormat.Shared.DTOs;
using Tabormat.Tests.TestDoubles;

namespace Tabormat.Tests.Application;

/// <summary>
/// The draft of a reply an AI assistant writes for an e-mail of the mailbox (D-120): one per message, replaced by the next one, never sent by itself, discarded by the organizer,
/// and removed when any reply to the message goes out.
/// </summary>
[TestFixture]
public class InboxReplyDraftServiceTests
{
    private InboxFixture _f = null!;
    private InboxReplyDraftService _service = null!;

    [SetUp]
    public async Task SetUp()
    {
        _f = new InboxFixture();
        await _f.InitializeAsync();
        _service = new InboxReplyDraftService(new OrganizerRepository(_f.Db.Context), new InboxRepository(_f.Db.Context), _f.Time);
    }

    [TearDown]
    public void TearDown() => _f.Dispose();

    private Task<(InboxReplyDraftResponse? Response, string? Error, int StatusCode)> SaveAsync(
        Guid emailId, string body = "Dobrý den, děkujeme za zprávu.", string client = "Claude", Guid? userId = null, bool isAdmin = false, Guid? organizerId = null) =>
        _service.SaveAsync(organizerId ?? _f.OrganizerId, userId ?? _f.OwnerUserId, isAdmin, emailId, body, client);

    private Task<List<InboxReplyDraft>> DraftsAsync(Guid emailId) => _f.Db.Context.InboxReplyDrafts.AsNoTracking().Where(d => d.InboundEmailId == emailId).ToListAsync();

    [Test]
    public async Task ADraft_IsSavedWithTheTextTheClientAndTheTime_AndNothingIsQueued()
    {
        var email = await _f.AddEmailAsync();

        var (response, error, statusCode) = await SaveAsync(email.Id);

        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.Multiple(() =>
        {
            Assert.That(response!.Body, Is.EqualTo("Dobrý den, děkujeme za zprávu."));
            Assert.That(response.ClientName, Is.EqualTo("Claude"));
            Assert.That(response.CreatedAt, Is.EqualTo(InboxFixture.Now));
            Assert.That(response.UpdatedAt, Is.EqualTo(InboxFixture.Now));
            Assert.That(_f.Queued, Is.Empty, "a draft is not an e-mail");
        });
        var stored = (await DraftsAsync(email.Id)).Single();
        Assert.That(stored.CreatedByUserId, Is.EqualTo(_f.OwnerUserId));
    }

    [Test]
    public async Task ANewDraft_ReplacesTheOldOne_KeepsWhenItWasStarted_AndTakesTheNewClient()
    {
        var email = await _f.AddEmailAsync();
        await SaveAsync(email.Id, "První verze", "Claude");
        _f.Time.Advance(TimeSpan.FromMinutes(20));

        var (response, error, statusCode) = await SaveAsync(email.Id, "Druhá verze", "ChatGPT");

        Assert.That(statusCode, Is.EqualTo(200), error);
        var drafts = await DraftsAsync(email.Id);
        Assert.That(drafts, Has.Count.EqualTo(1), "a message has one draft");
        Assert.Multiple(() =>
        {
            Assert.That(drafts[0].Body, Is.EqualTo("Druhá verze"));
            Assert.That(drafts[0].ClientName, Is.EqualTo("ChatGPT"));
            Assert.That(drafts[0].CreatedAt, Is.EqualTo(InboxFixture.Now));
            Assert.That(response!.UpdatedAt, Is.EqualTo(InboxFixture.Now.AddMinutes(20)));
        });
    }

    [Test]
    public async Task TheText_IsTrimmed_AndItsLineBreaksAreOneKind()
    {
        var email = await _f.AddEmailAsync();

        await SaveAsync(email.Id, "  Dobrý den,\r\nděkujeme.  ");

        Assert.That((await DraftsAsync(email.Id)).Single().Body, Is.EqualTo("Dobrý den,\nděkujeme."));
    }

    [TestCase("")]
    [TestCase("   \r\n ")]
    public async Task AnEmptyText_IsRefused_AndNothingIsSaved(string body)
    {
        var email = await _f.AddEmailAsync();

        var (_, error, statusCode) = await SaveAsync(email.Id, body);

        Assert.That(statusCode, Is.EqualTo(400));
        Assert.That(error, Is.EqualTo(InboxReplyService.EmptyTextError));
        Assert.That(await DraftsAsync(email.Id), Is.Empty);
    }

    [Test]
    public async Task ATextOverTheLimit_IsRefused_AndTheOldDraftStays()
    {
        var email = await _f.AddEmailAsync();
        await SaveAsync(email.Id, "Platný koncept");

        var (_, error, statusCode) = await SaveAsync(email.Id, new string('a', InboxReplyDraft.BodyMaxLength + 1));

        Assert.That(statusCode, Is.EqualTo(400));
        Assert.That(error, Is.EqualTo(InboxReplyDraftService.TooLongError));
        Assert.That((await DraftsAsync(email.Id)).Single().Body, Is.EqualTo("Platný koncept"));
    }

    [Test]
    public async Task ATextAtTheLimit_IsSaved()
    {
        var email = await _f.AddEmailAsync();

        var (_, error, statusCode) = await SaveAsync(email.Id, new string('a', InboxReplyDraft.BodyMaxLength));

        Assert.That(statusCode, Is.EqualTo(200), error);
    }

    [Test]
    public async Task AnAutomaticMessage_GetsNoDraft_JustAsItGetsNoReply()
    {
        var email = await _f.AddEmailAsync(e => e.IsAutomatic = true);

        var (_, error, statusCode) = await SaveAsync(email.Id);

        Assert.That(statusCode, Is.EqualTo(400));
        Assert.That(error, Is.EqualTo(InboxReplyService.AutomaticMessageError));
        Assert.That(await DraftsAsync(email.Id), Is.Empty);
    }

    [Test]
    public async Task AMessageWithoutAnAddressToAnswer_GetsNoDraft()
    {
        var email = await _f.AddEmailAsync(e =>
        {
            e.FromAddress = string.Empty;
            e.ReplyTo = null;
        });

        var (_, error, statusCode) = await SaveAsync(email.Id);

        Assert.That(statusCode, Is.EqualTo(400));
        Assert.That(error, Is.EqualTo(InboxReplyService.NoReplyAddressError));
    }

    [Test]
    public async Task AMessageOfAnotherMailbox_ReadsLikeOneThatDoesNotExist_AndGetsNoDraft()
    {
        var foreign = await _f.AddForeignOrganizerAsync();
        var email = await _f.AddEmailAsync(organizerId: foreign.Organizer.Id);

        var (response, error, statusCode) = await SaveAsync(email.Id);

        Assert.That(statusCode, Is.EqualTo(404));
        Assert.That(error, Is.EqualTo(InboxService.MessageNotFound));
        Assert.That(response, Is.Null);
        Assert.That(await DraftsAsync(email.Id), Is.Empty);
    }

    [Test]
    public async Task AnotherOrganizer_CannotSaveOrDiscardInTheMailboxOfThisOne()
    {
        var foreign = await _f.AddForeignOrganizerAsync();
        var email = await _f.AddEmailAsync();
        await SaveAsync(email.Id, "Koncept majitele");

        var save = await SaveAsync(email.Id, "Cizí text", userId: foreign.Organizer.UserId, organizerId: _f.OrganizerId);
        var discard = await _service.DiscardAsync(_f.OrganizerId, foreign.Organizer.UserId, false, email.Id);

        Assert.That(save.StatusCode, Is.AnyOf(403, 404));
        Assert.That(discard.StatusCode, Is.AnyOf(403, 404));
        Assert.That((await DraftsAsync(email.Id)).Single().Body, Is.EqualTo("Koncept majitele"));
    }

    [Test]
    public async Task Discarding_RemovesTheDraft_AndTheSecondTimeThereIsNone()
    {
        var email = await _f.AddEmailAsync();
        await SaveAsync(email.Id);

        var first = await _service.DiscardAsync(_f.OrganizerId, _f.OwnerUserId, false, email.Id);
        var second = await _service.DiscardAsync(_f.OrganizerId, _f.OwnerUserId, false, email.Id);

        Assert.That(first.StatusCode, Is.EqualTo(204));
        Assert.That(second.StatusCode, Is.EqualTo(404));
        Assert.That(second.Error, Is.EqualTo(InboxReplyDraftService.DraftNotFound));
        Assert.That(await DraftsAsync(email.Id), Is.Empty);
    }

    [Test]
    public async Task ADraftOfOneMessage_IsNotTouchedByTheDiscardOfAnother()
    {
        var one = await _f.AddEmailAsync();
        var other = await _f.AddEmailAsync();
        await SaveAsync(one.Id, "Koncept jedna");
        await SaveAsync(other.Id, "Koncept dva");

        await _service.DiscardAsync(_f.OrganizerId, _f.OwnerUserId, false, one.Id);

        Assert.That(await DraftsAsync(one.Id), Is.Empty);
        Assert.That((await DraftsAsync(other.Id)).Single().Body, Is.EqualTo("Koncept dva"));
    }

    [Test]
    public async Task AReplyThatGoesOut_RemovesTheDraftOfTheMessage_AndOnlyOfThatOne()
    {
        var application = await _f.AddApplicationAsync("rodic@example.test");
        var answered = await _f.AddEmailAsync(e =>
        {
            e.FromAddress = "rodic@example.test";
            e.ApplicationId = application.Id;
            e.CampId = _f.CampId;
        });
        var other = await _f.AddEmailAsync();
        await SaveAsync(answered.Id, "Koncept k odeslání");
        await SaveAsync(other.Id, "Koncept jiné zprávy");

        var (response, error, statusCode) = await _f.CreateReplyService().ReplyAsync(
            _f.OrganizerId, _f.OwnerUserId, false, answered.Id, new InboxReplyRequest { Body = "Odpověď organizátora" }, null);

        Assert.That(statusCode, Is.EqualTo(202), error);
        Assert.That(response, Is.Not.Null);
        Assert.That(await DraftsAsync(answered.Id), Is.Empty, "the answer is sent, the draft is of no use");
        Assert.That((await DraftsAsync(other.Id)).Single().Body, Is.EqualTo("Koncept jiné zprávy"));
    }

    [Test]
    public async Task AReplyThatIsRefused_LeavesTheDraftWhereItWas()
    {
        var email = await _f.AddEmailAsync();
        await SaveAsync(email.Id, "Koncept zůstane");
        _f.OutboxAccepts = false;

        var (_, _, statusCode) = await _f.CreateReplyService().ReplyAsync(
            _f.OrganizerId, _f.OwnerUserId, false, email.Id, new InboxReplyRequest { Body = "Odpověď, kterou fronta nevezme" }, null);

        Assert.That(statusCode, Is.EqualTo(400));
        Assert.That((await DraftsAsync(email.Id)).Single().Body, Is.EqualTo("Koncept zůstane"));
    }

    [Test]
    public async Task WhenAnotherCallStoredADraftBetweenTheReadAndTheInsert_TheLaterTextOverwritesIt_NotAnError()
    {
        // The unique index of the draft of a message refuses the second insert (A4): the service reads the draft that won and writes its own text over it.
        var email = await _f.AddEmailAsync();
        var winner = new InboxReplyDraft { Id = Guid.NewGuid(), InboundEmailId = email.Id, Body = "Text, který vyhrál", ClientName = "ChatGPT", CreatedAt = InboxFixture.Now, UpdatedAt = InboxFixture.Now };
        var inbox = new Mock<IInboxRepository>();
        inbox.Setup(r => r.GetAsync(_f.OrganizerId, email.Id, It.IsAny<CancellationToken>())).ReturnsAsync(email);
        inbox.SetupSequence(r => r.GetDraftAsync(email.Id, It.IsAny<CancellationToken>())).ReturnsAsync((InboxReplyDraft?)null).ReturnsAsync(winner);
        inbox.Setup(r => r.TryAddDraftAsync(It.IsAny<InboxReplyDraft>(), It.IsAny<CancellationToken>())).ReturnsAsync(false);
        var service = new InboxReplyDraftService(new OrganizerRepository(_f.Db.Context), inbox.Object, _f.Time);

        var (response, error, statusCode) = await service.SaveAsync(_f.OrganizerId, _f.OwnerUserId, false, email.Id, "Pozdější text", "Claude");

        Assert.That(statusCode, Is.EqualTo(200), error);
        Assert.Multiple(() =>
        {
            Assert.That(winner.Body, Is.EqualTo("Pozdější text"));
            Assert.That(winner.ClientName, Is.EqualTo("Claude"));
            Assert.That(response!.Body, Is.EqualTo("Pozdější text"));
        });
        inbox.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task WhenTheDraftThatWonIsGoneAgain_TheMessageIsReportedMissing_NotACrash()
    {
        var email = await _f.AddEmailAsync();
        var inbox = new Mock<IInboxRepository>();
        inbox.Setup(r => r.GetAsync(_f.OrganizerId, email.Id, It.IsAny<CancellationToken>())).ReturnsAsync(email);
        inbox.Setup(r => r.GetDraftAsync(email.Id, It.IsAny<CancellationToken>())).ReturnsAsync((InboxReplyDraft?)null);
        inbox.Setup(r => r.TryAddDraftAsync(It.IsAny<InboxReplyDraft>(), It.IsAny<CancellationToken>())).ReturnsAsync(false);
        var service = new InboxReplyDraftService(new OrganizerRepository(_f.Db.Context), inbox.Object, _f.Time);

        var (response, error, statusCode) = await service.SaveAsync(_f.OrganizerId, _f.OwnerUserId, false, email.Id, "Text", "Claude");

        Assert.Multiple(() =>
        {
            Assert.That(response, Is.Null);
            Assert.That(error, Is.EqualTo(InboxService.MessageNotFound));
            Assert.That(statusCode, Is.EqualTo(404));
        });
    }
}
