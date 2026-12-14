using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Tabormat.Api.IntegrationTests.Authz;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Api.Mcp;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests.Mcp;

/// <summary>
/// What an organizer's AI client does with the write tools (D-120), end to end through <c>tools/call</c>: the real run of the bulk tools after the preview, a target of another tenant
/// that reads like a missing one and stays as it was, and the draft of a reply that waits for the organizer in the mailbox instead of leaving.
/// </summary>
[TestFixture]
public class McpOrganizerWriteFlowTests
{
    private McpReadWorld _world = null!;

    [OneTimeSetUp]
    public async Task SetUp() => _world = await McpReadWorld.BuildAsync(new Dictionary<string, string?>
    {
        ["Mcp:ReadPermitLimit"] = "1000",
        ["Mcp:WritePermitLimit"] = "1000",
        ["RateLimiting:InboxReplyPermitLimit"] = "1000",
    });

    [OneTimeTearDown]
    public void TearDown() => _world.Dispose();

    private AuthzContext Fresh() => new(_world.Scenario);

    private HttpClient OrganizerClient => _world.SessionOf(Actor.OrganizerA).Client;

    // ===== The bulk tools: a preview first, the real run after =====

    [Test]
    public async Task BulkStatus_DefaultsToAPreview_ChangesNothing_AndTheRealRunChangesExactlyTheNamedApplications()
    {
        // One context hands out one throwaway per token, so each application of the test has a context of its own.
        var named = new[] { await Fresh().IdAsync("application!"), await Fresh().IdAsync("application!") };
        var bystander = await Fresh().IdAsync("application!");

        var preview = await _world.CallAsync(Actor.OrganizerA, "bulk_update_application_status",
            new { campId = _world.CampId, applicationIds = named, newStatus = "Rejected", rejectionReason = "CapacityFull" });

        Assert.That(McpReadWorld.IsError(preview), Is.False, preview.Body);
        var shown = McpReadWorld.StructuredOf(preview)!;
        Assert.Multiple(() =>
        {
            Assert.That(shown["dryRun"]!.GetValue<bool>(), Is.True, "the default is a preview");
            Assert.That(shown["wouldApply"]!.GetValue<int>(), Is.EqualTo(2));
            Assert.That(shown["applied"]!.GetValue<int>(), Is.Zero);
        });
        Assert.That(await StatusesAsync(named.Append(bystander)), Is.All.EqualTo(ApplicationStatus.New), "a preview changes nothing");

        var real = await _world.CallAsync(Actor.OrganizerA, "bulk_update_application_status",
            McpTwoStep.Real(new { campId = _world.CampId, applicationIds = named, newStatus = "Rejected", rejectionReason = "CapacityFull" }, McpTwoStep.TokenOf(preview)));

        Assert.That(McpReadWorld.IsError(real), Is.False, real.Body);
        Assert.That(McpReadWorld.StructuredOf(real)!["applied"]!.GetValue<int>(), Is.EqualTo(2));
        Assert.That(await StatusesAsync(named), Is.All.EqualTo(ApplicationStatus.Rejected));
        Assert.That(await StatusesAsync([bystander]), Is.All.EqualTo(ApplicationStatus.New), "an application the call did not name is not touched");
        var audit = await LastAuditAsync(Actor.OrganizerA, "bulk_update_application_status");
        Assert.That((audit.Outcome, audit.Affected, audit.TargetType, audit.TargetId), Is.EqualTo((McpAuditOutcome.Ok, 2, "Camp", (Guid?)_world.CampId)));
    }

    [Test]
    public async Task GenerateInvoices_RealRun_MakesTheInvoice_AndAnApplicationThatHasOneIsReportedNotReplaced()
    {
        var applicationId = await Fresh().IdAsync("approvedApplication!");

        var (_, first) = await _world.CallTwoStepAsync(Actor.OrganizerA, "generate_invoices", new { campId = _world.CampId, applicationIds = new[] { applicationId } });
        var (againPreview, again) = await _world.CallTwoStepAsync(Actor.OrganizerA, "generate_invoices", new { campId = _world.CampId, applicationIds = new[] { applicationId } });

        Assert.That(McpReadWorld.IsError(first), Is.False, first.Body);
        Assert.That(McpReadWorld.StructuredOf(first)!["applied"]!.GetValue<int>(), Is.EqualTo(1), first.Body);
        var invoices = await _world.WithDbAsync(db => db.Invoices.AsNoTracking().Where(i => i.ApplicationId == applicationId).Select(i => i.Id).ToListAsync());
        Assert.That(invoices, Has.Count.EqualTo(1));
        Assert.That(McpReadWorld.StructuredOf(againPreview)!["wouldApply"]!.GetValue<int>(), Is.Zero, "the preview of the second call already says the invoice exists");
        Assert.That(McpReadWorld.StructuredOf(again)!["failed"]!.GetValue<int>(), Is.EqualTo(1), "the second call reports the invoice that exists");
        Assert.That(await _world.WithDbAsync(db => db.Invoices.CountAsync(i => i.ApplicationId == applicationId)), Is.EqualTo(1), "never replaced or doubled");
    }

