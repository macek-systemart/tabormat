using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Tabormat.Api.IntegrationTests.Authz;
using Tabormat.Api.Mcp;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Services;
using Tabormat.Domain.Entities;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests.Mcp;

/// <summary>
/// What is left of the second correction round (D-120 S6): one preview is one real call, on the tools that still send mail (the invoices and the reminders). The tools that stored a text
/// (S1, S5) left MCP in the fourth correction round, with the guard tests that stood in front of them. The calls go through <c>tools/call</c> with a write grant, as an assistant makes them.
/// </summary>
[TestFixture]
public class McpSecondCorrectionRoundTests
{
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

    private Tabormat.Api.IntegrationTests.Infrastructure.RecordingEmailQueue Queue => _world.Host.Factory.EmailQueue;

    // ===== S6: one preview is one real call =====

    /// <summary>An invoice that is open for a reminder (a reminder does not change the state of the invoice, so only the token can tell a replay from a first call).</summary>
    private static async Task<Guid> InvoiceToRemindAsync(McpReadWorld world)
    {
        var invoiceId = await new AuthzContext(world.Scenario).IdAsync("invoice!");
        await world.WithDbAsync(async db =>
        {
            (await db.Invoices.SingleAsync(i => i.Id == invoiceId)).Status = InvoiceStatus.Sent;
            return await db.SaveChangesAsync();
        });
        return invoiceId;
    }

    private static Task<int> RemindersAsync(McpReadWorld world, Guid invoiceId) =>
        world.WithDbAsync(db => db.Invoices.AsNoTracking().Where(i => i.Id == invoiceId).Select(i => i.ReminderCount).SingleAsync());

    [Test]
    public async Task TheTokenOfAReminderPreview_RemindsOnce_AndEveryReplayIsRefusedAsUsed()
    {
        var invoiceId = await InvoiceToRemindAsync(_world);
        var arguments = new { invoiceIds = new[] { invoiceId } };
        var token = McpTwoStep.TokenOf(await _world.CallAsync(Actor.OrganizerA, "send_invoice_reminder", McpTwoStep.Preview(arguments)));
        var before = Queue.Emails.Count;

        var first = await _world.CallAsync(Actor.OrganizerA, "send_invoice_reminder", McpTwoStep.Real(arguments, token));
        var replay = await _world.CallAsync(Actor.OrganizerA, "send_invoice_reminder", McpTwoStep.Real(arguments, token));
        var again = await _world.CallAsync(Actor.OrganizerA, "send_invoice_reminder", McpTwoStep.Real(arguments, token));

        Assert.Multiple(async () =>
        {
            Assert.That(McpReadWorld.IsError(first), Is.False, first.Body);
            Assert.That((McpReadWorld.IsError(replay), McpReadWorld.TextOf(replay)), Is.EqualTo((true, McpWriteGuard.PreviewUsedText)));
            Assert.That((McpReadWorld.IsError(again), McpReadWorld.TextOf(again)), Is.EqualTo((true, McpWriteGuard.PreviewUsedText)));
            Assert.That(Queue.Emails.Count, Is.EqualTo(before + 1), "one preview, one e-mail");
            Assert.That(await RemindersAsync(_world, invoiceId), Is.EqualTo(1), "reminded once");
        });
        // A refusal of the same kind is written once in a while (the audit service does not repeat it), so the entry is looked for, not read from the end.
        var userId = _world.SessionOf(Actor.OrganizerA).UserId;
        Assert.That(await _world.WithDbAsync(db => db.McpAuditEntries.AsNoTracking()
            .AnyAsync(e => e.UserId == userId && e.Tool == "send_invoice_reminder" && e.Outcome == McpAuditOutcome.Rejected && e.Reason == McpAuditReasons.PreviewUsed && e.StatusCode == 400)), Is.True);
    }

