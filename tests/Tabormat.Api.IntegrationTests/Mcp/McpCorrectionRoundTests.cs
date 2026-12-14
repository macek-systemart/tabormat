using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Tabormat.Api.IntegrationTests.Authz;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Api.Mcp;
using Tabormat.Domain.Entities;
using Tabormat.Shared;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests.Mcp;

/// <summary>
/// The tests of the correction round of the write tools (D-120, T3 to T13 of the test review): what a bulk tool does with a list of ids that are not all the caller's, what the
/// tools that save an attachment or send e-mail do and do not cause, the budgets of e-mails, the order in which a tool
/// looks at the owner and at the input, and the mailbox of one tenant against the call of another. Each fixture has a world of its own, so what a test changes never reaches another.
/// </summary>
[TestFixture]
public class McpCorrectionRoundTests
{
    private McpReadWorld _world = null!;

    [OneTimeSetUp]
    public async Task SetUp() => _world = await McpReadWorld.BuildAsync(new Dictionary<string, string?>
    {
        ["Mcp:ReadPermitLimit"] = "5000",
        ["Mcp:WritePermitLimit"] = "5000",
        ["Mcp:EmailEffectsPerUserPerHour"] = "5000",
        ["RateLimiting:InboxReplyPermitLimit"] = "5000",
    });

    [OneTimeTearDown]
    public void TearDown() => _world.Dispose();

    private AuthzContext Fresh() => new(_world.Scenario);

    private Tabormat.Api.IntegrationTests.Infrastructure.RecordingEmailQueue Queue => _world.Host.Factory.EmailQueue;

    private async Task<McpAuditEntry> LastAuditAsync(Actor actor, string tool)
    {
        var userId = _world.SessionOf(actor).UserId;
        return await _world.WithDbAsync(db => db.McpAuditEntries.AsNoTracking().Where(e => e.UserId == userId && e.Tool == tool).OrderByDescending(e => e.CreatedAt).FirstAsync());
    }

    private static Task<Guid> AttachmentOfAsync(McpReadWorld world, Guid emailId) =>
        world.WithDbAsync(db => db.InboundEmailAttachments.Where(a => a.InboundEmailId == emailId).Select(a => a.Id).SingleAsync());

    // ===== T5: an attachment saved as a document waits for a person =====

    [Test]
    public async Task AnAttachmentSavedAsADocument_IsPendingReview_NeverApproved_AndTheParentGetsOnlyTheConfirmationOfReceipt()
    {
        var context = Fresh();
        var emailId = await context.IdAsync("inboxEmail!");
        var applicationId = await context.IdAsync("application!");
        await _world.MakeMailFromTheGuardianAsync(emailId, applicationId);
        var attachmentId = await AttachmentOfAsync(_world, emailId);
        var parentEmail = await _world.WithDbAsync(db => db.PrimaryGuardians.Where(g => g.ApplicationId == applicationId).Select(g => g.Email).SingleAsync());
        var mailsBefore = Queue.EmailsTo(parentEmail).Count();

        var reply = await _world.CallAsync(Actor.OrganizerA, "save_inbox_attachment_as_document",
            new { emailId, attachmentId, applicationId, requiredDocumentId = _world.RequiredDocumentId });

        Assert.That(McpReadWorld.IsError(reply), Is.False, reply.Body);
        var documentId = McpReadWorld.StructuredOf(reply)!["documentId"]!.GetValue<Guid>();
        var stored = await _world.WithDbAsync(db => db.ApplicationDocuments.AsNoTracking().SingleAsync(d => d.Id == documentId));
        Assert.Multiple(() =>
        {
            Assert.That(McpReadWorld.StructuredOf(reply)!["status"]!.GetValue<string>(), Is.EqualTo("PendingReview"));
            Assert.That(stored.Status, Is.EqualTo(ApplicationDocumentStatus.PendingReview), "an AI client files a document, a person approves it (R2)");
            Assert.That(stored.ReviewedAt, Is.Null);
            Assert.That(stored.ReviewedByUserId, Is.Null);
            Assert.That(Queue.EmailsTo(parentEmail).Skip(mailsBefore).Select(m => m.TemplateCode), Is.EqualTo(new[] { "document_received" }),
                "the parent is told that the document arrived (D-139) and nothing that approves it: the document waits");
        });
    }

