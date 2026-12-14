using Microsoft.EntityFrameworkCore;
using Tabormat.Api.IntegrationTests.Authz;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Api.Mcp;
using Tabormat.Domain.Entities;
using Tabormat.Shared;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests.Mcp;

/// <summary>
/// The real run of a bulk tool is the one the organizer was shown (D-120, R4), end to end through <c>tools/call</c>: it needs the token of the preview, the token is bound to the
/// arguments, to the user and to what the preview found, and only what the preview said would be done is done. Whatever the real call refuses, it refuses before anything changed.
/// </summary>
[TestFixture]
public class McpPreviewFlowTests
{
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

    private AuthzContext Fresh() => new(_world.Scenario);

    private Task<List<ApplicationStatus>> StatusesAsync(IEnumerable<Guid> ids)
    {
        var wanted = ids.ToList();
        return _world.WithDbAsync(db => db.Applications.AsNoTracking().Where(a => wanted.Contains(a.Id)).Select(a => a.Status).ToListAsync());
    }

    private async Task<McpAuditEntry> LastAuditAsync(Actor actor, string tool)
    {
        var userId = _world.SessionOf(actor).UserId;
        return await _world.WithDbAsync(db => db.McpAuditEntries.AsNoTracking().Where(e => e.UserId == userId && e.Tool == tool).OrderByDescending(e => e.CreatedAt).FirstAsync());
    }

    private Task<DateTime?> SentAtAsync(Guid invoiceId) => _world.WithDbAsync(db => db.Invoices.AsNoTracking().Where(i => i.Id == invoiceId).Select(i => i.SentAt).SingleAsync());

    private static void AssertRefused(RawMcp.Reply reply, string text) =>
        Assert.That((McpReadWorld.IsError(reply), McpReadWorld.TextOf(reply)), Is.EqualTo((true, text)), reply.Body);

    private static string ItemResult(RawMcp.Reply reply, Guid id) =>
        McpReadWorld.StructuredOf(reply)!["items"]!.AsArray().Single(i => i!["id"]!.GetValue<Guid>() == id)!["result"]!.GetValue<string>();

    // ===== The token of the preview =====

    [Test]
    public async Task APreview_HandsOutAToken_AndSaysWhenItRunsOut()
    {
        var applicationId = await Fresh().IdAsync("application!");

        var preview = await _world.CallAsync(Actor.OrganizerA, "bulk_update_application_status",
            new { campId = _world.CampId, applicationIds = new[] { applicationId }, newStatus = "Rejected", rejectionReason = "CapacityFull" });

        var shown = McpReadWorld.StructuredOf(preview)!;
        Assert.That(shown["previewToken"]!.GetValue<string>(), Is.Not.Empty);
        Assert.That(shown["previewExpiresAt"]!.GetValue<DateTimeOffset>(), Is.GreaterThan(DateTimeOffset.UtcNow.AddMinutes(8)).And.LessThanOrEqualTo(DateTimeOffset.UtcNow.AddMinutes(10).AddSeconds(5)));
        Assert.That(shown["note"]!.GetValue<string>(), Does.Contain("previewToken"));
    }

    private sealed record RealCase(object Arguments, Func<Task<bool>> Untouched);