    [Test]
    public async Task SendInvoices_RealRun_SendsThem_AndAPreviewDoesNot()
    {
        var invoiceId = await Fresh().IdAsync("invoice!");

        var preview = await _world.CallAsync(Actor.OrganizerA, "send_invoices", new { invoiceIds = new[] { invoiceId } });
        Assert.That(McpReadWorld.IsError(preview), Is.False, preview.Body);
        Assert.That(await _world.WithDbAsync(db => db.Invoices.AsNoTracking().Where(i => i.Id == invoiceId).Select(i => i.SentAt).SingleAsync()), Is.Null, "a preview sends nothing");

        var real = await _world.CallAsync(Actor.OrganizerA, "send_invoices", McpTwoStep.Real(new { invoiceIds = new[] { invoiceId } }, McpTwoStep.TokenOf(preview)));

        Assert.That(McpReadWorld.IsError(real), Is.False, real.Body);
        Assert.That(McpReadWorld.StructuredOf(real)!["applied"]!.GetValue<int>(), Is.EqualTo(1), real.Body);
        Assert.That(await _world.WithDbAsync(db => db.Invoices.AsNoTracking().Where(i => i.Id == invoiceId).Select(i => i.SentAt).SingleAsync()), Is.Not.Null);
    }

    // ===== A target of another tenant: like a missing one, and nothing changes =====

    [Test]
    public async Task TheRealRunOfABulkTool_OnTheTargetsOfAnotherTenant_IsRefusedLikeAMissingOne_AndChangesNothing()
    {
        var applicationId = await Fresh().IdAsync("application!");
        var invoiceId = await Fresh().IdAsync("invoice!");

        var (_, status) = await _world.CallTwoStepAsync(Actor.OrganizerB, "bulk_update_application_status",
            new { campId = _world.CampId, applicationIds = new[] { applicationId }, newStatus = "Rejected", rejectionReason = "CapacityFull" });
        var (_, invoices) = await _world.CallTwoStepAsync(Actor.OrganizerB, "generate_invoices", new { campId = _world.CampId, applicationIds = new[] { applicationId } });
        var (_, sent) = await _world.CallTwoStepAsync(Actor.OrganizerB, "send_invoices", new { invoiceIds = new[] { invoiceId } });

        foreach (var (name, reply) in new[] { ("bulk_update_application_status", status), ("generate_invoices", invoices), ("send_invoices", sent) })
        {
            var applied = McpReadWorld.IsError(reply) ? 0 : McpReadWorld.StructuredOf(reply)!["applied"]!.GetValue<int>();
            Assert.That(applied, Is.Zero, $"{name}: {reply.Body}");
            foreach (var secret in McpReadWorld.ForbiddenMarkers)
            {
                Assert.That(McpReadWorld.Searchable(reply), Does.Not.Contain(secret), name);
            }
        }

        Assert.That(await StatusesAsync([applicationId]), Is.All.EqualTo(ApplicationStatus.New));
        Assert.That(await _world.WithDbAsync(db => db.Invoices.AsNoTracking().Where(i => i.Id == invoiceId).Select(i => i.SentAt).SingleAsync()), Is.Null);
    }

    [Test]
    public async Task AnIdOfAnotherTenant_AndAnIdThatDoesNotExist_GetTheSameAnswerFromTheTools()
    {
        var ofAnother = await _world.CallAsync(Actor.OrganizerB, "delete_inbox_message", new { emailId = _world.InboxEmailId });
        var missing = await _world.CallAsync(Actor.OrganizerB, "delete_inbox_message", new { emailId = Guid.NewGuid() });

        Assert.That(McpReadWorld.IsError(ofAnother), Is.True);
        Assert.That(McpReadWorld.TextOf(ofAnother), Is.EqualTo(McpReadWorld.TextOf(missing)));
        Assert.That(await _world.WithDbAsync(db => db.InboundEmails.AnyAsync(e => e.Id == _world.InboxEmailId)), Is.True, "the message of the other tenant is still there");
    }