    // ===== T6: a bulk tool with ids that are not all the caller's =====

    [Test]
    public async Task ABulkStatusChange_WithMixedIds_ChangesOnlyTheOnesTheCallerOwns_AndTheOthersReadLikeMissingOnes()
    {
        var own = await Fresh().IdAsync("application!");
        var foreign = _world.ApplicationBId;
        var missing = Guid.NewGuid();
        var foreignBefore = await _world.WithDbAsync(db => db.Applications.AsNoTracking().Where(a => a.Id == foreign).Select(a => a.Status).SingleAsync());

        var (preview, real) = await _world.CallTwoStepAsync(Actor.OrganizerA, "bulk_update_application_status",
            new { campId = _world.CampId, applicationIds = new[] { own, foreign, missing }, newStatus = "Rejected", rejectionReason = "CapacityFull" });

        Assert.That(McpReadWorld.IsError(preview), Is.False, preview.Body);
        var shown = McpReadWorld.StructuredOf(preview)!;
        Assert.That((shown["wouldApply"]!.GetValue<int>(), shown["requested"]!.GetValue<int>()), Is.EqualTo((1, 3)));
        Assert.That(McpReadWorld.IsError(real), Is.False, real.Body);
        var done = McpReadWorld.StructuredOf(real)!;
        var problems = done["items"]!.AsArray().Where(i => i!["id"]!.GetValue<Guid>() != own).Select(i => i!["problem"]!.GetValue<string>()).ToList();
        Assert.Multiple(() =>
        {
            Assert.That((done["applied"]!.GetValue<int>(), done["failed"]!.GetValue<int>()), Is.EqualTo((1, 2)));
            Assert.That(problems, Is.All.EqualTo(McpToolResult.NotFoundText), "an id of another tenant and an id that does not exist read the same");
        });
        Assert.That(await _world.WithDbAsync(db => db.Applications.AsNoTracking().Where(a => a.Id == own).Select(a => a.Status).SingleAsync()), Is.EqualTo(ApplicationStatus.Rejected));
        Assert.That(await _world.WithDbAsync(db => db.Applications.AsNoTracking().Where(a => a.Id == foreign).Select(a => a.Status).SingleAsync()), Is.EqualTo(foreignBefore), "the application of the other tenant is untouched");
        var audit = await LastAuditAsync(Actor.OrganizerA, "bulk_update_application_status");
        Assert.That((audit.Outcome, audit.Affected), Is.EqualTo((McpAuditOutcome.Ok, 1)));
    }

    // ===== T10: the one list of the checks a submission passes =====

    [Test]
    public async Task AMailOfAnotherTenant_IsNotMarkedRead_ByTheCallOfAnotherOrganizer()
    {
        var emailId = await _world.AddFamilyMailAsync();

        var theirs = await _world.CallAsync(Actor.OrganizerB, "mark_all_inbox_messages_read", new { });

        Assert.That(McpReadWorld.IsError(theirs), Is.False, theirs.Body);
        Assert.That(await _world.WithDbAsync(db => db.InboundEmails.AsNoTracking().Where(e => e.Id == emailId).Select(e => e.ReadAt).SingleAsync()), Is.Null,
            "the call of organizer B marks his own mailbox, never that of organizer A");

        var own = await _world.CallAsync(Actor.OrganizerA, "mark_all_inbox_messages_read", new { });

        Assert.That(McpReadWorld.IsError(own), Is.False, own.Body);
        Assert.That(await _world.WithDbAsync(db => db.InboundEmails.AsNoTracking().Where(e => e.Id == emailId).Select(e => e.ReadAt).SingleAsync()), Is.Not.Null, "the call of the owner does");
    }

    // ===== T9: a message that holds a draft can be deleted =====