    /// <summary>A real call of each bulk tool against targets of organizer A made for the call, and a check that it left them as they were.</summary>
    private async Task<RealCase> CaseAsync(string tool)
    {
        switch (tool)
        {
            case "bulk_update_application_status":
                var applicationId = await Fresh().IdAsync("application!");
                return new(new { campId = _world.CampId, applicationIds = new[] { applicationId }, newStatus = "Rejected", rejectionReason = "CapacityFull" },
                    async () => (await StatusesAsync([applicationId])).Single() == ApplicationStatus.New);
            case "generate_invoices":
                var approvedId = await Fresh().IdAsync("approvedApplication!");
                return new(new { campId = _world.CampId, applicationIds = new[] { approvedId } },
                    async () => !await _world.WithDbAsync(db => db.Invoices.AnyAsync(i => i.ApplicationId == approvedId)));
            case "send_invoices":
                var invoiceId = await Fresh().IdAsync("invoice!");
                return new(new { invoiceIds = new[] { invoiceId } }, async () => await SentAtAsync(invoiceId) is null);
            case "send_invoice_reminder":
                var reminded = await Fresh().IdAsync("invoice!");
                return new(new { invoiceIds = new[] { reminded } },
                    async () => await _world.WithDbAsync(db => db.Invoices.AsNoTracking().Where(i => i.Id == reminded).Select(i => i.ReminderCount).SingleAsync()) == 0);
            case "bulk_set_inbox_message_state":
                var read = await Fresh().IdAsync("inboxEmail!");
                return new(new { emailIds = new[] { read }, action = "Read" },
                    async () => await _world.WithDbAsync(db => db.InboundEmails.AsNoTracking().Where(e => e.Id == read).Select(e => e.ReadAt).SingleAsync()) is null);
            case "bulk_delete_inbox_messages":
                var deleted = await Fresh().IdAsync("inboxEmail!");
                return new(new { emailIds = new[] { deleted } }, async () => await _world.WithDbAsync(db => db.InboundEmails.AnyAsync(e => e.Id == deleted)));
            case "send_missing_documents_reminder":
                // An event of its own with one required document that its one application lacks: the real call mails the parent of it, so the check is that no urge was queued.
                var urgedCamp = await Fresh().IdAsync("camp!");
                await _world.Scenario.OrganizerA.CreateRequiredDocumentAsync(urgedCamp, submissionRequired: true, $"Doklad {Guid.NewGuid():N}"[..20]);
                await _world.Scenario.Factory.SeedApprovedApplicationAsync(urgedCamp, _world.Scenario.ParentA, ApplicationStatus.New);
                var urgesBefore = UrgesQueued();
                return new(new { campId = urgedCamp }, () => Task.FromResult(UrgesQueued() == urgesBefore));
            default:
                throw new ArgumentOutOfRangeException(nameof(tool), tool, null);
        }
    }

    private int UrgesQueued() => _world.Host.Factory.EmailQueue.Emails.Count(m => m.TemplateCode == "document_missing_reminder");

    private static readonly string[] BulkTools =
    [
        "bulk_update_application_status", "generate_invoices", "send_invoices", "send_invoice_reminder", "bulk_set_inbox_message_state", "bulk_delete_inbox_messages",
        "send_missing_documents_reminder",
    ];

    [TestCaseSource(nameof(BulkTools))]
    public async Task ARealCall_WithoutAToken_IsRefused_ChangesNothing_AndIsAuditedAsPreviewRequired(string tool)
    {
        var (arguments, untouched) = await CaseAsync(tool);

        var withoutToken = await _world.CallAsync(Actor.OrganizerA, tool, McpTwoStep.Real(arguments, null));
        var emptyToken = await _world.CallAsync(Actor.OrganizerA, tool, McpTwoStep.Real(arguments, ""));

        AssertRefused(withoutToken, McpWriteGuard.PreviewRequiredText);
        AssertRefused(emptyToken, McpWriteGuard.PreviewRequiredText);
        Assert.That(await untouched(), Is.True, "the refused call changed something");
        var audit = await LastAuditAsync(Actor.OrganizerA, tool);
        Assert.That((audit.Outcome, audit.Reason, audit.StatusCode, audit.Affected), Is.EqualTo((McpAuditOutcome.Rejected, McpAuditReasons.PreviewRequired, 400, 0)));
    }

    [TestCaseSource(nameof(BulkTools))]
    public async Task ARealCall_WithATokenThatIsNotOne_IsRefusedLikeAChangedState_AndChangesNothing(string tool)
    {
        var (arguments, untouched) = await CaseAsync(tool);

        var garbage = await _world.CallAsync(Actor.OrganizerA, tool, McpTwoStep.Real(arguments, "AAAA-not-a-token"));

        AssertRefused(garbage, McpWriteGuard.PreviewChangedText);
        Assert.That(await untouched(), Is.True);
        Assert.That((await LastAuditAsync(Actor.OrganizerA, tool)).Reason, Is.EqualTo(McpAuditReasons.PreviewChanged));
    }