    // ===== The draft of a reply =====

    private async Task<InboxMessageDetailResponse> DetailAsync(Guid emailId) =>
        (await OrganizerClient.GetFromJsonAsync<InboxMessageDetailResponse>($"/api/organizers/{_world.OrganizerAId}/inbox/{emailId}"))!;

    [Test]
    public async Task AReply_IsOnlyADraft_ItWaitsUnderTheMessageWithTheNameOfTheClient_AndNothingLeaves()
    {
        var emailId = await Fresh().IdAsync("inboxEmail!");

        var reply = await _world.CallAsync(Actor.OrganizerA, "reply_to_inbox_message", new { emailId, body = "Dobrý den, děkujeme za zprávu." });

        Assert.That(McpReadWorld.IsError(reply), Is.False, reply.Body);
        Assert.That(McpReadWorld.StructuredOf(reply)!["note"]!.GetValue<string>(), Does.StartWith("Nothing was sent"), "the answer says so");
        Assert.That((await LastAuditAsync(Actor.OrganizerA, "reply_to_inbox_message")).Reason, Is.EqualTo("draft"), "the audit says it was a draft");
        var detail = await DetailAsync(emailId);
        Assert.Multiple(() =>
        {
            Assert.That(detail.AiReplyDraft, Is.Not.Null);
            Assert.That(detail.AiReplyDraft!.Body, Is.EqualTo("Dobrý den, děkujeme za zprávu."));
            Assert.That(detail.AiReplyDraft.ClientName, Is.Not.Empty, "the organizer sees which application wrote it");
            Assert.That(detail.Replies, Is.Empty, "nothing was sent");
        });
    }

    [Test]
    public async Task ANewDraft_ReplacesTheOldOne_SoAMessageHasOne()
    {
        var emailId = await Fresh().IdAsync("inboxEmail!");

        await _world.CallAsync(Actor.OrganizerA, "reply_to_inbox_message", new { emailId, body = "První verze" });
        await _world.CallAsync(Actor.OrganizerA, "reply_to_inbox_message", new { emailId, body = "Druhá verze" });

        var bodies = await _world.WithDbAsync(db => db.InboxReplyDrafts.AsNoTracking().Where(d => d.InboundEmailId == emailId).Select(d => d.Body).ToListAsync());
        Assert.That(bodies, Is.EqualTo(new[] { "Druhá verze" }));
    }

    [Test]
    public async Task TheOrganizer_DiscardsTheDraft_InTheApplication()
    {
        var emailId = await Fresh().IdAsync("inboxEmail!");
        await _world.CallAsync(Actor.OrganizerA, "reply_to_inbox_message", new { emailId, body = "Koncept k zahození" });

        var discarded = await OrganizerClient.DeleteAsync($"/api/organizers/{_world.OrganizerAId}/inbox/{emailId}/reply-draft");
        var twice = await OrganizerClient.DeleteAsync($"/api/organizers/{_world.OrganizerAId}/inbox/{emailId}/reply-draft");

        Assert.That(discarded.StatusCode, Is.EqualTo(System.Net.HttpStatusCode.NoContent));
        Assert.That(twice.StatusCode, Is.EqualTo(System.Net.HttpStatusCode.NotFound), "there is no draft any more");
        Assert.That((await DetailAsync(emailId)).AiReplyDraft, Is.Null);
    }

    [Test]
    public async Task TheDraftOfAnotherTenantsMessage_CannotBeWritten_OrDiscarded()
    {
        var emailId = await Fresh().IdAsync("inboxEmail!");
        await _world.CallAsync(Actor.OrganizerA, "reply_to_inbox_message", new { emailId, body = "Koncept organizátora A" });

        var write = await _world.CallAsync(Actor.OrganizerB, "reply_to_inbox_message", new { emailId, body = "Cizí text" });
        var discard = await _world.SessionOf(Actor.OrganizerB).Client.DeleteAsync($"/api/organizers/{_world.OrganizerBId}/inbox/{emailId}/reply-draft");

        Assert.That(McpReadWorld.IsError(write), Is.True);
        Assert.That(McpReadWorld.TextOf(write), Is.EqualTo(McpToolResult.NotFoundText));
        Assert.That(discard.StatusCode, Is.EqualTo(System.Net.HttpStatusCode.NotFound));
        Assert.That((await DetailAsync(emailId)).AiReplyDraft!.Body, Is.EqualTo("Koncept organizátora A"));
    }