    [Test]
    public async Task DeletingAMessage_TakesItsDraftAlong()
    {
        var emailId = await Fresh().IdAsync("inboxEmail!");
        var draft = await _world.CallAsync(Actor.OrganizerA, "reply_to_inbox_message", new { emailId, body = "Koncept, který zmizí se zprávou." });
        Assert.That(McpReadWorld.IsError(draft), Is.False, draft.Body);
        Assert.That(await _world.WithDbAsync(db => db.InboxReplyDrafts.CountAsync(d => d.InboundEmailId == emailId)), Is.EqualTo(1));

        var deleted = await _world.CallAsync(Actor.OrganizerA, "delete_inbox_message", new { emailId });

        Assert.That(McpReadWorld.IsError(deleted), Is.False, deleted.Body);
        Assert.Multiple(async () =>
        {
            Assert.That(await _world.WithDbAsync(db => db.InboundEmails.AnyAsync(e => e.Id == emailId)), Is.False);
            Assert.That(await _world.WithDbAsync(db => db.InboxReplyDrafts.AnyAsync(d => d.InboundEmailId == emailId)), Is.False, "no draft is left behind for a message that is gone");
        });
    }

    // ===== A4: two calls that save the draft of one message at once =====

    [Test]
    public async Task TwoDraftsSavedAtOnce_BothAreAnswered_AndOneRowIsLeft()
    {
        for (var round = 0; round < 5; round++)
        {
            var emailId = await Fresh().IdAsync("inboxEmail!");

            var replies = await Task.WhenAll(
                _world.CallAsync(Actor.OrganizerA, "reply_to_inbox_message", new { emailId, body = $"První text kola {round}" }),
                _world.CallAsync(Actor.OrganizerA, "reply_to_inbox_message", new { emailId, body = $"Druhý text kola {round}" }));

            Assert.That(replies.Select(McpReadWorld.IsError), Is.All.False, $"round {round}: {string.Join(" | ", replies.Select(r => r.Body))}");
            var bodies = await _world.WithDbAsync(db => db.InboxReplyDrafts.AsNoTracking().Where(d => d.InboundEmailId == emailId).Select(d => d.Body).ToListAsync());
            Assert.That(bodies, Has.Count.EqualTo(1), $"round {round}: a message has one draft");
            Assert.That(bodies[0], Does.StartWith("Prv").Or.StartWith("Druh"), "the later text overwrites the earlier, whichever it is");
        }
    }

    // ===== A1: the owner is looked at before the input =====

    [Test]
    public async Task ACustomFieldOfAnotherTenant_IsNotFound_WhateverTheInputIs_AndItsSensitivityIsNotGivenAway()
    {
        var arguments = new { campId = _world.CampId, fieldId = _world.SensitiveFieldId, isSensitive = false };

        var reply = await _world.CallAsync(Actor.OrganizerB, "update_camp_custom_field", arguments);

        Assert.That(McpReadWorld.IsError(reply), Is.True);
        Assert.That(McpReadWorld.TextOf(reply), Is.EqualTo(McpToolResult.NotFoundText), "not 'the field is sensitive and cannot be turned off'");
        var audit = await LastAuditAsync(Actor.OrganizerB, "update_camp_custom_field");
        Assert.That((audit.Outcome, audit.StatusCode), Is.EqualTo((McpAuditOutcome.Error, 404)));
    }

    [Test]
    public async Task ARequiredDocumentOfAnotherTenant_IsNotFound_WhateverTheInputIs()
    {
        var reply = await _world.CallAsync(Actor.OrganizerB, "update_camp_required_document",
            new { campId = _world.CampId, documentId = _world.RequiredDocumentId, allowedFileTypes = new[] { ".exe" } });

        Assert.That(McpReadWorld.IsError(reply), Is.True);
        Assert.That(McpReadWorld.TextOf(reply), Is.EqualTo(McpToolResult.NotFoundText));
    }

    // ===== R3, R6: the text guard in front of every write tool =====