    [TestCaseSource(nameof(BulkTools))]
    public async Task TheRealCall_WithTheTokenOfItsPreview_Passes(string tool)
    {
        var (arguments, _) = await CaseAsync(tool);

        var (preview, real) = await _world.CallTwoStepAsync(Actor.OrganizerA, tool, arguments);

        Assert.That(McpReadWorld.IsError(preview), Is.False, preview.Body);
        Assert.That(McpReadWorld.IsError(real), Is.False, real.Body);
        Assert.That(McpReadWorld.StructuredOf(real)!["dryRun"]?.GetValue<bool>(), Is.False.Or.Null);
    }

    [Test]
    public async Task ATokenOfAnotherUser_IsRefused_EvenForTheSameArguments()
    {
        var applicationId = await Fresh().IdAsync("application!");
        var arguments = new { campId = _world.CampId, applicationIds = new[] { applicationId }, newStatus = "Rejected", rejectionReason = "CapacityFull" };
        // Organizer B may preview the call (every target of it is, for B, a thing that is not there) and gets a token of his own.
        var strangers = await _world.CallAsync(Actor.OrganizerB, "bulk_update_application_status", McpTwoStep.Preview(arguments));
        Assert.That(McpReadWorld.StructuredOf(strangers)!["wouldApply"]!.GetValue<int>(), Is.Zero);

        var real = await _world.CallAsync(Actor.OrganizerA, "bulk_update_application_status", McpTwoStep.Real(arguments, McpTwoStep.TokenOf(strangers)));

        AssertRefused(real, McpWriteGuard.PreviewChangedText);
        Assert.That(await StatusesAsync([applicationId]), Is.All.EqualTo(ApplicationStatus.New));
    }

    [Test]
    public async Task ATokenOfAnotherTool_IsRefused()
    {
        var invoiceId = await Fresh().IdAsync("invoice!");
        var preview = await _world.CallAsync(Actor.OrganizerA, "send_invoices", McpTwoStep.Preview(new { invoiceIds = new[] { invoiceId } }));

        var real = await _world.CallAsync(Actor.OrganizerA, "send_invoice_reminder", McpTwoStep.Real(new { invoiceIds = new[] { invoiceId } }, McpTwoStep.TokenOf(preview)));

        AssertRefused(real, McpWriteGuard.PreviewChangedText);
        Assert.That(await SentAtAsync(invoiceId), Is.Null);
    }

    [Test]
    public async Task ARealCall_WithOtherArgumentsThanThePreview_IsRefused_ChangesNothing()
    {
        var applicationId = await Fresh().IdAsync("application!");
        var shown = new { campId = _world.CampId, applicationIds = new[] { applicationId }, newStatus = "Rejected", rejectionReason = "CapacityFull" };
        var preview = await _world.CallAsync(Actor.OrganizerA, "bulk_update_application_status", McpTwoStep.Preview(shown));

        var otherStatus = await _world.CallAsync(Actor.OrganizerA, "bulk_update_application_status",
            McpTwoStep.Real(new { campId = _world.CampId, applicationIds = new[] { applicationId }, newStatus = "Cancelled" }, McpTwoStep.TokenOf(preview)));
        var otherReason = await _world.CallAsync(Actor.OrganizerA, "bulk_update_application_status",
            McpTwoStep.Real(new { campId = _world.CampId, applicationIds = new[] { applicationId }, newStatus = "Rejected", rejectionReason = "AgeOutOfRange" }, McpTwoStep.TokenOf(preview)));
        var moreIds = await _world.CallAsync(Actor.OrganizerA, "bulk_update_application_status",
            McpTwoStep.Real(new { campId = _world.CampId, applicationIds = new[] { applicationId, await Fresh().IdAsync("application!") }, newStatus = "Rejected", rejectionReason = "CapacityFull" }, McpTwoStep.TokenOf(preview)));

        AssertRefused(otherStatus, McpWriteGuard.PreviewChangedText);
        AssertRefused(otherReason, McpWriteGuard.PreviewChangedText);
        AssertRefused(moreIds, McpWriteGuard.PreviewChangedText);
        Assert.That(await StatusesAsync([applicationId]), Is.All.EqualTo(ApplicationStatus.New));
    }

