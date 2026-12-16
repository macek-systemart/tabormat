using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Tabormat.Api.IntegrationTests.Authz;
using System.Text.Json.Nodes;
using Tabormat.Api.Mcp;
using Tabormat.Api.Mcp.Tools;
using Tabormat.Application.Services;
using Tabormat.Domain.Entities;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests.Mcp;

/// <summary>
/// N3 of the fourth correction round (D-120), as the fifth round made it (D-121): an assistant saves the attachment of an e-mail for the family only when the sender is verified and its
/// address is the e-mail of the parent's account of that application. A mail from a stranger (even a verified one: a stranger has an address of his own), an unverified one with the address of
/// the parent (a forgery) and one from the address a parent wrote as his second guardian (a text nobody verified, through the assistant or through the form of the app) is saved by a person in the
/// app, because the family reads what lands among its documents and files. The person in the app (REST) is not bound by it, which the tests of the inbox API show.
/// </summary>
[TestFixture]
public class McpInboxAttachmentSenderTests
{
    private const string Stranger = "utocnik@evil.example";

    private McpReadWorld _world = null!;

    [OneTimeSetUp]
    public async Task SetUp() => _world = await McpReadWorld.BuildAsync(new Dictionary<string, string?>
    {
        ["Mcp:ReadPermitLimit"] = "5000",
        ["Mcp:WritePermitLimit"] = "5000",
        ["Mcp:EmailEffectsPerUserPerHour"] = "5000",
    });

    [OneTimeTearDown]
    public void TearDown() => _world.Dispose();

    private AuthzContext Fresh() => new(_world.Scenario);

    private async Task<McpAuditEntry> LastAuditAsync(string tool)
    {
        var userId = _world.SessionOf(Actor.OrganizerA).UserId;
        return await _world.WithDbAsync(db => db.McpAuditEntries.AsNoTracking().Where(e => e.UserId == userId && e.Tool == tool).OrderByDescending(e => e.CreatedAt).FirstAsync());
    }

    // A refusal that repeats within a minute is written to the audit once (the dedupe of McpAuditService), and a test of the audit asserts the entry of its own call: the clock of the host stands
    // still, so without the step the last entry could be a refusal of an earlier test (the assertion would pass for the wrong call) or a different entry that came after it.
    private void StepPastTheDedupeWindowOfRejections() =>
        _world.Host.Time.Advance(Tabormat.Infrastructure.OAuth.McpAuditService.RejectedDedupeWindow + TimeSpan.FromSeconds(1));

    private Task<string> GuardianOfAsync(Guid applicationId) =>
        _world.WithDbAsync(db => db.PrimaryGuardians.Where(g => g.ApplicationId == applicationId).Select(g => g.Email).SingleAsync());

    private Task<int> FilesOfAsync(Guid applicationId) => _world.WithDbAsync(db => db.ApplicationFiles.CountAsync(f => f.ApplicationId == applicationId));

    private Task<int> DocumentsOfAsync(Guid applicationId) => _world.WithDbAsync(db => db.ApplicationDocuments.CountAsync(d => d.ApplicationId == applicationId));

    private async Task<(Guid ApplicationId, Guid EmailId, Guid AttachmentId)> MailAsync(string? from, SenderVerificationStatus verification, Func<Guid, Task<string>>? secondGuardian = null)
    {
        var applicationId = await Fresh().IdAsync("application!");
        if (secondGuardian is not null)
        {
            from = await secondGuardian(applicationId);
        }

        from ??= await GuardianOfAsync(applicationId);
        var (emailId, attachmentId) = await _world.Scenario.SeedInboxEmailAsync(from, "Odesílatel", "Příloha", "Posílám přílohu.", "priloha.pdf", verification);
        return (applicationId, emailId, attachmentId);
    }

    private Task<RawMcp.Reply> SaveFileAsync(Guid applicationId, Guid emailId, Guid attachmentId) =>
        _world.CallAsync(Actor.OrganizerA, "save_inbox_attachment_as_file", new { emailId, attachmentId, applicationId });

