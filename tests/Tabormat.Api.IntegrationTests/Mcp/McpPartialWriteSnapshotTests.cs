using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Tabormat.Api.IntegrationTests.Authz;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Application.Models;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Data;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests.Mcp;

/// <summary>
/// An update through MCP is partial (D-120): a call that sends one thing changes one column of the row and no other, and a field the call leaves out is never wiped. The unit tests
/// hold the builders of the requests to it; here the whole path (the read of the stored state, the request, the real service, the database) is compared column by column before and
/// after, for the update tools whose services replace a whole object. Every row is filled in first, so a column that is wiped or reset shows as a difference.
/// </summary>
[TestFixture]
public class McpPartialWriteSnapshotTests
{
    private McpReadWorld _world = null!;

    [OneTimeSetUp]
    public async Task SetUp() => _world = await McpReadWorld.BuildAsync(new Dictionary<string, string?>
    {
        ["Mcp:ReadPermitLimit"] = "1000",
        ["Mcp:WritePermitLimit"] = "1000",
    });

    [OneTimeTearDown]
    public void TearDown() => _world.Dispose();

    private AuthzContext Fresh() => new(_world.Scenario);

    /// <summary>Every column of the row (the keys and the shadow columns too) as text, so two states can be compared whatever the type.</summary>
    private Task<Dictionary<string, string?>> ColumnsAsync<T>(Guid id) where T : class =>
        _world.WithDbAsync(async db =>
        {
            var entity = await db.Set<T>().AsNoTracking().SingleAsync(e => EF.Property<Guid>(e, "Id") == id);
            return db.Entry(entity).Properties.ToDictionary(p => p.Metadata.Name, p => p.CurrentValue?.ToString());
        });

    private static string[] Changed(Dictionary<string, string?> before, Dictionary<string, string?> after, params string[] ignore) =>
        [.. before.Keys.Where(k => !ignore.Contains(k) && before[k] != after[k]).Order(StringComparer.Ordinal)];

    // ===== update_camp_required_document =====

    [Test]
    public async Task UpdateRequiredDocument_WithOneField_ChangesThatColumnOnly()
    {
        var context = Fresh();
        var campId = await context.IdAsync("camp!");
        var documentId = await context.IdAsync("requiredDocument!");
        await _world.WithDbAsync(async db =>
        {
            var document = await db.CampRequiredDocuments.SingleAsync(d => d.Id == documentId);
            document.Description = "Popis dokladu";
            document.SubmissionRequired = true;
            return await db.SaveChangesAsync();
        });
        var before = await ColumnsAsync<CampRequiredDocument>(documentId);

        var reply = await _world.CallAsync(Actor.OrganizerA, "update_camp_required_document", new { campId, documentId, submissionRequired = false });

        Assert.That(McpReadWorld.IsError(reply), Is.False, reply.Body);
        Assert.That(Changed(before, await ColumnsAsync<CampRequiredDocument>(documentId), "UpdatedAt"), Is.EqualTo(new[] { "SubmissionRequired" }));
    }

    [Test]
    public async Task UpdateRequiredDocument_ClearDescription_EmptiesTheDescriptionOnly()
    {
        var context = Fresh();
        var campId = await context.IdAsync("camp!");
        var documentId = await context.IdAsync("requiredDocument!");
        await _world.WithDbAsync(async db =>
        {
            (await db.CampRequiredDocuments.SingleAsync(d => d.Id == documentId)).Description = "Popis dokladu";
            return await db.SaveChangesAsync();
        });
        var before = await ColumnsAsync<CampRequiredDocument>(documentId);

        var reply = await _world.CallAsync(Actor.OrganizerA, "update_camp_required_document", new { campId, documentId, clearDescription = true });

        Assert.That(McpReadWorld.IsError(reply), Is.False, reply.Body);
        Assert.That(Changed(before, await ColumnsAsync<CampRequiredDocument>(documentId), "UpdatedAt"), Is.EqualTo(new[] { "Description" }));
    }

    // ===== what the fifth round took away (D-121): a value of a free range is not written through a tool =====

    [TestCase("update_camp", "capacity")]
    [TestCase("update_invoice_numbering", "nextNumber")]
    public async Task AToolThatWroteANumberOrADateOfAnEventOrOfItsInvoices_IsNotThere_AndACallOfItChangesNothing(string tool, string argument)
    {
        // The probes P2 (the price and the capacity of an event, shown by its public page) and the numbering of the invoices (shown in the invoice and the mail of every family).
        var campId = await Fresh().IdAsync("camp!");
        var before = await ColumnsAsync<Camp>(campId);

        var reply = await _world.CallAsync(Actor.OrganizerA, tool, new Dictionary<string, object> { ["campId"] = campId, [argument] = 777 });

        Assert.That(McpReadWorld.IsError(reply), Is.True);
        Assert.That(McpReadWorld.TextOf(reply), Does.StartWith("Unknown tool"));
        Assert.That(Changed(before, await ColumnsAsync<Camp>(campId)), Is.Empty);
    }