    [Test]
    public async Task ARealCall_AfterTheStateMovedSinceThePreview_IsRefused_AndChangesNothing()
    {
        var first = await Fresh().IdAsync("application!");
        var second = await Fresh().IdAsync("application!");
        var arguments = new { campId = _world.CampId, applicationIds = new[] { first, second }, newStatus = "Rejected", rejectionReason = "CapacityFull" };
        var preview = await _world.CallAsync(Actor.OrganizerA, "bulk_update_application_status", McpTwoStep.Preview(arguments));
        Assert.That(McpReadWorld.StructuredOf(preview)!["wouldApply"]!.GetValue<int>(), Is.EqualTo(2));
        // Between the preview and the call somebody (the organizer in the application, a parent) moves one of the two.
        await _world.WithDbAsync(async db =>
        {
            (await db.Applications.SingleAsync(a => a.Id == first)).Status = ApplicationStatus.Cancelled;
            return await db.SaveChangesAsync();
        });

        var real = await _world.CallAsync(Actor.OrganizerA, "bulk_update_application_status", McpTwoStep.Real(arguments, McpTwoStep.TokenOf(preview)));

        AssertRefused(real, McpWriteGuard.PreviewChangedText);
        Assert.That(await StatusesAsync([second]), Is.All.EqualTo(ApplicationStatus.New), "what the organizer did not see changed was not changed");
        Assert.That((await LastAuditAsync(Actor.OrganizerA, "bulk_update_application_status")).Reason, Is.EqualTo(McpAuditReasons.PreviewChanged));
    }

    [Test]
    public async Task ATokenThatWasUsed_FindsTheStateChangedByItself_SoTheSameCallCannotRunTwice()
    {
        var applicationId = await Fresh().IdAsync("application!");
        var arguments = new { campId = _world.CampId, applicationIds = new[] { applicationId }, newStatus = "Rejected", rejectionReason = "CapacityFull" };
        var preview = await _world.CallAsync(Actor.OrganizerA, "bulk_update_application_status", McpTwoStep.Preview(arguments));
        var token = McpTwoStep.TokenOf(preview);

        var once = await _world.CallAsync(Actor.OrganizerA, "bulk_update_application_status", McpTwoStep.Real(arguments, token));
        var again = await _world.CallAsync(Actor.OrganizerA, "bulk_update_application_status", McpTwoStep.Real(arguments, token));

        Assert.That(McpReadWorld.IsError(once), Is.False, once.Body);
        Assert.That(McpReadWorld.StructuredOf(once)!["applied"]!.GetValue<int>(), Is.EqualTo(1));
        AssertRefused(again, McpWriteGuard.PreviewChangedText);
    }

    // ===== Only what the preview said would be done is done =====

    [Test]
    public async Task GenerateInvoices_ForAnApplicationOfAnotherEventOfTheSameOrganizer_IsReported_AndNotInvoiced()
    {
        var factory = _world.Host.Factory;
        var organizer = _world.SessionOf(Actor.OrganizerA);
        var otherCamp = await factory.SeedCampAsync(organizer);
        var ofAnotherEvent = await factory.SeedApprovedApplicationAsync(otherCamp, _world.SessionOf(Actor.ParentA));
        var ofThisEvent = await Fresh().IdAsync("approvedApplication!");

        var (preview, real) = await _world.CallTwoStepAsync(Actor.OrganizerA, "generate_invoices",
            new { campId = _world.CampId, applicationIds = new[] { ofThisEvent, ofAnotherEvent } });

        Assert.That(ItemResult(preview, ofAnotherEvent), Is.EqualTo(McpBulk.WouldFail), "the preview already says it");
        Assert.That(ItemResult(real, ofAnotherEvent), Is.EqualTo(McpBulk.Failed));
        Assert.That(ItemResult(real, ofThisEvent), Is.EqualTo(McpBulk.Applied), real.Body);
        Assert.That(await _world.WithDbAsync(db => db.Invoices.CountAsync(i => i.ApplicationId == ofAnotherEvent)), Is.Zero, "an application of another event is not invoiced under this one");
        Assert.That(await _world.WithDbAsync(db => db.Invoices.CountAsync(i => i.ApplicationId == ofThisEvent)), Is.EqualTo(1));
    }