    private static IEnumerable<TestCaseData> TextsTheGuardRefuses()
    {
        // The guard stands in front of every write tool; the note of a file that an assistant saves from the mailbox is a text the tool takes, and the tool never runs for a refused one.
        yield return new TestCaseData("save_inbox_attachment_as_file", "Rodné číslo dítěte 060101/1234", McpOutboundTextGuard.BirthNumberText, McpAuditReasons.BirthNumber).SetName("a_birth_number_in_the_note_of_a_file");
        yield return new TestCaseData("save_inbox_attachment_as_file", "Platba na účet 987654321/0100", McpOutboundTextGuard.ForeignAccountText, McpAuditReasons.ForeignAccount).SetName("a_foreign_account_in_the_note_of_a_file");
        yield return new TestCaseData("save_inbox_attachment_as_file", "Mapa https://evil.example/mapa", McpOutboundTextGuard.ForeignLinkText, McpAuditReasons.ForeignLink).SetName("a_foreign_link_in_the_note_of_a_file");
        yield return new TestCaseData("save_inbox_attachment_as_file", "Poznámka\u202Ex", McpOutboundTextGuard.HiddenCharacterText, McpAuditReasons.HiddenCharacter).SetName("a_hidden_character_in_the_note_of_a_file");
    }

    [TestCaseSource(nameof(TextsTheGuardRefuses))]
    public async Task ATextTheGuardRefuses_IsRefusedBeforeTheToolRuns_AndAuditedWithTheReason(string tool, string note, string text, string reason)
    {
        var filesBefore = await _world.WithDbAsync(db => db.ApplicationFiles.CountAsync());

        var reply = await _world.CallAsync(Actor.OrganizerA, tool,
            new { emailId = _world.MarkedMailId, attachmentId = _world.InboxAttachmentId, applicationId = _world.MarkedApplicationId, note });

        Assert.That(McpReadWorld.IsError(reply), Is.True, reply.Body);
        Assert.That(McpReadWorld.TextOf(reply), Is.EqualTo(text));
        Assert.That(await _world.WithDbAsync(db => db.ApplicationFiles.CountAsync()), Is.EqualTo(filesBefore), "the tool did not run");
        var audit = await LastAuditAsync(Actor.OrganizerA, tool);
        Assert.That((audit.Outcome, audit.Reason, audit.StatusCode), Is.EqualTo((McpAuditOutcome.Rejected, reason, 400)));
    }

    [Test]
    public async Task AnIdentifierWhoseHexDigitsSpellAnIban_IsNoText_TheCallReachesTheTool()
    {
        // The hex digits of a Guid can spell the German example IBAN with a valid checksum; the id is not a text, so the guard lets the call through and the tool says the message does not exist.
        var reply = await _world.CallAsync(Actor.OrganizerA, "delete_inbox_message", new { emailId = Guid.Parse("de893704-0044-0532-0130-000000000000") });

        Assert.That(McpReadWorld.IsError(reply), Is.True, reply.Body);
        Assert.That(McpReadWorld.TextOf(reply), Is.EqualTo(McpToolResult.NotFoundText), "not 'bank details only in the application'");
    }
}

/// <summary>
/// The e-mail budget of the tools that write (D-120, T8), tool by tool: with a budget of one e-mail an hour the first call of the tool goes through and the second is refused with the
/// text about the budget, nothing is queued by it, and the audit says why. A world of its own for every tool: the budget is the user's, so the calls of one tool would spend it
/// for the next.
/// </summary>
[TestFixture]
public class McpEmailBudgetPerToolTests
{
    private sealed record Spender(string Tool, Func<McpReadWorld, Task<object>> Arguments, bool TwoStep = false)
    {
        public override string ToString() => Tool;
    }

    private static AuthzContext Fresh(McpReadWorld w) => new(w.Scenario);

