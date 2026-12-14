using Moq;
using Tabormat.Application.Services;
using Tabormat.Domain.Entities;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;
using Tabormat.Tests.TestDoubles;

using CampApplication = Tabormat.Domain.Entities.Application;

namespace Tabormat.Tests.Application;

/// <summary>
/// What the mailbox says the organizer has to check before he sends the draft of a reply that an AI assistant wrote (D-120, third correction round): the text of the draft (judged by the
/// guard of the texts, which lives in the API and is a double here), the address the reply goes to, the check of the sender, and whether the address is the family's (D-120, fourth
/// correction round). The server counts them whenever it builds the detail of the e-mail, whichever way it is asked for.
/// </summary>
[TestFixture]
public class InboxServiceDraftWarningsTests
{
    private InboxFixture _f = null!;
    private InboxService _service = null!;
    private CampApplication _application = null!;

    // The sender of the e-mails of the fixture, who is the parent of this application: a draft that is answered to him goes to the family.
    private const string SenderAddress = "jana@example.test";

    [SetUp]
    public async Task SetUp()
    {
        _f = new InboxFixture();
        await _f.InitializeAsync();
        _service = _f.CreateService();
        _application = await _f.AddApplicationAsync(SenderAddress, guardianEmail: "zastupce@example.test", secondGuardianEmail: "druhy@example.test");
    }

    [TearDown]
    public void TearDown() => _f.Dispose();

    private async Task<InboundEmail> EmailWithDraftAsync(Action<InboundEmail>? configure = null, string body = "Dobrý den, děkujeme za zprávu.", bool assigned = true)
    {
        var email = await _f.AddEmailAsync(e =>
        {
            e.ApplicationId = assigned ? _application.Id : null;
            configure?.Invoke(e);
        });
        await _f.Db.SeedAsync(new InboxReplyDraft
        {
            Id = Guid.NewGuid(), InboundEmailId = email.Id, CreatedByUserId = _f.OwnerUserId, ClientName = "Claude", Body = body, CreatedAt = InboxFixture.Now, UpdatedAt = InboxFixture.Now,
        });
        return email;
    }

    private async Task<InboxReplyDraftResponse> DraftOfAsync(Guid emailId)
    {
        var (detail, error, status) = await _service.GetAsync(_f.OrganizerId, _f.OwnerUserId, false, emailId);
        Assert.That(status, Is.EqualTo(200), error);
        return detail!.AiReplyDraft!;
    }

    [Test]
    public async Task ADraftOfAVerifiedSender_ThatAnswersToTheSender_AndHoldsNothingThatTheGuardFinds_HasNoWarning()
    {
        var email = await EmailWithDraftAsync(e => e.SenderVerification = SenderVerificationStatus.Verified);

        Assert.That((await DraftOfAsync(email.Id)).Warnings, Is.Empty);
    }

    [TestCase(SenderVerificationStatus.Unknown)]
    [TestCase(SenderVerificationStatus.Unverified)]
    [TestCase(SenderVerificationStatus.Failed)]
    public async Task ASenderThatIsNotVerified_IsAWarning(SenderVerificationStatus status)
    {
        var email = await EmailWithDraftAsync(e => e.SenderVerification = status);

        Assert.That((await DraftOfAsync(email.Id)).Warnings, Is.EqualTo(new[] { InboxReplyDraftWarning.SenderNotVerified }));
    }

    [Test]
    public async Task AReplyToAnotherAddressThanTheSender_IsAWarning_ButTheSameAddressInAnotherCaseIsNot()
    {
        var other = await EmailWithDraftAsync(e =>
        {
            e.SenderVerification = SenderVerificationStatus.Verified;
            e.ReplyTo = "Kancelář <kancelar@example.test>";
        });
        var same = await EmailWithDraftAsync(e =>
        {
            e.SenderVerification = SenderVerificationStatus.Verified;
            e.ReplyTo = "JANA@Example.test";
        });

        Assert.Multiple(async () =>
        {
            Assert.That((await DraftOfAsync(other.Id)).Warnings, Is.EqualTo(new[] { InboxReplyDraftWarning.ReplyAddressDiffers, InboxReplyDraftWarning.RecipientNotGuardian }),
                "the other address is none of the family's either");
            Assert.That((await DraftOfAsync(same.Id)).Warnings, Is.Empty);
        });
    }