    /// <summary>An invoice of an event that has become free after the invoice was made (D-052): it can be read, paid and cancelled, never sent.</summary>
    private async Task<Guid> InvoiceOfAFreeEventAsync()
    {
        var factory = _world.Host.Factory;
        var organizer = _world.SessionOf(Actor.OrganizerA);
        var campId = await factory.SeedCampAsync(organizer);
        var applicationId = await factory.SeedApprovedApplicationAsync(campId, _world.SessionOf(Actor.ParentA));
        var invoice = await organizer.GenerateInvoiceAsync(applicationId);
        await factory.WithDbAsync(async db =>
        {
            (await db.Camps.SingleAsync(c => c.Id == campId)).Price = 0m;
            await db.SaveChangesAsync();
        });
        return invoice.InvoiceId;
    }

    [Test]
    public async Task SendInvoices_ForAnInvoiceOfAFreeEvent_IsRejectedInThePreview_AndTheOthersOfTheBatchAreStillSent()
    {
        var free = await InvoiceOfAFreeEventAsync();
        var ordinary = await Fresh().IdAsync("invoice!");

        var (preview, real) = await _world.CallTwoStepAsync(Actor.OrganizerA, "send_invoices", new { invoiceIds = new[] { free, ordinary } });

        Assert.That(ItemResult(preview, free), Is.EqualTo(McpBulk.WouldFail));
        Assert.That(McpReadWorld.StructuredOf(preview)!["items"]!.AsArray().Single(i => i!["id"]!.GetValue<Guid>() == free)!["problem"]!.GetValue<string>(), Is.EqualTo(FreeEvent.InvoicesRefusedText));
        Assert.That(ItemResult(preview, ordinary), Is.EqualTo(McpBulk.WouldApply));
        Assert.That(McpReadWorld.IsError(real), Is.False, "the service refuses a whole batch for one free invoice; the real call does not hand it one: " + real.Body);
        Assert.That(ItemResult(real, free), Is.EqualTo(McpBulk.Failed));
        Assert.That(ItemResult(real, ordinary), Is.EqualTo(McpBulk.Applied));
        Assert.That(await SentAtAsync(free), Is.Null);
        Assert.That(await SentAtAsync(ordinary), Is.Not.Null);
    }

    [Test]
    public async Task SendInvoiceReminder_ForAnInvoiceOfAFreeEvent_IsRejectedInThePreview()
    {
        var free = await InvoiceOfAFreeEventAsync();
        await _world.WithDbAsync(async db =>
        {
            (await db.Invoices.SingleAsync(i => i.Id == free)).Status = InvoiceStatus.Sent;
            return await db.SaveChangesAsync();
        });

        var (preview, real) = await _world.CallTwoStepAsync(Actor.OrganizerA, "send_invoice_reminder", new { invoiceIds = new[] { free } });

        Assert.That(ItemResult(preview, free), Is.EqualTo(McpBulk.WouldFail), "a sent invoice would get a reminder, but not one of a free event");
        Assert.That(ItemResult(real, free), Is.EqualTo(McpBulk.Failed));
        Assert.That(await _world.WithDbAsync(db => db.Invoices.AsNoTracking().Where(i => i.Id == free).Select(i => i.ReminderCount).SingleAsync()), Is.Zero);
    }

    [Test]
    public async Task ABulkTool_WithAnEmptyList_IsAnError_AndChangesNothing()
    {
        var empty = await _world.CallAsync(Actor.OrganizerA, "bulk_update_application_status",
            new { campId = _world.CampId, applicationIds = Array.Empty<Guid>(), newStatus = "Rejected", rejectionReason = "CapacityFull", dryRun = false });
        var emptyPreview = await _world.CallAsync(Actor.OrganizerA, "bulk_update_application_status",
            new { campId = _world.CampId, applicationIds = Array.Empty<Guid>(), newStatus = "Rejected", rejectionReason = "CapacityFull" });

        AssertRefused(empty, McpWriteGuard.EmptyListText);
        AssertRefused(emptyPreview, McpWriteGuard.EmptyListText);
        Assert.That((await LastAuditAsync(Actor.OrganizerA, "bulk_update_application_status")).Reason, Is.EqualTo(McpAuditReasons.EmptyList));
    }
}