    public static IEnumerable<TestCaseData> Spenders()
    {
        Spender[] all =
        [
            new("update_application_status", async w => new { applicationId = await Fresh(w).IdAsync("application!"), newStatus = "Rejected", rejectionReason = "CapacityFull" }),
            new("bulk_update_application_status", async w => new { campId = w.CampId, applicationIds = new[] { await Fresh(w).IdAsync("application!") }, newStatus = "Rejected", rejectionReason = "CapacityFull" }, TwoStep: true),
            new("send_invoices", async w => new { invoiceIds = new[] { await Fresh(w).IdAsync("invoice!") } }, TwoStep: true),
            new("record_invoice_payment", async w => new { invoiceId = await Fresh(w).IdAsync("invoice!") }),
            new("cancel_invoice", async w => new { invoiceId = await Fresh(w).IdAsync("invoice!"), cancelReason = "IssuedByMistake" }),
            new("review_application_document", async w =>
            {
                var c = Fresh(w);
                return new { applicationId = await c.IdAsync("application!"), documentId = await c.IdAsync("document!"), status = "Rejected", reason = "Unreadable" };
            }),
            // The confirmation that a document arrived goes to the parent (D-139): one e-mail of the budget. An application and a mail of its own for every call.
            new("save_inbox_attachment_as_document", async w =>
            {
                var c = Fresh(w);
                var emailId = await c.IdAsync("inboxEmail!");
                var applicationId = await c.IdAsync("application!");
                await w.MakeMailFromTheGuardianAsync(emailId, applicationId);
                return new { emailId, attachmentId = await w.WithDbAsync(db => db.InboundEmailAttachments.Where(a => a.InboundEmailId == emailId).Select(a => a.Id).SingleAsync()), applicationId, requiredDocumentId = w.RequiredDocumentId };
            }),
            // An event of its own for every call, with one required document its one application lacks: one parent is one e-mail of the budget (W1, D-142).
            new("send_missing_documents_reminder", async w =>
            {
                var campId = await Fresh(w).IdAsync("camp!");
                await w.Scenario.OrganizerA.CreateRequiredDocumentAsync(campId, submissionRequired: true, $"Doklad {Guid.NewGuid():N}"[..20]);
                await w.Scenario.Factory.SeedApprovedApplicationAsync(campId, w.Scenario.ParentA, Tabormat.Shared.Enums.ApplicationStatus.New);
                return new { campId };
            }, TwoStep: true),
        ];
        return all.Select(s => new TestCaseData(s).SetName($"{s.Tool}_is_held_to_the_budget_of_emails"));
    }

    [TestCaseSource(nameof(Spenders))]
    public async Task ATool_IsHeldToTheEmailBudgetOfTheUser(object spender)
    {
        var tool = (Spender)spender;
        using var world = await McpReadWorld.BuildAsync(new Dictionary<string, string?>
        {
            ["Mcp:ReadPermitLimit"] = "5000",
            ["Mcp:WritePermitLimit"] = "5000",
            ["Mcp:EmailEffectsPerUserPerHour"] = "1",
        });

        async Task<RawMcp.Reply> CallOnceAsync()
        {
            var arguments = await tool.Arguments(world);
            return tool.TwoStep
                ? (await world.CallTwoStepAsync(Actor.OrganizerA, tool.Tool, arguments)).Real
                : await world.CallAsync(Actor.OrganizerA, tool.Tool, arguments);
        }

        var first = await CallOnceAsync();
        Assert.That(McpReadWorld.IsError(first), Is.False, $"{tool.Tool}: the first call is within the budget: {first.Body}");

        var queued = world.Host.Factory.EmailQueue.Emails.Count;
        var second = await CallOnceAsync();

        Assert.That(McpReadWorld.IsError(second), Is.True, $"{tool.Tool}: {second.Body}");
        Assert.That(McpReadWorld.TextOf(second), Is.EqualTo(McpWriteGuard.EmailBudgetText));
        Assert.That(world.Host.Factory.EmailQueue.Emails.Count, Is.EqualTo(queued), "a refused call queues nothing");
        var userId = world.SessionOf(Actor.OrganizerA).UserId;
        var audit = await world.WithDbAsync(db => db.McpAuditEntries.AsNoTracking().Where(e => e.UserId == userId && e.Tool == tool.Tool).OrderByDescending(e => e.CreatedAt).FirstAsync());
        Assert.That((audit.Outcome, audit.Reason), Is.EqualTo((McpAuditOutcome.Rejected, McpAuditReasons.EmailBudget)));
    }
}