    // ===== RecipientNotGuardian (D-120, fourth correction round; D-121): the answer goes to somebody the family does not know =====

    [TestCase(SenderAddress, TestName = "the_address_of_the_parent_is_the_family")]
    [TestCase("  JANA@Example.TEST ", TestName = "the_address_of_the_parent_in_another_case_is_the_family")]
    public async Task AReplyToTheAccountOfTheParentOfTheAssignedApplication_HasNoWarningAboutTheRecipient(string replyTo)
    {
        var email = await EmailWithDraftAsync(e =>
        {
            e.SenderVerification = SenderVerificationStatus.Verified;
            e.ReplyTo = replyTo;
        });

        Assert.That((await DraftOfAsync(email.Id)).Warnings, Has.No.Member(InboxReplyDraftWarning.RecipientNotGuardian));
    }

    // D-121: the address of a guardian is a text the parent wrote and nobody verified, so it does not switch the warning off (the second guardian's address is free: a parent who writes there
    // the address of another family would have the answer to that family pass as an answer to his own).
    [TestCase("zastupce@example.test", TestName = "the_address_of_the_guardian_is_no_proof")]
    [TestCase("druhy@example.test", TestName = "the_address_of_the_second_guardian_is_no_proof")]
    [TestCase("  DRUHY@Example.TEST ", TestName = "the_address_of_the_second_guardian_in_another_case_is_no_proof")]
    public async Task AReplyToTheAddressOfAGuardianOfTheAssignedApplication_HasTheWarningAboutTheRecipient(string replyTo)
    {
        var email = await EmailWithDraftAsync(e =>
        {
            e.SenderVerification = SenderVerificationStatus.Verified;
            e.ReplyTo = replyTo;
        });

        Assert.That((await DraftOfAsync(email.Id)).Warnings, Has.Member(InboxReplyDraftWarning.RecipientNotGuardian));
    }

    // The probe R2 of the fifth round: a message of family B, assigned to the application of A, whose second guardian is the address of B.
    [Test]
    public async Task AnAnswerToAnotherFamily_WhoseAddressTheParentWroteAsHisSecondGuardian_HasTheWarning()
    {
        var attacker = await _f.AddApplicationAsync("utocnik@example.test", secondGuardianEmail: "obet@example.test");
        var email = await EmailWithDraftAsync(e =>
        {
            e.ApplicationId = attacker.Id;
            e.FromAddress = "obet@example.test";
            e.SenderVerification = SenderVerificationStatus.Verified;
        });

        Assert.That((await DraftOfAsync(email.Id)).Warnings, Is.EqualTo(new[] { InboxReplyDraftWarning.RecipientNotGuardian }));
    }

    [Test]
    public async Task AMessageThatIsAssignedToNoApplication_HasTheWarning_EvenWhenItIsAnsweredToTheSender()
    {
        var email = await EmailWithDraftAsync(e => e.SenderVerification = SenderVerificationStatus.Verified, assigned: false);

        Assert.That((await DraftOfAsync(email.Id)).Warnings, Is.EqualTo(new[] { InboxReplyDraftWarning.RecipientNotGuardian }));
    }

    [Test]
    public async Task AStrangerWhoAsksForTheAnswerToAnAddressOfHisOwn_IsTheWarning_EvenWhenHisDomainIsVerified()
    {
        var email = await EmailWithDraftAsync(e =>
        {
            e.FromAddress = "utocnik@evil.example";
            e.SenderVerification = SenderVerificationStatus.Verified;
        });

        Assert.That((await DraftOfAsync(email.Id)).Warnings, Is.EqualTo(new[] { InboxReplyDraftWarning.RecipientNotGuardian }), "a verified sender is the owner of his own address, not a member of the family");
    }