    private Task<RawMcp.Reply> SaveDocumentAsync(Guid applicationId, Guid emailId, Guid attachmentId) =>
        _world.CallAsync(Actor.OrganizerA, "save_inbox_attachment_as_document", new { emailId, attachmentId, applicationId, requiredDocumentId = _world.RequiredDocumentId });

    private Task<string> AccountOfAsync(Guid applicationId) =>
        _world.WithDbAsync(db => db.Applications.Where(a => a.Id == applicationId).Select(a => a.Parent.Email).SingleAsync());

    // What a parent can do: write the address of the second guardian, with the assistant of the parent (MCP) or in the form of the app (REST).
    private async Task DeclareSecondGuardianAsync(Guid applicationId, string address, bool throughTheForm)
    {
        var parent = _world.SessionOf(Actor.ParentA);
        if (!throughTheForm)
        {
            var set = await _world.CallAsync(Actor.ParentA, "update_application_guardians",
                new { applicationId, secondFirstName = "Petr", secondLastName = "Druhý", secondRelationship = "Father", secondEmail = address, secondPhone = "777333444" });
            Assert.That(McpReadWorld.IsError(set), Is.False, set.Body);
            return;
        }

        var current = await parent.Client.GetFromJsonAsync<GetGuardiansResponse>($"/api/applications/{applicationId}/guardians");
        var (request, problem) = ParentWriteTools.BuildGuardians(current!, parent.Email, null, null, null, null, "Pavel", "Nový", null, address, "777333444", false);
        Assert.That(problem, Is.Null);
        var put = await parent.Client.PutAsJsonAsync($"/api/applications/{applicationId}/guardians", request);
        Assert.That((int)put.StatusCode, Is.EqualTo(200), "the form of the app takes any address as the second guardian's");
    }

    [Test]
    public async Task TheVerifiedParentOfTheAccount_HasTheAttachmentSaved_AsAFileAndAsAPendingDocument()
    {
        var (applicationId, emailId, attachmentId) = await MailAsync(null, SenderVerificationStatus.Verified);

        var file = await SaveFileAsync(applicationId, emailId, attachmentId);
        var document = await SaveDocumentAsync(applicationId, emailId, attachmentId);

        Assert.Multiple(async () =>
        {
            Assert.That(McpReadWorld.IsError(file), Is.False, file.Body);
            Assert.That(McpReadWorld.IsError(document), Is.False, document.Body);
            Assert.That(McpReadWorld.StructuredOf(document)!["status"]!.GetValue<string>(), Is.EqualTo("PendingReview"));
            Assert.That(await FilesOfAsync(applicationId), Is.EqualTo(1));
            Assert.That(await DocumentsOfAsync(applicationId), Is.EqualTo(1));
        });
    }

    // The decision of D-120 reversed in D-121 (it saved the attachment of a verified second guardian): the address is a text the parent wrote and nobody verified, so the assistant leaves the
    // attachment of that sender to a person in the app. The next two tests are the probes P1, P1b and R1 of the review of the fourth round.
    [Test]
    public async Task TheSecondGuardianWithAVerifiedAddress_IsRefused_BecauseTheParentWroteTheAddress()
    {
        const string second = "druhy-zastupce@example.test";
        var (applicationId, emailId, attachmentId) = await MailAsync(second, SenderVerificationStatus.Verified, async application =>
        {
            await _world.AddSecondGuardianAsync(application, second);
            return second;
        });

        StepPastTheDedupeWindowOfRejections();
        var file = await SaveFileAsync(applicationId, emailId, attachmentId);

        Assert.Multiple(async () =>
        {
            Assert.That(McpReadWorld.IsError(file), Is.True, file.Body);
            Assert.That(McpReadWorld.TextOf(file), Is.EqualTo(InboxAttachmentSaveService.ForeignSenderText));
            Assert.That(await FilesOfAsync(applicationId), Is.Zero);
            var audit = await LastAuditAsync("save_inbox_attachment_as_file");
            Assert.That((audit.Outcome, audit.Reason, audit.StatusCode), Is.EqualTo((McpAuditOutcome.Rejected, McpAuditReasons.ForeignSender, 400)));
        });
    }