    [Test]
    public async Task AnOldClientThatStillAsksForTheModeSend_GetsADraft_AndNothingLeaves()
    {
        // The reply tool had a send mode before the third correction round (D-120); a client that remembers it must find that the answer waits for a person, not that it went out.
        var emailId = await _world.AddFamilyMailAsync();
        var queued = _world.Host.Factory.EmailQueue.Emails.Count;

        var reply = await _world.CallAsync(Actor.OrganizerA, "reply_to_inbox_message", new { emailId, body = "Sraz je v 9:00 před školou.", mode = "send" });

        Assert.That(McpReadWorld.IsError(reply), Is.False, reply.Body);
        Assert.That(McpReadWorld.StructuredOf(reply)!["note"]!.GetValue<string>(), Does.StartWith("Nothing was sent"));
        Assert.That(_world.Host.Factory.EmailQueue.Emails.Count, Is.EqualTo(queued), "nothing was queued");
        var detail = await DetailAsync(emailId);
        Assert.Multiple(() =>
        {
            Assert.That(detail.Replies, Is.Empty, "nothing was sent");
            Assert.That(detail.AiReplyDraft?.Body, Is.EqualTo("Sraz je v 9:00 před školou."), "the text waits for the organizer");
        });
        Assert.That((await LastAuditAsync(Actor.OrganizerA, "reply_to_inbox_message")).Reason, Is.EqualTo("draft"));
    }

    [Test]
    public async Task ADraft_IsSavedEvenWithAForeignLinkOrAccount_ButNotWithABirthNumber()
    {
        var emailId = await _world.AddFamilyMailAsync();

        var withLink = await _world.CallAsync(Actor.OrganizerA, "reply_to_inbox_message", new { emailId, body = "Platba na 987654321/0100, mapa https://evil.example/mapa" });
        var withBirthNumber = await _world.CallAsync(Actor.OrganizerA, "reply_to_inbox_message", new { emailId, body = "Dítě narozené 060101/1234 se může zúčastnit." });

        Assert.That(McpReadWorld.IsError(withLink), Is.False, "a draft is read by the organizer before it goes anywhere");
        Assert.That(McpReadWorld.IsError(withBirthNumber), Is.True);
        Assert.That(McpReadWorld.TextOf(withBirthNumber), Is.EqualTo(McpOutboundTextGuard.BirthNumberText));
        Assert.That((await DetailAsync(emailId)).AiReplyDraft!.Body, Does.Contain("evil.example"), "the refused call changed nothing: the earlier draft is still the draft");
        var audit = await LastAuditAsync(Actor.OrganizerA, "reply_to_inbox_message");
        Assert.That((audit.Outcome, audit.Reason, audit.StatusCode), Is.EqualTo((McpAuditOutcome.Rejected, "birth_number", 400)));
    }

    // ===== What the mailbox says the organizer has to check in a draft (D-120, third correction round) =====

    private async Task<List<InboxReplyDraftWarning>> WarningsOfDraftAsync(string body)
    {
        var emailId = await Fresh().IdAsync("inboxEmail!");
        var saved = await _world.CallAsync(Actor.OrganizerA, "reply_to_inbox_message", new { emailId, body });
        Assert.That(McpReadWorld.IsError(saved), Is.False, saved.Body);
        return (await DetailAsync(emailId)).AiReplyDraft!.Warnings;
    }

    [Test]
    public async Task ADraftWithAForeignLinkAndAForeignAccount_IsMarkedForTheOrganizer_ButItIsStillSaved()
    {
        var warnings = await WarningsOfDraftAsync("Platba na 987654321/0100, mapa https://evil.example/mapa");

        Assert.That(warnings, Does.Contain(InboxReplyDraftWarning.ForeignLink).And.Contain(InboxReplyDraftWarning.ForeignAccount));
    }

    [Test]
    public async Task ADraftThatNamesOnlyWhatTheOrganizerOwns_HasNoWarningOfItsText()
    {
        await _world.WithDbAsync(db => db.Organizers.Where(o => o.Id == _world.OrganizerAId).ExecuteUpdateAsync(set => set.SetProperty(o => o.Website, "https://spolek.example.cz")));

        var warnings = await WarningsOfDraftAsync("Program najdete na spolek.example.cz/program, dotazy na adrese podpory v aplikaci. Děkujeme.");

        Assert.That(warnings, Does.Not.Contain(InboxReplyDraftWarning.ForeignLink).And.Not.Contain(InboxReplyDraftWarning.ForeignAccount)
            .And.Not.Contain(InboxReplyDraftWarning.HiddenCharacter).And.Not.Contain(InboxReplyDraftWarning.SignedLink));
    }