    [Test]
    public async Task TheLimitsAndThePositionOfAQuestion_AreNotWrittenThroughTheTool_WhatEverAnOldClientSends()
    {
        // The probe P4: limits.maxLength, limits.minDate and sortOrder of a question stand in the form and in the error messages of every parent.
        var context = Fresh();
        var campId = await context.IdAsync("camp!");
        var fieldId = await context.IdAsync("customField!");
        await _world.WithDbAsync(async db =>
        {
            var field = await db.CustomFields.SingleAsync(f => f.Id == fieldId);
            field.SortOrder = 4;
            field.ValidationMinLength = 2;
            field.ValidationMaxLength = 50;
            return await db.SaveChangesAsync();
        });
        var before = await ColumnsAsync<CustomField>(fieldId);

        await _world.CallAsync(Actor.OrganizerA, "update_camp_custom_field",
            new { campId, fieldId, isRequired = true, sortOrder = 99, limits = new { minLength = 3, maxLength = 7, minValue = 1, maxValue = 5000000, minDate = "2031-02-03", maxDate = "2031-02-04", maxSelectCount = 9, maxFileSizeMB = 77 } });

        var changed = Changed(before, await ColumnsAsync<CustomField>(fieldId), "UpdatedAt");
        Assert.That(changed.Except(["IsRequired"]), Is.Empty, "nothing but the flag the tool still takes: " + string.Join(", ", changed));
    }

    [Test]
    public async Task GenerateInvoices_IssuesTodayAndFallsDue14DaysLater_WhateverDatesAnOldClientSends()
    {
        // The probe R4: the issue date and the due date of an invoice are printed in its PDF and in the e-mail to the family.
        var applicationId = await Fresh().IdAsync("approvedApplication!");

        var (_, real) = await _world.CallTwoStepAsync(Actor.OrganizerA, "generate_invoices",
            new { campId = _world.CampId, applicationIds = new[] { applicationId }, issueDate = "2031-02-03", dueDate = "2031-02-04" });

        Assert.That(McpReadWorld.IsError(real), Is.False, real.Body);
        var invoice = await _world.WithDbAsync(db => db.Invoices.AsNoTracking().SingleAsync(i => i.ApplicationId == applicationId));
        Assert.Multiple(() =>
        {
            Assert.That(invoice.IssuedAt!.Value.Year, Is.Not.EqualTo(2031));
            Assert.That(invoice.DueDate.Date, Is.EqualTo(invoice.IssuedAt!.Value.Date.AddDays(14)));
        });
    }

    [Test]
    public async Task RecordInvoicePayment_RecordsThePaymentAsReceivedNow_WhateverDayAnOldClientSends()
    {
        // The probe R4: the day of a payment is read by the family on the invoice and in the confirmation.
        var invoiceId = await Fresh().IdAsync("invoice!");

        var reply = await _world.CallAsync(Actor.OrganizerA, "record_invoice_payment", new { invoiceId, amount = 100m, paidAt = "2031-02-03" });

        Assert.That(McpReadWorld.IsError(reply), Is.False, reply.Body);
        var paidAt = await _world.WithDbAsync(db => db.Payments.AsNoTracking().Where(p => p.InvoiceId == invoiceId).Select(p => p.PaidAt).SingleAsync());
        Assert.That(paidAt!.Value.Year, Is.Not.EqualTo(2031));
    }

    // ===== what the sixth round took away (D-122): the amount of a payment is a value of a free range, a bound by the debt leaves the choice =====

    /// <summary>The e-mail of a template the queue got for the parent since <paramref name="before"/>: the outbox is published by a background service, so the call waits for it.</summary>
    private async Task<EmailMessage> MailToParentAsync(string template, int before)
    {
        var parent = _world.SessionOf(Actor.ParentA).Email;
        for (var i = 0; i < 50; i++)
        {
            var mail = _world.Host.Factory.EmailQueue.Emails.Skip(before).FirstOrDefault(m => m.TemplateCode == template && string.Equals(m.To, parent, StringComparison.OrdinalIgnoreCase));
            if (mail is not null)
            {
                return mail;
            }

            await Task.Delay(100);
        }

        throw new AssertionException($"no e-mail {template} to the parent in five seconds");
    }

    [Test]
    public async Task RecordInvoicePayment_RecordsWhatIsStillDue_WhateverAmountAnOldClientSends_AndTheFamilyReadsNoOtherAmount()
    {
        // The probe of the review of the fifth round (finding 1): "at most what is due" leaves the choice of the amount, and the family reads it in the confirmation and on the invoice.
        var invoiceId = await Fresh().IdAsync("invoice!");
        var due = await _world.WithDbAsync(db => db.Invoices.AsNoTracking().Where(i => i.Id == invoiceId).Select(i => i.Amount - i.PaidAmount).SingleAsync());
        var queued = _world.Host.Factory.EmailQueue.Emails.Count;

        var reply = await _world.CallAsync(Actor.OrganizerA, "record_invoice_payment", new { invoiceId, amount = 77.41m });

        Assert.That(McpReadWorld.IsError(reply), Is.False, reply.Body);
        var payment = await _world.WithDbAsync(db => db.Payments.AsNoTracking().SingleAsync(p => p.InvoiceId == invoiceId));
        var detail = await _world.SessionOf(Actor.ParentA).Client.GetFromJsonAsync<InvoiceDetailResponse>($"/api/invoices/{invoiceId}");
        var confirmation = await MailToParentAsync("payment_confirmed", queued);
        Assert.Multiple(() =>
        {
            Assert.That(due, Is.GreaterThan(77.41m), "the invoice of the scene is above the amount the old client sends, so the two can be told apart");
            Assert.That(payment.Amount, Is.EqualTo(due), "the whole of what was due is written, not the amount of the old client");
            Assert.That((detail!.PaidAmount, detail.AmountDue, detail.Status), Is.EqualTo((due, 0m, InvoiceStatus.Paid)), "what the parent reads on the invoice");
            Assert.That(confirmation.Body, Does.Contain(CzechFormat.Amount(due)).And.Not.Contain("77,41"), "what the parent reads in the confirmation");
        });
    }