    [Test]
    public async Task OfCallsThatBringTheSameTokenAtOnce_ExactlyOneRuns()
    {
        var invoiceId = await InvoiceToRemindAsync(_world);
        var arguments = new { invoiceIds = new[] { invoiceId } };
        var token = McpTwoStep.TokenOf(await _world.CallAsync(Actor.OrganizerA, "send_invoice_reminder", McpTwoStep.Preview(arguments)));

        var replies = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => _world.CallAsync(Actor.OrganizerA, "send_invoice_reminder", McpTwoStep.Real(arguments, token))));

        Assert.Multiple(async () =>
        {
            Assert.That(replies.Count(reply => !McpReadWorld.IsError(reply)), Is.EqualTo(1), "one call runs: " + string.Join(" | ", replies.Select(reply => McpReadWorld.IsError(reply) ? McpReadWorld.TextOf(reply) : "ok")));
            Assert.That(replies.Where(McpReadWorld.IsError).Select(McpReadWorld.TextOf), Is.All.EqualTo(McpWriteGuard.PreviewUsedText), "the others are told the preview was used");
            Assert.That(await RemindersAsync(_world, invoiceId), Is.EqualTo(1), "reminded once");
        });
    }

    [Test]
    public async Task ARealCallThatTheBudgetRefuses_GivesTheTokenBack_SoTheCallIsRefusedAgainForTheBudgetAndNotForTheToken()
    {
        // The budget is one e-mail an hour and the first call spends it: the second call is refused after it took the token, and it must not cost the organizer the preview.
        using var world = await McpReadWorld.BuildAsync(new Dictionary<string, string?>
        {
            ["Mcp:ReadPermitLimit"] = "5000",
            ["Mcp:WritePermitLimit"] = "5000",
            ["Mcp:EmailEffectsPerUserPerHour"] = "1",
        });
        var spent = new { invoiceIds = new[] { await InvoiceToRemindAsync(world) } };
        var (_, spending) = await world.CallTwoStepAsync(Actor.OrganizerA, "send_invoice_reminder", spent);
        Assert.That(McpReadWorld.IsError(spending), Is.False, spending.Body);
        var arguments = new { invoiceIds = new[] { await InvoiceToRemindAsync(world) } };
        var token = McpTwoStep.TokenOf(await world.CallAsync(Actor.OrganizerA, "send_invoice_reminder", McpTwoStep.Preview(arguments)));

        var first = await world.CallAsync(Actor.OrganizerA, "send_invoice_reminder", McpTwoStep.Real(arguments, token));
        var second = await world.CallAsync(Actor.OrganizerA, "send_invoice_reminder", McpTwoStep.Real(arguments, token));

        Assert.Multiple(() =>
        {
            Assert.That((McpReadWorld.IsError(first), McpReadWorld.TextOf(first)), Is.EqualTo((true, McpWriteGuard.EmailBudgetText)));
            Assert.That((McpReadWorld.IsError(second), McpReadWorld.TextOf(second)), Is.EqualTo((true, McpWriteGuard.EmailBudgetText)), "refused for the budget again: the token was given back");
        });
    }

    /// <summary>The invoice delivery service that does what the real one does and then fails the way a service does in the middle of a call (the e-mail is queued, the caller is not told): by an exception, or by an error answer.</summary>
    private sealed class FailsAfterTheSend(IInvoiceDeliveryService inner, bool throwIt) : IInvoiceDeliveryService
    {
        public Task<(SendInvoiceResponse? Response, string? Error, int StatusCode)> SendInvoiceAsync(Guid invoiceId, Guid organizerUserId, bool isAdmin, CancellationToken cancellationToken = default) =>
            inner.SendInvoiceAsync(invoiceId, organizerUserId, isAdmin, cancellationToken);

        public Task<(BulkSendInvoiceResponse? Response, string? Error, int StatusCode)> BulkSendInvoicesAsync(
            Guid organizerUserId, bool isAdmin, BulkSendInvoiceRequest request, CancellationToken cancellationToken = default) =>
            inner.BulkSendInvoicesAsync(organizerUserId, isAdmin, request, cancellationToken);

        public async Task<(SendInvoiceResponse? Response, string? Error, int StatusCode)> SendReminderAsync(Guid invoiceId, Guid organizerUserId, bool isAdmin, CancellationToken cancellationToken = default)
        {
            await inner.SendReminderAsync(invoiceId, organizerUserId, isAdmin, cancellationToken);
            return throwIt ? throw new InvalidOperationException("the answer was lost") : (null, "Odeslání selhalo.", 500);
        }
    }

    [TestCase(true, TestName = "AnExceptionInTheMiddleOfARealCall_KeepsTheTokenUsed_SoAReplayDoesNotRemindAgain")]
    [TestCase(false, TestName = "AnErrorAnswerOfTheServiceInTheMiddleOfARealCall_KeepsTheTokenUsed_SoAReplayDoesNotRemindAgain")]
    public async Task AFailureInTheMiddleOfARealCall_KeepsTheTokenUsed_SoAReplayDoesNotRemindAgain(bool throwIt)
    {
        // Only a call that is known to have done nothing gives the token back (a refused budget); one that failed while it ran may have sent part of the e-mails, and its replay would send them again.
        using var world = await McpReadWorld.BuildAsync(
            new Dictionary<string, string?> { ["Mcp:ReadPermitLimit"] = "5000", ["Mcp:WritePermitLimit"] = "5000", ["Mcp:EmailEffectsPerUserPerHour"] = "5000" },
            services =>
            {
                services.RemoveAll<IInvoiceDeliveryService>();
                services.AddScoped<IInvoiceDeliveryService>(sp => new FailsAfterTheSend(ActivatorUtilities.CreateInstance<InvoiceDeliveryService>(sp), throwIt));
            });
        var invoiceId = await InvoiceToRemindAsync(world);
        var arguments = new { invoiceIds = new[] { invoiceId } };
        var token = McpTwoStep.TokenOf(await world.CallAsync(Actor.OrganizerA, "send_invoice_reminder", McpTwoStep.Preview(arguments)));
        var queue = world.Host.Factory.EmailQueue;
        var before = queue.Emails.Count;

        var first = await world.CallAsync(Actor.OrganizerA, "send_invoice_reminder", McpTwoStep.Real(arguments, token));
        var replay = await world.CallAsync(Actor.OrganizerA, "send_invoice_reminder", McpTwoStep.Real(arguments, token));
        var again = await world.CallAsync(Actor.OrganizerA, "send_invoice_reminder", McpTwoStep.Real(arguments, token));

        Assert.Multiple(() =>
        {
            // An exception ends the call with an error; an error answer of the service is the failed item of a call that ran.
            Assert.That(McpReadWorld.IsError(first) || McpReadWorld.StructuredOf(first)!["failed"]!.GetValue<int>() == 1, Is.True, "the call failed after it sent: " + first.Body);
            Assert.That((McpReadWorld.IsError(replay), McpReadWorld.TextOf(replay)), Is.EqualTo((true, McpWriteGuard.PreviewUsedText)), "the token stays used");
            Assert.That((McpReadWorld.IsError(again), McpReadWorld.TextOf(again)), Is.EqualTo((true, McpWriteGuard.PreviewUsedText)));
            Assert.That(queue.Emails.Count, Is.EqualTo(before + 1), "the e-mail went out once, the replays sent nothing");
        });
    }

    [Test]
    public async Task SendInvoices_DoesNotSendAnInvoiceThatWasSent_AndAReplayOfItsPreviewSendsNothing()
    {
        var invoiceId = await Fresh().IdAsync("invoice!");
        var arguments = new { invoiceIds = new[] { invoiceId } };
        var token = McpTwoStep.TokenOf(await _world.CallAsync(Actor.OrganizerA, "send_invoices", McpTwoStep.Preview(arguments)));
        var first = await _world.CallAsync(Actor.OrganizerA, "send_invoices", McpTwoStep.Real(arguments, token));
        Assert.That(McpReadWorld.IsError(first), Is.False, first.Body);
        var sentAt = await _world.WithDbAsync(db => db.Invoices.AsNoTracking().Where(i => i.Id == invoiceId).Select(i => i.SentAt).SingleAsync());
        var queued = Queue.Emails.Count;

        var replay = await _world.CallAsync(Actor.OrganizerA, "send_invoices", McpTwoStep.Real(arguments, token));
        var preview = await _world.CallAsync(Actor.OrganizerA, "send_invoices", McpTwoStep.Preview(arguments));

        Assert.Multiple(async () =>
        {
            Assert.That(McpReadWorld.IsError(replay), Is.True, "the token of the first call does not send it again: " + replay.Body);
            Assert.That(McpReadWorld.StructuredOf(preview)!["wouldApply"]!.GetValue<int>(), Is.Zero, "a sent invoice is not in what the preview would send");
            Assert.That(Queue.Emails.Count, Is.EqualTo(queued), "nothing was queued");
            Assert.That(await _world.WithDbAsync(db => db.Invoices.AsNoTracking().Where(i => i.Id == invoiceId).Select(i => i.SentAt).SingleAsync()), Is.EqualTo(sentAt));
        });
    }
}