    [TestCase(true, false, TestName = "P1_the_address_of_another_family_written_through_the_assistant")]
    [TestCase(true, true, TestName = "R1_the_address_of_another_family_written_in_the_form_of_the_app")]
    [TestCase(false, false, TestName = "P1b_the_address_of_a_stranger_written_through_the_assistant")]
    [TestCase(false, true, TestName = "R1b_the_address_of_a_stranger_written_in_the_form_of_the_app")]
    public async Task AParentWhoWritesAnAddressAsHisSecondGuardian_HasNoAttachmentOfThatSenderSavedAmongHisFilesAndDocuments(bool ofAnotherFamily, bool throughTheForm)
    {
        var address = ofAnotherFamily ? await AccountOfAsync(await _world.AddApplicationOfAnotherFamilyAsync("Viktorie", "Obětová")) : Stranger;
        var applicationId = await _world.AddApplicationOfParentAAsync(ApplicationStatus.PendingCompletion);
        await DeclareSecondGuardianAsync(applicationId, address, throughTheForm);
        var (emailId, attachmentId) = await _world.Scenario.SeedInboxEmailAsync(address, "Odesílatel", "Lékařské potvrzení", "Posílám potvrzení.", "lekarske-potvrzeni.pdf", SenderVerificationStatus.Verified);

        var file = await SaveFileAsync(applicationId, emailId, attachmentId);
        var document = await SaveDocumentAsync(applicationId, emailId, attachmentId);

        var parent = _world.SessionOf(Actor.ParentA).Client;
        Assert.Multiple(async () =>
        {
            Assert.That(McpReadWorld.TextOf(file), Is.EqualTo(InboxAttachmentSaveService.ForeignSenderText));
            Assert.That(McpReadWorld.TextOf(document), Is.EqualTo(InboxAttachmentSaveService.ForeignSenderText));
            Assert.That(await FilesOfAsync(applicationId), Is.Zero, "nothing was saved among the files");
            Assert.That(await DocumentsOfAsync(applicationId), Is.Zero, "nothing was saved among the documents");
            Assert.That(await parent.GetStringAsync($"/api/applications/{applicationId}/files"), Does.Not.Contain("lekarske-potvrzeni"), "the parent reads no such file");
            Assert.That(await parent.GetStringAsync($"/api/applications/{applicationId}/documents"), Does.Not.Contain("lekarske-potvrzeni"), "the parent reads no such document");
        });
    }

    // R2: the draft of an answer to a message that is assigned to the application whose second guardian is the sender: the person who sends it sees that nobody checked the address.
    [Test]
    public async Task AnAnswerToTheAddressAParentWroteAsHisSecondGuardian_HasTheWarningAboutTheRecipient_AndOneToTheAddressOfTheAccountHasNot()
    {
        var other = await _world.AddApplicationOfAnotherFamilyAsync("Věra", "Obětová");
        var address = await AccountOfAsync(other);
        var declaring = await _world.AddApplicationOfParentAAsync(ApplicationStatus.PendingCompletion);
        await DeclareSecondGuardianAsync(declaring, address, throughTheForm: false);

        async Task<string> WarningsOfAnAnswerAsync(string from, Guid applicationId)
        {
            var (emailId, _) = await _world.Scenario.SeedInboxEmailAsync(from, "Rodič", "Dotaz", "Dobrý den, mám dotaz.", "dotaz.pdf", SenderVerificationStatus.Verified);
            var assign = await _world.CallAsync(Actor.OrganizerA, "assign_inbox_message", new { emailId, applicationId });
            Assert.That(McpReadWorld.IsError(assign), Is.False, assign.Body);
            var draft = await _world.CallAsync(Actor.OrganizerA, "reply_to_inbox_message", new { emailId, body = "Dobrý den, děkujeme za dotaz." });
            Assert.That(McpReadWorld.IsError(draft), Is.False, draft.Body);
            var detail = await _world.Scenario.OrganizerA.Client.GetStringAsync($"/api/organizers/{_world.OrganizerAId}/inbox/{emailId}");
            return JsonNode.Parse(detail)!["aiReplyDraft"]!["warnings"]!.ToJsonString();
        }

        var toTheDeclared = await WarningsOfAnAnswerAsync(address, declaring);
        var toTheAccount = await WarningsOfAnAnswerAsync(await AccountOfAsync(declaring), declaring);

        Assert.Multiple(() =>
        {
            Assert.That(toTheDeclared, Does.Contain("RecipientNotGuardian"), "the address is a text a parent wrote");
            Assert.That(toTheAccount, Does.Not.Contain("RecipientNotGuardian"), "the e-mail of the account of the application is the family");
        });
    }

