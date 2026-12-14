using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Tabormat.Api.IntegrationTests.Authz;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Api.Mcp;
using Tabormat.Api.Mcp.Tools;
using Tabormat.Application.Models;
using Tabormat.Application.Services;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests.Mcp;

/// <summary>
/// The documents of an application through an AI client (W1, D-138, D-140 to D-142), end to end through <c>tools/call</c>: the issue date that is only proposed, the paper original that is only
/// recorded, the urge of a missing document that mails parents the fixed template after a preview, and the reuse of a document of an earlier application. The common thread is the rule of D-120 to
/// D-122: nothing an assistant writes or chooses reaches a family without a step of a person, and no tool ever returns the content of a file.
/// </summary>
[TestFixture]
public class McpDocumentFlowTests
{
    private const string UrgeTemplate = "document_missing_reminder";

    private McpReadWorld _world = null!;

    [OneTimeSetUp]
    public async Task SetUp() => _world = await McpReadWorld.BuildAsync(new Dictionary<string, string?>
    {
        ["Mcp:ReadPermitLimit"] = "1000",
        ["Mcp:WritePermitLimit"] = "1000",
        ["Mcp:EmailEffectsPerUserPerHour"] = "1000",
    });

    [OneTimeTearDown]
    public void TearDown() => _world.Dispose();

    private ApiSession Organizer => _world.SessionOf(Actor.OrganizerA);

    private ApiSession ParentA => _world.SessionOf(Actor.ParentA);

    private ApiSession ParentB => _world.SessionOf(Actor.ParentB);

    private static string Marker() => "MARKER" + Guid.NewGuid().ToString("N")[..10];

    private static string Day(int monthsAgo) => DateTime.UtcNow.Date.AddMonths(-monthsAgo).ToString("s");

    // ===== the pieces of a scene =====

    private async Task<Guid> NewEventAsync() => await _world.Scenario.Factory.SeedCampAsync(Organizer);

    // A type that is not required for the submission leaves an application without it ready; the urge is about a type the organizer required, so only that one makes a gap.
    private async Task<Guid> NewTypeAsync(Guid campId, string? name = null, int? validityMonths = null, bool requiresOriginal = false, bool submissionRequired = false)
    {
        var response = await Organizer.Client.PostAsJsonAsync($"/api/camps/{campId}/required-documents", new CreateRequiredDocumentRequest
        {
            Name = name ?? $"Posudek {Guid.NewGuid():N}"[..20],
            DocumentType = DocumentType.ZdravotniPosudek,
            SubmissionRequired = submissionRequired, // the applications of the scene are submitted before a document is uploaded
            ValidityMonths = validityMonths,
            RequiresIssueDate = validityMonths is not null,
            RequiresOriginal = requiresOriginal,
        });
        await CampFlow.EnsureAsync(response, HttpStatusCode.Created, "required document of the scene");
        return (await response.Content.ReadFromJsonAsync<RequiredDocumentResponse>())!.Id;
    }

    // A document uploaded while the type had no validity has no issue date; the organizer gives the type a validity afterwards, and the date is what the readiness then waits for.
    private async Task GiveValidityAsync(Guid campId, Guid type, int months)
    {
        var current = await _world.WithDbAsync(db => db.CampRequiredDocuments.AsNoTracking().SingleAsync(d => d.Id == type));
        var response = await Organizer.Client.PutAsJsonAsync($"/api/camps/{campId}/required-documents/{type}", new UpdateRequiredDocumentRequest
        {
            Name = current.Name,
            DocumentType = current.DocumentType,
            SubmissionRequired = current.SubmissionRequired,
            ValidityMonths = months,
            RequiresIssueDate = true,
            RequiresOriginal = current.RequiresOriginal,
        });
        await CampFlow.EnsureAsync(response, HttpStatusCode.OK, "give the type of the scene a validity");
    }

    private Task<Guid> NewApplicationAsync(Guid campId, ApiSession? parent = null) =>
        _world.Scenario.Factory.SeedApprovedApplicationAsync(campId, parent ?? ParentA, ApplicationStatus.New);