    [Test]
    public async Task RecordInvoicePayment_TwoCallsAtOnceOnOneInvoice_RecordTheDebtOnce()
    {
        // D-122: the amount is read from the invoice inside the transaction and the invoice carries a concurrency token (xmin), so of two calls that overlap the second ends with an error (409 through REST) and
        // of two that do not, the second finds the invoice paid. Whichever happens in a round, one payment and one winner is the rule; a few rounds, each on an invoice of its own, make an overlap likely.
        var losers = new List<string>();
        for (var round = 1; round <= 6; round++)
        {
            var invoiceId = await Fresh().IdAsync("invoice!");
            var replies = await Task.WhenAll(
                _world.CallAsync(Actor.OrganizerA, "record_invoice_payment", new { invoiceId }),
                _world.CallAsync(Actor.OrganizerA, "record_invoice_payment", new { invoiceId }));

            var payments = await _world.WithDbAsync(db => db.Payments.AsNoTracking().Where(p => p.InvoiceId == invoiceId).ToListAsync());
            var invoice = await _world.WithDbAsync(db => db.Invoices.AsNoTracking().SingleAsync(i => i.Id == invoiceId));
            losers.AddRange(replies.Where(McpReadWorld.IsError).Select(McpReadWorld.TextOf));
            Assert.Multiple(() =>
            {
                Assert.That(replies.Count(r => !McpReadWorld.IsError(r)), Is.EqualTo(1), $"round {round}: one call wins and the other is refused: " + string.Join(" | ", replies.Select(r => r.Body)));
                Assert.That(payments, Has.Count.EqualTo(1), $"round {round}: one payment is written");
                Assert.That((invoice.Status, invoice.PaidAmount), Is.EqualTo((InvoiceStatus.Paid, invoice.Amount)), $"round {round}: the whole debt is paid");
                Assert.That(payments.Select(p => p.Amount), Is.EqualTo(new[] { invoice.Amount }), $"round {round}: the payment is the whole debt, once");
            });
        }

        TestContext.Out.WriteLine("THE REFUSED CALL OF EACH ROUND\n" + string.Join("\n", losers));
    }

    [Test]
    public async Task RecordInvoicePayment_AfterAPartPaidInTheApp_WritesTheRest_AndTheRefundReturnsThatPaymentWhole_WhateverAmountAnOldClientSends()
    {
        var invoiceId = await Fresh().IdAsync("invoice!");
        await CampFlow.EnsureAsync(await _world.Scenario.OrganizerA.RecordPaymentAsync(invoiceId, 100m), System.Net.HttpStatusCode.Created, "a part of the sum paid in the app");

        var recorded = await _world.CallAsync(Actor.OrganizerA, "record_invoice_payment", new { invoiceId, amount = 5m });

        Assert.That(McpReadWorld.IsError(recorded), Is.False, recorded.Body);
        var invoice = await _world.WithDbAsync(db => db.Invoices.AsNoTracking().SingleAsync(i => i.Id == invoiceId));
        var paymentId = Guid.Parse(McpReadWorld.StructuredOf(recorded)!["paymentId"]!.GetValue<string>());
        var rest = invoice.Amount - 100m;
        Assert.That((invoice.Status, invoice.PaidAmount, McpReadWorld.StructuredOf(recorded)!["amount"]!.GetValue<decimal>()), Is.EqualTo((InvoiceStatus.Paid, invoice.Amount, rest)), "the rest of the sum, not the 5 of the old client");

        var refunded = await _world.CallAsync(Actor.OrganizerA, "refund_invoice_payment", new { invoiceId, paymentId, refundReason = "Other", amount = 5m });

        Assert.That(McpReadWorld.IsError(refunded), Is.False, refunded.Body);
        var after = await _world.WithDbAsync(db => db.Invoices.AsNoTracking().SingleAsync(i => i.Id == invoiceId));
        Assert.Multiple(() =>
        {
            Assert.That(McpReadWorld.StructuredOf(refunded)!["amount"]!.GetValue<decimal>(), Is.EqualTo(rest), "the whole payment is returned, whatever the old client sends");
            Assert.That(after.PaidAmount, Is.EqualTo(100m), "only the payment of the tool went back; the part paid in the app stays");
        });
    }
}