    [Test]
    public async Task AMessageThatIsAssignedToAnotherFamily_HasTheWarning()
    {
        var other = await _f.AddApplicationAsync("jina-rodina@example.test");
        var email = await EmailWithDraftAsync(e =>
        {
            e.ApplicationId = other.Id;
            e.SenderVerification = SenderVerificationStatus.Verified;
        });

        Assert.That((await DraftOfAsync(email.Id)).Warnings, Is.EqualTo(new[] { InboxReplyDraftWarning.RecipientNotGuardian }));
    }

    [Test]
    public async Task AReplyToTheAccountWhileTheMessageCameFromAnotherAddress_HasOnlyTheWarningAboutTheDifferentAddress()
    {
        var email = await EmailWithDraftAsync(e =>
        {
            e.FromAddress = "zastupce@example.test";
            e.SenderVerification = SenderVerificationStatus.Verified;
            e.ReplyTo = SenderAddress;
        });

        Assert.That((await DraftOfAsync(email.Id)).Warnings, Is.EqualTo(new[] { InboxReplyDraftWarning.ReplyAddressDiffers }));
    }

    [Test]
    public async Task TheWarningsOfTheText_AreKept_InOrder_AndOnce_AndTheCheckerKnowsWhoseMailboxItIs()
    {
        var email = await EmailWithDraftAsync(e => e.SenderVerification = SenderVerificationStatus.Failed, "Platba na 987654321/0100, mapa https://evil.example/mapa");
        _f.DraftChecker.Setup(c => c.CheckAsync(_f.OrganizerId, _f.OwnerUserId, false, "Platba na 987654321/0100, mapa https://evil.example/mapa", It.IsAny<CancellationToken>()))
            .ReturnsAsync([InboxReplyDraftWarning.ForeignAccount, InboxReplyDraftWarning.ForeignLink, InboxReplyDraftWarning.ForeignLink]);

        var warnings = (await DraftOfAsync(email.Id)).Warnings;

        Assert.That(warnings, Is.EqualTo(new[] { InboxReplyDraftWarning.ForeignLink, InboxReplyDraftWarning.ForeignAccount, InboxReplyDraftWarning.SenderNotVerified }));
    }

    [Test]
    public async Task TheWarningsOfTheMessage_AreAfterTheOnesOfTheText_InTheOrderOfTheEnum()
    {
        var email = await EmailWithDraftAsync(e =>
        {
            e.SenderVerification = SenderVerificationStatus.Unverified;
            e.ReplyTo = "kancelar@example.test";
        }, assigned: false);
        _f.DraftChecker.Setup(c => c.CheckAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<bool>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([InboxReplyDraftWarning.HiddenCharacter]);

        var warnings = (await DraftOfAsync(email.Id)).Warnings;

        Assert.That(warnings, Is.EqualTo(new[]
        {
            InboxReplyDraftWarning.HiddenCharacter, InboxReplyDraftWarning.ReplyAddressDiffers, InboxReplyDraftWarning.SenderNotVerified, InboxReplyDraftWarning.RecipientNotGuardian,
        }));
    }

    [Test]
    public async Task AMessageWithoutADraft_HasNoDraft_AndTheTextIsNotJudged()
    {
        var email = await _f.AddEmailAsync();

        var (detail, _, status) = await _service.GetAsync(_f.OrganizerId, _f.OwnerUserId, false, email.Id);

        Assert.That(status, Is.EqualTo(200));
        Assert.That(detail!.AiReplyDraft, Is.Null);
        _f.DraftChecker.Verify(c => c.CheckAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<bool>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task TheDetailAnAssignmentAnswersWith_CarriesTheWarningsToo()
    {
        var email = await EmailWithDraftAsync(e => e.SenderVerification = SenderVerificationStatus.Unverified);

        // An assignment that is taken away leaves nothing to compare the address with: the answer says so at once.
        var (detail, _, status) = await _service.AssignAsync(_f.OrganizerId, _f.OwnerUserId, false, email.Id, new AssignInboxMessageRequest());

        Assert.That(status, Is.EqualTo(200));
        Assert.That(detail!.AiReplyDraft!.Warnings, Is.EqualTo(new[] { InboxReplyDraftWarning.SenderNotVerified, InboxReplyDraftWarning.RecipientNotGuardian }));
    }
}