    [TestCase("save_inbox_attachment_as_file", SenderVerificationStatus.Verified, Stranger, TestName = "a_verified_stranger_has_no_attachment_saved_as_a_file")]
    [TestCase("save_inbox_attachment_as_document", SenderVerificationStatus.Verified, Stranger, TestName = "a_verified_stranger_has_no_attachment_saved_as_a_document")]
    [TestCase("save_inbox_attachment_as_file", SenderVerificationStatus.Unknown, null, TestName = "an_unchecked_mail_with_the_address_of_the_parent_has_no_attachment_saved_as_a_file")]
    [TestCase("save_inbox_attachment_as_document", SenderVerificationStatus.Unverified, null, TestName = "an_unverified_mail_with_the_address_of_the_parent_has_no_attachment_saved_as_a_document")]
    [TestCase("save_inbox_attachment_as_file", SenderVerificationStatus.Failed, null, TestName = "a_failed_mail_with_the_address_of_the_parent_has_no_attachment_saved_as_a_file")]
    public async Task AnAttachmentOfAnotherSenderOrOfAMailThatIsNotVerified_IsRefused_AuditedAndNothingIsSaved(string tool, SenderVerificationStatus verification, string? from)
    {
        var (applicationId, emailId, attachmentId) = await MailAsync(from, verification);

        StepPastTheDedupeWindowOfRejections();
        var reply = tool == "save_inbox_attachment_as_file" ? await SaveFileAsync(applicationId, emailId, attachmentId) : await SaveDocumentAsync(applicationId, emailId, attachmentId);

        Assert.Multiple(async () =>
        {
            Assert.That(McpReadWorld.IsError(reply), Is.True, reply.Body);
            Assert.That(McpReadWorld.TextOf(reply), Is.EqualTo(InboxAttachmentSaveService.ForeignSenderText));
            Assert.That(await FilesOfAsync(applicationId), Is.Zero, "nothing was saved among the files");
            Assert.That(await DocumentsOfAsync(applicationId), Is.Zero, "nothing was saved among the documents");
            var audit = await LastAuditAsync(tool);
            Assert.That((audit.Outcome, audit.Reason, audit.StatusCode), Is.EqualTo((McpAuditOutcome.Rejected, McpAuditReasons.ForeignSender, 400)));
        });
    }

    [Test]
    public async Task TheSameMailIsSavedByAPersonInTheApp_WhoIsNotBoundByTheRule()
    {
        var (applicationId, emailId, attachmentId) = await MailAsync(Stranger, SenderVerificationStatus.Verified);

        var response = await _world.SessionOf(Actor.OrganizerA).Client.PostAsJsonAsync($"/api/organizers/{_world.OrganizerAId}/inbox/{emailId}/attachments/{attachmentId}/save-as-file",
            new Tabormat.Shared.DTOs.SaveInboxAttachmentAsFileRequest { ApplicationId = applicationId });

        Assert.That((int)response.StatusCode, Is.EqualTo(201), "the organizer reads the mail and decides in the app");
        Assert.That(await FilesOfAsync(applicationId), Is.EqualTo(1));
    }

    [Test]
    public async Task AnEmailThatIsNotThere_ReadsLikeAMissingOne_AndSaysNothingAboutSenders()
    {
        var applicationId = await Fresh().IdAsync("application!");

        var reply = await SaveFileAsync(applicationId, Guid.NewGuid(), Guid.NewGuid());

        Assert.That((McpReadWorld.IsError(reply), McpReadWorld.TextOf(reply)), Is.EqualTo((true, McpToolResult.NotFoundText)));
    }
}