    private async Task<Guid> UploadAsync(ApiSession parent, Guid applicationId, Guid requiredDocumentId, string? issuedOn = null)
    {
        var response = await parent.UploadDocumentAsync(applicationId, requiredDocumentId, issuedOn);
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Created), await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<UploadApplicationDocumentResponse>())!.DocumentId;
    }

    private Task<Domain.Entities.ApplicationDocument> DocumentAsync(Guid documentId) =>
        _world.WithDbAsync(db => db.ApplicationDocuments.AsNoTracking().SingleAsync(d => d.Id == documentId));

    private async Task<IReadOnlyList<EmailMessage>> QueuedAsync()
    {
        var queue = _world.Host.Factory.EmailQueue;
        var count = -1;
        for (var i = 0; i < 20 && count != queue.Emails.Count; i++)
        {
            count = queue.Emails.Count;
            await Task.Delay(50);
        }

        return [.. queue.Emails];
    }

    private async Task<int> QueuedCountAsync() => (await QueuedAsync()).Count;

    private async Task<Guid> ProposeAsync(string tool, object arguments)
    {
        var reply = await _world.CallAsync(Actor.OrganizerA, tool, arguments);
        Assert.That(McpReadWorld.IsError(reply), Is.False, reply.Body);
        return McpReadWorld.StructuredOf(reply)!["proposalId"]!.GetValue<Guid>();
    }

    private async Task ApplyAsync(Guid proposalId)
    {
        var response = await Organizer.Client.PostAsJsonAsync($"/api/mcp/proposals/{proposalId}/apply", new ApplyMcpProposalRequest());
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
    }

    private static string ItemResult(RawMcp.Reply reply, Guid id) =>
        McpReadWorld.StructuredOf(reply)!["items"]!.AsArray().Single(i => i!["id"]!.GetValue<Guid>() == id)!["result"]!.GetValue<string>();

    // ===== the issue date: proposed by the assistant, set by the click of the organizer (D-138) =====

    [Test]
    public async Task TheIssueDate_IsOnlyProposed_AndSetByTheClickOfTheOrganizer_NeverByTheTool()
    {
        var campId = await NewEventAsync();
        var type = await NewTypeAsync(campId);
        var applicationId = await NewApplicationAsync(campId);
        var documentId = await UploadAsync(ParentA, applicationId, type);
        await GiveValidityAsync(campId, type, 24);
        var queuedBefore = await QueuedCountAsync();
        var day = DateTime.UtcNow.Date.AddMonths(-3);

        var proposalId = await ProposeAsync("propose_document_issued_date", new { applicationId, documentId, issuedOn = day.ToString("yyyy-MM-dd") });

        var untouched = await DocumentAsync(documentId);
        var shown = (await Organizer.Client.GetFromJsonAsync<McpProposalResponse>($"/api/mcp/proposals/{proposalId}"))!;
        Assert.Multiple(async () =>
        {
            Assert.That(untouched.IssuedOn, Is.Null, "the tool only saved a proposal: the date of the document is as it was");
            Assert.That(shown.Kind, Is.EqualTo("document_issued_on"));
            Assert.That(shown.Changes.Select(c => c.Field), Is.EqualTo(new[] { "issuedOn" }), "the document is a selector, not a change");
            Assert.That(shown.Changes.Single().Before, Is.Null.Or.Empty);
            Assert.That(await QueuedCountAsync(), Is.EqualTo(queuedBefore), "nobody was mailed by a proposal");
        });

        await ApplyAsync(proposalId);

        var set = await DocumentAsync(documentId);
        Assert.That(set.IssuedOn, Is.Not.Null);
        Assert.That(PragueTime.ToPragueDate(set.IssuedOn!.Value), Is.EqualTo(day), "the click set the day the proposal named");
    }

    [Test]
    public async Task TheIssueDate_InTheFuture_IsRefusedByTheTool_AndNoProposalIsSaved()
    {
        var campId = await NewEventAsync();
        var type = await NewTypeAsync(campId);
        var applicationId = await NewApplicationAsync(campId);
        var documentId = await UploadAsync(ParentA, applicationId, type);
        await GiveValidityAsync(campId, type, 24);
        var proposalsBefore = await _world.WithDbAsync(db => db.McpProposals.CountAsync());

        var reply = await _world.CallAsync(Actor.OrganizerA, "propose_document_issued_date",
            new { applicationId, documentId, issuedOn = DateTime.UtcNow.Date.AddDays(40).ToString("yyyy-MM-dd") });

        Assert.That(McpReadWorld.IsError(reply), Is.True, reply.Body);
        Assert.That(await _world.WithDbAsync(db => db.McpProposals.CountAsync()), Is.EqualTo(proposalsBefore), "a date that could never be used is not saved");
    }

    [Test]
    public async Task TheIssueDate_OfADocumentOfAnotherOrganizer_ReadsLikeADocumentThatIsNotThere()
    {
        var campId = await NewEventAsync();
        var type = await NewTypeAsync(campId);
        var applicationId = await NewApplicationAsync(campId);
        var documentId = await UploadAsync(ParentA, applicationId, type);
        await GiveValidityAsync(campId, type, 24);
        var proposalsBefore = await _world.WithDbAsync(db => db.McpProposals.CountAsync());

        var reply = await _world.CallAsync(Actor.OrganizerB, "propose_document_issued_date", new { applicationId, documentId, issuedOn = Day(1)[..10] });

        Assert.That(McpReadWorld.IsError(reply), Is.True, reply.Body);
        Assert.That(McpReadWorld.TextOf(reply), Is.EqualTo(McpToolResult.NotFoundText));
        Assert.That(await _world.WithDbAsync(db => db.McpProposals.CountAsync()), Is.EqualTo(proposalsBefore));
    }

    // ===== the validity and the original of a type: proposed too, and never lost by an update (D-138, D-141) =====

    [Test]
    public async Task AProposalOfAType_CarriesTheValidityAndTheOriginal_AndTheToolsThatReadTheTypeShowThem()
    {
        var campId = await NewEventAsync();
        var name = $"Posudek {Marker()}";

        var proposalId = await ProposeAsync("propose_required_document", new { campId, name, documentType = "ZdravotniPosudek", submissionRequired = false, validityMonths = 24, requiresIssueDate = true, requiresOriginal = true });

        var before = await Organizer.Client.GetFromJsonAsync<List<RequiredDocumentResponse>>($"/api/camps/{campId}/required-documents");
        Assert.That(before, Is.Empty, "a proposal made no type");
        await ApplyAsync(proposalId);

        var made = (await Organizer.Client.GetFromJsonAsync<List<RequiredDocumentResponse>>($"/api/camps/{campId}/required-documents"))!.Single(d => d.Name == name);
        Assert.Multiple(() =>
        {
            Assert.That(made.ValidityMonths, Is.EqualTo(24));
            Assert.That(made.RequiresIssueDate, Is.True);
            Assert.That(made.RequiresOriginal, Is.True);
        });
        var read = McpReadWorld.StructuredOf(await _world.CallAsync(Actor.OrganizerA, "list_camp_required_documents", new { campId }))!;
        var shown = read["items"]!.AsArray().Single(d => d!["id"]!.GetValue<Guid>() == made.Id)!;
        Assert.Multiple(() =>
        {
            Assert.That(shown["validityMonths"]!.GetValue<int>(), Is.EqualTo(24));
            Assert.That(shown["requiresIssueDate"]!.GetValue<bool>(), Is.True);
            Assert.That(shown["requiresOriginal"]!.GetValue<bool>(), Is.True);
        });
    }

    [Test]
    public async Task UpdatingAType_WithTheTool_KeepsItsValidityAndItsOriginal()
    {
        var campId = await NewEventAsync();
        var type = await NewTypeAsync(campId, validityMonths: 12, requiresOriginal: true);

        var reply = await _world.CallAsync(Actor.OrganizerA, "update_camp_required_document", new { campId, documentId = type, submissionRequired = true });

        Assert.That(McpReadWorld.IsError(reply), Is.False, reply.Body);
        var kept = await _world.WithDbAsync(db => db.CampRequiredDocuments.AsNoTracking().SingleAsync(d => d.Id == type));
        Assert.Multiple(() =>
        {
            Assert.That(kept.SubmissionRequired, Is.True, "the change was made");
            Assert.That(kept.ValidityMonths, Is.EqualTo(12), "what the call did not name is as it was");
            Assert.That(kept.RequiresOriginal, Is.True);
            Assert.That(kept.RequiresIssueDate, Is.True);
        });
    }

    [Test]
    public async Task TheDocumentsOfAnApplication_ShowTheValidityAndTheOriginal_ToTheParentAndTheOrganizer()
    {
        var campId = await NewEventAsync();
        var type = await NewTypeAsync(campId, validityMonths: 24, requiresOriginal: true);
        var applicationId = await NewApplicationAsync(campId);
        var documentId = await UploadAsync(ParentA, applicationId, type, Day(30));

        foreach (var actor in new[] { Actor.ParentA, Actor.OrganizerA })
        {
            var reply = await _world.CallAsync(actor, "list_application_documents", new { applicationId });
            Assert.That(McpReadWorld.IsError(reply), Is.False, reply.Body);
            var item = McpReadWorld.StructuredOf(reply)!["items"]!.AsArray().Single(d => d!["id"]!.GetValue<Guid>() == documentId)!;
            Assert.Multiple(() =>
            {
                Assert.That(item["validity"]!.GetValue<string>(), Is.EqualTo("Expired"), $"{actor}: 30 months old, the type is valid for 24");
                Assert.That(item["validityDetail"]!.GetValue<string>(), Does.Contain("Platnost končí"), actor.ToString());
                Assert.That(item["requiresOriginal"]!.GetValue<bool>(), Is.True, actor.ToString());
                Assert.That(item["requiresIssueDate"]!.GetValue<bool>(), Is.True, actor.ToString());
                Assert.That(item["isReused"]!.GetValue<bool>(), Is.False, actor.ToString());
                Assert.That(item["issuedOn"], Is.Not.Null, actor.ToString());
            });
            Assert.That(reply.Body, Does.Not.Contain("%PDF"), $"{actor}: never the content of a file");
        }
    }

    // ===== the paper original: recorded by the tool, with the clock of the server, mailing nobody (D-141) =====

    [Test]
    public async Task TheOriginal_IsPresentedAndThenGivenBack_WithTheTimesOfTheServer_AndNobodyIsMailed()
    {
        var campId = await NewEventAsync();
        var type = await NewTypeAsync(campId, requiresOriginal: true);
        var applicationId = await NewApplicationAsync(campId);
        var documentId = await UploadAsync(ParentA, applicationId, type);
        var queuedBefore = await QueuedCountAsync();

        var presented = await _world.CallAsync(Actor.OrganizerA, "mark_original_presented", new { applicationId, documentId });
        Assert.That(McpReadWorld.IsError(presented), Is.False, presented.Body);
        var afterPresent = await DocumentAsync(documentId);
        var returned = await _world.CallAsync(Actor.OrganizerA, "mark_original_returned", new { applicationId, documentId });
        Assert.That(McpReadWorld.IsError(returned), Is.False, returned.Body);
        var afterReturn = await DocumentAsync(documentId);

        Assert.Multiple(async () =>
        {
            Assert.That(McpReadWorld.StructuredOf(presented)!["state"]!.GetValue<string>(), Is.EqualTo("Presented"));
            Assert.That(afterPresent.OriginalPresentedAt, Is.Not.Null);
            Assert.That(afterPresent.OriginalReturnedAt, Is.Null);
            Assert.That(McpReadWorld.StructuredOf(returned)!["state"]!.GetValue<string>(), Is.EqualTo("Returned"));
            Assert.That(afterReturn.OriginalPresentedAt, Is.EqualTo(afterPresent.OriginalPresentedAt), "the return does not move the time of the presentation");
            Assert.That(afterReturn.OriginalReturnedAt, Is.Not.Null);
            Assert.That(await QueuedCountAsync(), Is.EqualTo(queuedBefore), "recording where a paper is mails nobody");
        });
    }

    [Test]
    public async Task AnOriginalThatWasGivenBack_IsNotTakenBackByAToolThatIsCalledAgain()
    {
        var campId = await NewEventAsync();
        var type = await NewTypeAsync(campId, requiresOriginal: true);
        var applicationId = await NewApplicationAsync(campId);
        var documentId = await UploadAsync(ParentA, applicationId, type);
        await _world.CallAsync(Actor.OrganizerA, "mark_original_presented", new { applicationId, documentId });
        await _world.CallAsync(Actor.OrganizerA, "mark_original_returned", new { applicationId, documentId });
        var given = await DocumentAsync(documentId);

        var again = await _world.CallAsync(Actor.OrganizerA, "mark_original_presented", new { applicationId, documentId });

        Assert.That(McpReadWorld.IsError(again), Is.True, again.Body);
        Assert.That(McpReadWorld.TextOf(again), Is.EqualTo(OrganizerWriteTools.OriginalAlreadyReturnedText));
        var after = await DocumentAsync(documentId);
        Assert.That((after.OriginalPresentedAt, after.OriginalReturnedAt), Is.EqualTo((given.OriginalPresentedAt, given.OriginalReturnedAt)), "taking the return back is a step of the organizer in the app");
    }

    [Test]
    public async Task AnOriginal_CannotBeGivenBackBeforeItWasPresented_AndOnlyForATypeThatAsksForIt()
    {
        var campId = await NewEventAsync();
        var asks = await NewTypeAsync(campId, requiresOriginal: true);
        var doesNotAsk = await NewTypeAsync(campId, requiresOriginal: false);
        var applicationId = await NewApplicationAsync(campId);
        var wanted = await UploadAsync(ParentA, applicationId, asks);
        var other = await UploadAsync(ParentA, applicationId, doesNotAsk);

        var early = await _world.CallAsync(Actor.OrganizerA, "mark_original_returned", new { applicationId, documentId = wanted });
        var unasked = await _world.CallAsync(Actor.OrganizerA, "mark_original_presented", new { applicationId, documentId = other });

        Assert.Multiple(async () =>
        {
            Assert.That(McpReadWorld.IsError(early), Is.True, early.Body);
            Assert.That(McpReadWorld.IsError(unasked), Is.True, unasked.Body);
            Assert.That((await DocumentAsync(wanted)).OriginalReturnedAt, Is.Null);
            Assert.That((await DocumentAsync(other)).OriginalPresentedAt, Is.Null);
        });
    }

    [Test]
    public async Task TheOriginalOfAnotherOrganizersDocument_ReadsLikeADocumentThatIsNotThere_AndIsNotRecorded()
    {
        var campId = await NewEventAsync();
        var type = await NewTypeAsync(campId, requiresOriginal: true);
        var applicationId = await NewApplicationAsync(campId);
        var documentId = await UploadAsync(ParentA, applicationId, type);

        var reply = await _world.CallAsync(Actor.OrganizerB, "mark_original_presented", new { applicationId, documentId });

        Assert.That(McpReadWorld.IsError(reply), Is.True, reply.Body);
        Assert.That(McpReadWorld.TextOf(reply), Is.EqualTo(McpToolResult.NotFoundText));
        Assert.That((await DocumentAsync(documentId)).OriginalPresentedAt, Is.Null);
    }

    // ===== the urge of a missing document: a preview, then the fixed template of the event (D-142) =====

    private sealed record Urge(Guid CampId, Guid Type, Guid FirstOfA, Guid SecondOfA, Guid OfB, Guid Ready, string TypeName);

    // Two applications of one parent and one of another lack the document, a fourth one has it: the preview names three, the mail goes to two parents.
    private async Task<Urge> UrgeSceneAsync()
    {
        var campId = await NewEventAsync();
        var typeName = $"Posudek {Guid.NewGuid():N}"[..20];
        var type = await NewTypeAsync(campId, typeName, submissionRequired: true);
        var first = await NewApplicationAsync(campId);
        var second = await NewApplicationAsync(campId);
        var ofB = await NewApplicationAsync(campId, ParentB);
        var ready = await NewApplicationAsync(campId);
        await UploadAsync(ParentA, ready, type);
        return new Urge(campId, type, first, second, ofB, ready, typeName);
    }

    [Test]
    public async Task TheUrge_DefaultsToAPreview_ThatNamesTheApplicationsWithAGap_AndMailsNobody()
    {
        var s = await UrgeSceneAsync();
        var queuedBefore = await QueuedCountAsync();

        var preview = await _world.CallAsync(Actor.OrganizerA, "send_missing_documents_reminder", new { campId = s.CampId });

        Assert.That(McpReadWorld.IsError(preview), Is.False, preview.Body);
        var shown = McpReadWorld.StructuredOf(preview)!;
        Assert.Multiple(async () =>
        {
            Assert.That(shown["dryRun"]!.GetValue<bool>(), Is.True);
            Assert.That(shown["wouldApply"]!.GetValue<int>(), Is.EqualTo(3));
            Assert.That(ItemResult(preview, s.FirstOfA), Is.EqualTo(McpBulk.WouldApply));
            Assert.That(ItemResult(preview, s.SecondOfA), Is.EqualTo(McpBulk.WouldApply));
            Assert.That(ItemResult(preview, s.OfB), Is.EqualTo(McpBulk.WouldApply));
            Assert.That(shown["items"]!.AsArray().Any(i => i!["id"]!.GetValue<Guid>() == s.Ready), Is.False, "an application that has the document is not urged");
            Assert.That(McpTwoStep.TokenOf(preview), Is.Not.Empty);
            Assert.That(await QueuedCountAsync(), Is.EqualTo(queuedBefore), "a preview mails nobody");
        });
    }

    [Test]
    public async Task TheUrge_RealRun_MailsEachParentOnceWithTheListOfThatParentsChildren_AndOnlyWhatThePreviewNamed()
    {
        var s = await UrgeSceneAsync();
        var queuedBefore = await QueuedCountAsync();

        var (preview, real) = await _world.CallTwoStepAsync(Actor.OrganizerA, "send_missing_documents_reminder", new { campId = s.CampId });

        Assert.That(McpReadWorld.IsError(preview), Is.False, preview.Body);
        Assert.That(McpReadWorld.IsError(real), Is.False, real.Body);
        var done = McpReadWorld.StructuredOf(real)!;
        Assert.That(done["applied"]!.GetValue<int>(), Is.EqualTo(3), real.Body);
        var urges = (await QueuedAsync()).Skip(queuedBefore).Where(m => m.TemplateCode == UrgeTemplate).ToList();
        Assert.Multiple(() =>
        {
            Assert.That(urges.Select(m => m.To), Is.EquivalentTo(new[] { ParentA.Email, ParentB.Email }), "one e-mail for each parent, two applications of one parent are one e-mail");
            foreach (var mail in urges)
            {
                Assert.That(mail.Body, Does.Contain(s.TypeName), "the parent reads the document that is missing");
                Assert.That(mail.Body, Does.Not.Contain("{{"), "every variable of the template is filled");
            }
        });
    }

    [Test]
    public async Task TheUrge_CarriesNoTextOfTheCaller_AnArgumentThatWouldBeOneIsRefusedOrLeftOut()
    {
        var s = await UrgeSceneAsync();
        var marker = Marker();
        var queuedBefore = await QueuedCountAsync();
        var preview = await _world.CallAsync(Actor.OrganizerA, "send_missing_documents_reminder", new { campId = s.CampId });
        var token = McpTwoStep.TokenOf(preview);

        // The tool takes no subject and no body: a caller that sends them anyway is refused, or they are left out, and in neither case a family reads them.
        var smuggled = await _world.CallAsync(Actor.OrganizerA, "send_missing_documents_reminder", McpTwoStep.Real(new { campId = s.CampId, subject = marker, body = marker, message = marker }, token));

        var queued = (await QueuedAsync()).Skip(queuedBefore).ToList();
        Assert.That(queued.Select(m => m.Subject + m.Body), Has.None.Contain(marker), $"the marker the caller wrote reached a family ({smuggled.Body})");
    }

    [Test]
    public async Task TheUrge_WithoutTheTokenOfItsPreview_IsRefused_AndAnApplicationAddedSinceThePreviewIsNotUrged()
    {
        var s = await UrgeSceneAsync();
        var queuedBefore = await QueuedCountAsync();
        var withoutToken = await _world.CallAsync(Actor.OrganizerA, "send_missing_documents_reminder", McpTwoStep.Real(new { campId = s.CampId }, null));
        var preview = await _world.CallAsync(Actor.OrganizerA, "send_missing_documents_reminder", new { campId = s.CampId });
        var newcomer = await NewApplicationAsync(s.CampId);

        var real = await _world.CallAsync(Actor.OrganizerA, "send_missing_documents_reminder", McpTwoStep.Real(new { campId = s.CampId }, McpTwoStep.TokenOf(preview)));

        Assert.Multiple(async () =>
        {
            Assert.That(McpReadWorld.IsError(withoutToken), Is.True, withoutToken.Body);
            Assert.That(McpReadWorld.IsError(real), Is.True, "the set of applications moved since the preview, so the token of it is not the token of this call: " + real.Body);
            Assert.That(await QueuedCountAsync(), Is.EqualTo(queuedBefore), $"nobody was mailed, the newcomer {newcomer} least of all");
        });
    }

    [Test]
    public async Task TheUrge_OfOneDocument_ReachesOnlyTheApplicationsThatLackThatDocument()
    {
        var s = await UrgeSceneAsync();
        var otherType = await NewTypeAsync(s.CampId, submissionRequired: true);
        await UploadAsync(ParentA, s.FirstOfA, otherType);
        await UploadAsync(ParentB, s.OfB, otherType);
        await UploadAsync(ParentA, s.Ready, otherType);

        var preview = await _world.CallAsync(Actor.OrganizerA, "send_missing_documents_reminder", new { campId = s.CampId, requiredDocumentId = otherType });

        Assert.That(McpReadWorld.IsError(preview), Is.False, preview.Body);
        var items = McpReadWorld.StructuredOf(preview)!["items"]!.AsArray().Select(i => i!["id"]!.GetValue<Guid>()).ToList();
        Assert.That(items, Is.EquivalentTo(new[] { s.SecondOfA }), "the others have the other document");
    }

    [Test]
    public async Task TheUrge_OfAnEventOfAnotherOrganizer_ReadsLikeAnEventThatIsNotThere_AndMailsNobody()
    {
        var s = await UrgeSceneAsync();
        var queuedBefore = await QueuedCountAsync();

        var (preview, real) = await _world.CallTwoStepAsync(Actor.OrganizerB, "send_missing_documents_reminder", new { campId = s.CampId });

        Assert.Multiple(async () =>
        {
            Assert.That(McpReadWorld.IsError(preview), Is.True, preview.Body);
            Assert.That(McpReadWorld.TextOf(preview), Is.EqualTo(McpToolResult.NotFoundText));
            Assert.That(McpReadWorld.IsError(real), Is.True, real.Body);
            Assert.That(await QueuedCountAsync(), Is.EqualTo(queuedBefore));
        });
    }

    // ===== the reuse of a document of an earlier application (D-140) =====

    private sealed record Reuse(Guid FirstCamp, Guid SecondCamp, Guid FirstApplication, Guid SecondApplication, Guid SourceDocument, Guid TargetType);

    // The parent applied to a first event and uploaded a certificate there, and applies to a second one with a certificate of the same kind: the seeded applications are all of one child.
    // The world is shared by the tests of this class and the offer is the newest-issued usable document of the child among all of the parent's applications, so the source is issued today:
    // whatever an earlier test left (a valid document issued a month ago) cannot be offered in its place.
    private async Task<Reuse> ReuseSceneAsync()
    {
        var first = await NewEventAsync();
        var second = await NewEventAsync();
        var sourceType = await NewTypeAsync(first, validityMonths: 24);
        var targetType = await NewTypeAsync(second, validityMonths: 24);
        var firstApplication = await NewApplicationAsync(first);
        var source = await UploadAsync(ParentA, firstApplication, sourceType, Day(0));
        var secondApplication = await NewApplicationAsync(second);
        return new Reuse(first, second, firstApplication, secondApplication, source, targetType);
    }

    [Test]
    public async Task AParent_SeesTheDocumentsHeCanUseAgain_WithoutTheFile_AndUsesOne_AndTheCopyWaitsForTheReview()
    {
        var s = await ReuseSceneAsync();
        var firstCampName = await _world.WithDbAsync(db => db.Camps.AsNoTracking().Where(c => c.Id == s.FirstCamp).Select(c => c.Name).SingleAsync());

        var offers = await _world.CallAsync(Actor.ParentA, "list_reusable_documents", new { applicationId = s.SecondApplication });

        Assert.That(McpReadWorld.IsError(offers), Is.False, offers.Body);
        var offer = McpReadWorld.StructuredOf(offers)!["items"]!.AsArray().Single()!;
        Assert.Multiple(() =>
        {
            Assert.That(offer["sourceDocumentId"]!.GetValue<Guid>(), Is.EqualTo(s.SourceDocument));
            Assert.That(offer["requiredDocumentId"]!.GetValue<Guid>(), Is.EqualTo(s.TargetType));
            Assert.That(offer["sourceCampName"]!.GetValue<string>(), Is.EqualTo(firstCampName));
            Assert.That(offer["validUntil"], Is.Not.Null);
            Assert.That(offers.Body, Does.Not.Contain("%PDF"), "never the content of a file");
        });

        var reply = await _world.CallAsync(Actor.ParentA, "reuse_document", new { applicationId = s.SecondApplication, requiredDocumentId = s.TargetType, sourceDocumentId = s.SourceDocument });

        Assert.That(McpReadWorld.IsError(reply), Is.False, reply.Body);
        var made = McpReadWorld.StructuredOf(reply)!;
        var copy = await DocumentAsync(made["documentId"]!.GetValue<Guid>());
        var source = await DocumentAsync(s.SourceDocument);
        Assert.Multiple(() =>
        {
            Assert.That(copy.ReusedFromDocumentId, Is.EqualTo(s.SourceDocument));
            Assert.That(copy.ApplicationId, Is.EqualTo(s.SecondApplication));
            Assert.That(copy.Status, Is.EqualTo(ApplicationDocumentStatus.PendingReview), "the organizer reviews it like any new document");
            Assert.That(made["status"]!.GetValue<string>(), Is.EqualTo("PendingReview"));
            Assert.That(copy.IssuedOn, Is.EqualTo(source.IssuedOn), "the copy keeps the date of the document it came from, the tool sets none");
            Assert.That(copy.StoragePath, Is.Not.EqualTo(source.StoragePath), "its own file");
            Assert.That(reply.Body, Does.Not.Contain("%PDF"), "never the content of a file");
        });
    }

    [Test]
    public async Task TheReuse_MailsTheParentTheConfirmationOfTheEvent_AndTheOrganizerSeesTheDocumentAsReused()
    {
        var s = await ReuseSceneAsync();
        var queuedBefore = await QueuedCountAsync();

        var reply = await _world.CallAsync(Actor.ParentA, "reuse_document", new { applicationId = s.SecondApplication, requiredDocumentId = s.TargetType, sourceDocumentId = s.SourceDocument });

        Assert.That(McpReadWorld.IsError(reply), Is.False, reply.Body);
        var mails = (await QueuedAsync()).Skip(queuedBefore).ToList();
        Assert.That(mails.Select(m => (m.TemplateCode, m.To)), Is.EqualTo(new[] { ("document_received", ParentA.Email) }), "the one e-mail is the confirmation of the event to the parent himself");
        var listed = McpReadWorld.StructuredOf(await _world.CallAsync(Actor.OrganizerA, "list_application_documents", new { applicationId = s.SecondApplication }))!["items"]!.AsArray();
        Assert.That(listed.Single()!["isReused"]!.GetValue<bool>(), Is.True);
    }

    [Test]
    public async Task AParent_CannotReuseTheDocumentOfAnotherParent_NorSeeOffersOfAnotherParentsApplication()
    {
        var s = await ReuseSceneAsync();
        var theirs = await NewApplicationAsync(s.FirstCamp, ParentB);
        var documentOfB = await UploadAsync(ParentB, theirs, await NewTypeAsync(s.FirstCamp, validityMonths: 24), Day(2));
        var documentsBefore = await _world.WithDbAsync(db => db.ApplicationDocuments.CountAsync());

        var foreignSource = await _world.CallAsync(Actor.ParentA, "reuse_document", new { applicationId = s.SecondApplication, requiredDocumentId = s.TargetType, sourceDocumentId = documentOfB });
        var foreignTarget = await _world.CallAsync(Actor.ParentB, "reuse_document", new { applicationId = s.SecondApplication, requiredDocumentId = s.TargetType, sourceDocumentId = s.SourceDocument });
        var foreignOffers = await _world.CallAsync(Actor.ParentB, "list_reusable_documents", new { applicationId = s.SecondApplication });

        Assert.Multiple(async () =>
        {
            Assert.That(McpReadWorld.IsError(foreignSource), Is.True, foreignSource.Body);
            Assert.That(McpReadWorld.IsError(foreignTarget), Is.True, foreignTarget.Body);
            Assert.That(McpReadWorld.TextOf(foreignTarget), Is.EqualTo(McpToolResult.NotFoundText));
            Assert.That(McpReadWorld.IsError(foreignOffers), Is.True, foreignOffers.Body);
            Assert.That(McpReadWorld.TextOf(foreignOffers), Is.EqualTo(McpToolResult.NotFoundText));
            Assert.That(await _world.WithDbAsync(db => db.ApplicationDocuments.CountAsync()), Is.EqualTo(documentsBefore), "nothing was copied");
        });
    }

    [Test]
    public async Task ADocumentThatDoesNotFitTheType_IsNotOffered_AndNotReused()
    {
        // The type of the second event wants a certificate valid for 24 months and the one the parent uploaded is 30 months old: it ends before the event, so it is not an offer.
        var first = await NewEventAsync();
        var second = await NewEventAsync();
        var sourceType = await NewTypeAsync(first, validityMonths: 48);
        var targetType = await NewTypeAsync(second, validityMonths: 24);
        var firstApplication = await NewApplicationAsync(first);
        var source = await UploadAsync(ParentA, firstApplication, sourceType, Day(30));
        var secondApplication = await NewApplicationAsync(second);

        var offers = await _world.CallAsync(Actor.ParentA, "list_reusable_documents", new { applicationId = secondApplication });
        var reply = await _world.CallAsync(Actor.ParentA, "reuse_document", new { applicationId = secondApplication, requiredDocumentId = targetType, sourceDocumentId = source });

        Assert.Multiple(() =>
        {
            Assert.That(McpReadWorld.StructuredOf(offers)!["items"]!.AsArray(), Is.Empty);
            Assert.That(McpReadWorld.IsError(reply), Is.True, reply.Body);
        });
    }

    [Test]
    public async Task ADocumentThatIsThereAndValid_IsNeverReplacedByTheReuse_AndNotOffered()
    {
        var s = await ReuseSceneAsync();
        var present = await UploadAsync(ParentA, s.SecondApplication, s.TargetType, Day(1));
        var rowsBefore = await _world.WithDbAsync(db => db.ApplicationDocuments.CountAsync(d => d.ApplicationId == s.SecondApplication));

        var offers = await _world.CallAsync(Actor.ParentA, "list_reusable_documents", new { applicationId = s.SecondApplication });
        var reply = await _world.CallAsync(Actor.ParentA, "reuse_document", new { applicationId = s.SecondApplication, requiredDocumentId = s.TargetType, sourceDocumentId = s.SourceDocument });

        Assert.Multiple(async () =>
        {
            Assert.That(McpReadWorld.StructuredOf(offers)!["items"]!.AsArray(), Is.Empty, "the offer is only for a document that is missing, rejected or expired");
            Assert.That(McpReadWorld.IsError(reply), Is.True, reply.Body);
            Assert.That(await _world.WithDbAsync(db => db.ApplicationDocuments.CountAsync(d => d.ApplicationId == s.SecondApplication)), Is.EqualTo(rowsBefore));
            Assert.That((await DocumentAsync(present)).ReusedFromDocumentId, Is.Null, "the parent's own upload is still the document, nothing was copied over it");
        });
    }

    // ===== nothing reaches a family without a step of a person (D-120 to D-122) =====

    [Test]
    public void NoToolAcceptsAnInvalidDocument_BecauseApprovingIsAStepOfAPerson()
    {
        // "Accept anyway" (D-138) is an approval of a file the assistant has never seen; the review tool only rejects and no other tool has an argument or a name for it.
        // The one other "accept" in the catalog is the parent's answer to an offer from the waitlist, which is no document.
        var tools = McpToolCatalog.All;
        Assert.Multiple(() =>
        {
            Assert.That(tools.Select(t => t.Name).Where(n => n.Contains("accept")), Is.SubsetOf(new[] { "accept_waitlist_offer" }));
            Assert.That(tools.SelectMany(t => t.Method.GetParameters()).Select(p => p.Name), Has.None.EqualTo("acceptInvalid"));
        });
    }

    [Test]
    public async Task EveryToolThatOnlyRecordsOrProposes_MailsNobody_AndChangesNothingAFamilyReads()
    {
        var campId = await NewEventAsync();
        var type = await NewTypeAsync(campId, requiresOriginal: true);
        var applicationId = await NewApplicationAsync(campId);
        var documentId = await UploadAsync(ParentA, applicationId, type);
        await GiveValidityAsync(campId, type, 24);
        var queuedBefore = await QueuedCountAsync();
        var before = await DocumentAsync(documentId);

        var replies = new[]
        {
            await _world.CallAsync(Actor.OrganizerA, "propose_document_issued_date", new { applicationId, documentId, issuedOn = Day(1)[..10] }),
            await _world.CallAsync(Actor.OrganizerA, "propose_required_document", new { campId, documentId = type, validityMonths = 6, requiresOriginal = false }),
            await _world.CallAsync(Actor.OrganizerA, "send_missing_documents_reminder", new { campId }),
        };

        var after = await DocumentAsync(documentId);
        var typeAfter = await _world.WithDbAsync(db => db.CampRequiredDocuments.AsNoTracking().SingleAsync(d => d.Id == type));
        Assert.Multiple(async () =>
        {
            Assert.That(replies.Select(McpReadWorld.IsError), Is.All.False, string.Join(" | ", replies.Select(r => r.Body)));
            Assert.That(after.IssuedOn, Is.EqualTo(before.IssuedOn), "a proposal changed no date");
            Assert.That((typeAfter.ValidityMonths, typeAfter.RequiresOriginal), Is.EqualTo((24, true)), "a proposal changed no type");
            Assert.That(await QueuedCountAsync(), Is.EqualTo(queuedBefore), "proposals and a preview mail nobody");
        });
    }
}