    [Test]
    public async Task ASignedLinkOfThePlatform_IsItsOwnWarning_AndAHiddenCharacterIsAnother()
    {
        var signed = await WarningsOfDraftAsync("Dokument je tady: http://localhost:5269/api/mcp/links/abc123.def456");
        var hidden = await WarningsOfDraftAsync("Sraz v 9:00\u200B před školou.");

        Assert.Multiple(() =>
        {
            Assert.That(signed, Does.Contain(InboxReplyDraftWarning.SignedLink).And.Not.Contain(InboxReplyDraftWarning.ForeignLink), "the address of the API under /mcp/links is the signed link and nothing else");
            Assert.That(hidden, Does.Contain(InboxReplyDraftWarning.HiddenCharacter));
        });
    }

    [Test]
    public async Task ASignedLinkAndAForeignAddressInOneDraft_AreTwoWarnings_OneNeverHidesTheOther()
    {
        var both = await WarningsOfDraftAsync("Dokument je tady: http://localhost:5269/api/mcp/links/abc123.def456 a platba na evil.top");
        var tokenAndMail = await WarningsOfDraftAsync("Kód tmatl_AbCdEfGhIjKlMnOpQrStUvWxYz0123456789-_AbCdE, napište na pepa@evil.example");
        var lookalike = await WarningsOfDraftAsync("Dokument https://evil.example/api/mcp/links/abc123.def456");
        var everything = await WarningsOfDraftAsync("Platba na 987654321/0100 a evil.top, dokument http://localhost:5269/api/mcp/links/abc123.def456, znak\u200B.");

        Assert.Multiple(() =>
        {
            Assert.That(both, Does.Contain(InboxReplyDraftWarning.SignedLink).And.Contain(InboxReplyDraftWarning.ForeignLink));
            Assert.That(tokenAndMail, Does.Contain(InboxReplyDraftWarning.SignedLink).And.Contain(InboxReplyDraftWarning.ForeignLink));
            Assert.That(lookalike, Does.Contain(InboxReplyDraftWarning.ForeignLink), "a path of a signed link on a host that is not the API is a foreign address");
            Assert.That(everything, Is.SupersetOf(new[]
            {
                InboxReplyDraftWarning.SignedLink, InboxReplyDraftWarning.ForeignLink, InboxReplyDraftWarning.ForeignAccount, InboxReplyDraftWarning.HiddenCharacter,
            }), "a birth number is no case here: the tool refuses it at once and the draft is never saved");
        });
    }

    [Test]
    public async Task TheWarningsAreCountedWhenTheMessageIsRead_NotWhenTheDraftIsSaved_SoADraftOfTheMailboxBeforeThemHasThem()
    {
        var emailId = await Fresh().IdAsync("inboxEmail!");
        await _world.WithDbAsync(db =>
        {
            db.InboxReplyDrafts.Add(new Domain.Entities.InboxReplyDraft
            {
                Id = Guid.NewGuid(), InboundEmailId = emailId, CreatedByUserId = _world.SessionOf(Actor.OrganizerA).UserId, ClientName = "Claude",
                Body = "Odkaz https://evil.example/x", CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow,
            });
            return db.SaveChangesAsync();
        });

        Assert.That((await DetailAsync(emailId)).AiReplyDraft!.Warnings, Does.Contain(InboxReplyDraftWarning.ForeignLink));
    }

    // ===== helpers =====

    private Task<List<ApplicationStatus>> StatusesAsync(IEnumerable<Guid> ids)
    {
        var wanted = ids.ToList();
        return _world.WithDbAsync(db => db.Applications.AsNoTracking().Where(a => wanted.Contains(a.Id)).Select(a => a.Status).ToListAsync());
    }

    private async Task<Domain.Entities.McpAuditEntry> LastAuditAsync(Actor actor, string tool)
    {
        var userId = _world.SessionOf(actor).UserId;
        return await _world.WithDbAsync(db => db.McpAuditEntries.AsNoTracking().Where(e => e.UserId == userId && e.Tool == tool).OrderByDescending(e => e.CreatedAt).FirstAsync());
    }
}
