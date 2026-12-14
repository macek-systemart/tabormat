using System.Net;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Tabormat.Api.IntegrationTests.Authz;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Api.Mcp;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests.Mcp;

/// <summary>
/// Where a parent is told a reason because an assistant decided something (D-120, third correction round), the assistant chooses one of a short list and the server puts in the sentence
/// (<see cref="McpFixedTexts"/>). For every value of every choice: the mail to the parent and the page the parent reads hold that sentence, the call with a sentence of the assistant's own is
/// refused and changes nothing, and a call without a reason leaves the parent no text of the assistant at all.
/// </summary>
[TestFixture]
public class McpFixedTextsTests
{
    private const string Own = "Karel Svoboda z Lipové 12 má lepší výsledky";

    private static readonly JsonSerializerOptions Readable = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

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

    private RecordingEmailQueue Queue => _world.Host.Factory.EmailQueue;

    private string ParentEmail => _world.SessionOf(Actor.ParentA).Email;

    /// <summary>Everything the e-mails to the parent since <paramref name="before"/> say, with the characters of the language and the entities of the HTML decoded.</summary>
    private string MailToTheParentSince(int before) =>
        WebUtility.HtmlDecode(string.Join("\n", Queue.Emails.Skip(before).Where(e => string.Equals(e.To, ParentEmail, StringComparison.OrdinalIgnoreCase)).Select(e => JsonSerializer.Serialize(e, Readable))));

    /// <summary>What the parent reads at the route, with the characters of the language as they are.</summary>
    private async Task<string> ParentReadsAsync(string route)
    {
        var response = await _world.SessionOf(Actor.ParentA).Client.GetAsync(route);
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), route);
        return JsonNode.Parse(await response.Content.ReadAsStringAsync())!.ToJsonString(Readable);
    }

    private static IEnumerable<TestCaseData> Values<T>(string what) where T : struct, Enum =>
        Enum.GetValues<T>().Select(value => new TestCaseData(value).SetName($"{what}_{value}_reaches_the_parent_as_its_fixed_sentence"));

    public static IEnumerable<TestCaseData> RejectionReasons() => Values<McpRejectionReason>("A_rejection_reason");

    public static IEnumerable<TestCaseData> CompletionRequests() => Values<McpCompletionRequest>("A_completion_request");

    public static IEnumerable<TestCaseData> DocumentReasons() => Values<McpDocumentRejectionReason>("A_document_reason");

    public static IEnumerable<TestCaseData> CancelReasons() => Values<McpInvoiceCancelReason>("A_cancel_reason");

    public static IEnumerable<TestCaseData> RefundReasons() => Values<McpRefundReason>("A_refund_reason");

    private async Task SetInvoiceStatusAsync(Guid invoiceId, InvoiceStatus status) =>
        await _world.WithDbAsync(async db =>
        {
            (await db.Invoices.SingleAsync(i => i.Id == invoiceId)).Status = status;
            return await db.SaveChangesAsync();
        });

    // ===== the status of an application =====

    [TestCaseSource(nameof(RejectionReasons))]
    public async Task ARejectionReason_OfOneApplication_IsTheFixedSentence_InTheMailAndAtTheApplication(McpRejectionReason reason)
    {
        var applicationId = await Fresh().IdAsync("application!");
        var before = Queue.Emails.Count;

        var reply = await _world.CallAsync(Actor.OrganizerA, "update_application_status", new { applicationId, newStatus = "Rejected", rejectionReason = reason.ToString() });

        Assert.That(McpReadWorld.IsError(reply), Is.False, reply.Body);
        var sentence = McpFixedTexts.Of(reason)!;
        Assert.That(MailToTheParentSince(before), Does.Contain(sentence), "the mail to the parent");
        Assert.That(await ParentReadsAsync($"/api/applications/{applicationId}"), Does.Contain(sentence), "the application of the parent");
    }

    [TestCaseSource(nameof(CompletionRequests))]
    public async Task ACompletionRequest_OfOneApplication_IsTheFixedSentence_InTheMailAndAtTheApplication(McpCompletionRequest request)
    {
        var applicationId = await Fresh().IdAsync("application!");
        var before = Queue.Emails.Count;

        var reply = await _world.CallAsync(Actor.OrganizerA, "update_application_status", new { applicationId, newStatus = "PendingCompletion", completionRequest = request.ToString() });

        Assert.That(McpReadWorld.IsError(reply), Is.False, reply.Body);
        var sentence = McpFixedTexts.Of(request)!;
        Assert.That(MailToTheParentSince(before), Does.Contain(sentence), "the mail to the parent");
        Assert.That(await ParentReadsAsync($"/api/applications/{applicationId}"), Does.Contain(sentence), "the application of the parent");
    }

    [Test]
    public async Task ABulkChange_GivesTheParentsTheFixedSentences_TheSameAsTheChangeOfOneApplication()
    {
        var first = await Fresh().IdAsync("application!");
        var second = await Fresh().IdAsync("application!");
        var before = Queue.Emails.Count;

        var (_, real) = await _world.CallTwoStepAsync(Actor.OrganizerA, "bulk_update_application_status",
            new { campId = _world.CampId, applicationIds = new[] { first, second }, newStatus = "Rejected", rejectionReason = nameof(McpRejectionReason.AgeOutOfRange) });

        Assert.That(McpReadWorld.IsError(real), Is.False, real.Body);
        var sentence = McpFixedTexts.Of(McpRejectionReason.AgeOutOfRange)!;
        Assert.That(MailToTheParentSince(before), Does.Contain(sentence), "the mail to the parent");
        Assert.That(await ParentReadsAsync($"/api/applications/{first}"), Does.Contain(sentence));
        Assert.That(await ParentReadsAsync($"/api/applications/{second}"), Does.Contain(sentence));
    }

    [TestCase("rejectionReason", "Rejected")]
    [TestCase("completionRequest", "PendingCompletion")]
    public async Task ASentenceOfTheAssistant_InPlaceOfAChoice_IsRefused_AndTheApplicationIsLeftAsItWas(string argument, string newStatus)
    {
        var applicationId = await Fresh().IdAsync("application!");
        var before = Queue.Emails.Count;
        var arguments = new JsonObject { ["applicationId"] = applicationId.ToString(), ["newStatus"] = newStatus, [argument] = Own };

        var reply = await _world.CallAsync(Actor.OrganizerA, "update_application_status", arguments);

        Assert.That(McpReadWorld.IsError(reply), Is.True, reply.Body);
        Assert.That(await _world.WithDbAsync(db => db.Applications.AsNoTracking().Where(a => a.Id == applicationId).Select(a => a.Status).SingleAsync()), Is.EqualTo(ApplicationStatus.New));
        Assert.That(Queue.Emails.Skip(before).Where(e => e.To == ParentEmail), Is.Empty, "nothing was mailed to the parent");
    }

    [Test]
    public async Task ARejection_WithoutAReason_IsRefused_AndTheApplicationIsLeftAsItWas()
    {
        var applicationId = await Fresh().IdAsync("application!");

        var reply = await _world.CallAsync(Actor.OrganizerA, "update_application_status", new { applicationId, newStatus = "Rejected" });

        Assert.That(McpReadWorld.IsError(reply), Is.True, "a rejection says why, by a choice: " + reply.Body);
        Assert.That(await _world.WithDbAsync(db => db.Applications.AsNoTracking().Where(a => a.Id == applicationId).Select(a => a.Status).SingleAsync()), Is.EqualTo(ApplicationStatus.New));
    }

    // ===== a document of an application =====

    [TestCaseSource(nameof(DocumentReasons))]
    public async Task ADocumentReason_IsTheFixedSentence_InTheMailAndAtTheDocuments(McpDocumentRejectionReason reason)
    {
        var scenario = Fresh();
        var applicationId = await scenario.IdAsync("application!");
        var documentId = await scenario.IdAsync("document!");
        var before = Queue.Emails.Count;

        var reply = await _world.CallAsync(Actor.OrganizerA, "review_application_document", new { applicationId, documentId, status = "Rejected", reason = reason.ToString() });

        Assert.That(McpReadWorld.IsError(reply), Is.False, reply.Body);
        var sentence = McpFixedTexts.Of(reason)!;
        Assert.That(MailToTheParentSince(before), Does.Contain(sentence), "the mail to the parent");
        Assert.That(await ParentReadsAsync($"/api/applications/{applicationId}/documents"), Does.Contain(sentence), "the documents of the application of the parent");
    }

    [Test]
    public async Task ADocumentRejected_WithASentenceOfTheAssistant_OrWithoutAReason_IsRefused_AndTheDocumentIsLeftAsItWas()
    {
        var scenario = Fresh();
        var applicationId = await scenario.IdAsync("application!");
        var documentId = await scenario.IdAsync("document!");
        var before = Queue.Emails.Count;

        var own = await _world.CallAsync(Actor.OrganizerA, "review_application_document", new JsonObject
        {
            ["applicationId"] = applicationId.ToString(), ["documentId"] = documentId.ToString(), ["status"] = "Rejected", ["reason"] = Own,
        });
        var none = await _world.CallAsync(Actor.OrganizerA, "review_application_document", new { applicationId, documentId, status = "Rejected" });

        Assert.That(McpReadWorld.IsError(own), Is.True, own.Body);
        Assert.That(McpReadWorld.IsError(none), Is.True, "the reason of a rejection of a document is required: " + none.Body);
        Assert.That(await _world.WithDbAsync(db => db.ApplicationDocuments.AsNoTracking().Where(d => d.Id == documentId).Select(d => d.Status).SingleAsync()), Is.Not.EqualTo(ApplicationDocumentStatus.Rejected));
        Assert.That(Queue.Emails.Skip(before).Where(e => e.To == ParentEmail), Is.Empty, "nothing was mailed to the parent");
    }

    // ===== an invoice =====

    [TestCaseSource(nameof(CancelReasons))]
    public async Task ACancelReason_IsTheFixedSentence_InTheMailAndAtTheInvoice(McpInvoiceCancelReason reason)
    {
        var invoiceId = await Fresh().IdAsync("invoice!");
        await SetInvoiceStatusAsync(invoiceId, InvoiceStatus.Sent);
        var before = Queue.Emails.Count;

        var reply = await _world.CallAsync(Actor.OrganizerA, "cancel_invoice", new { invoiceId, cancelReason = reason.ToString() });

        Assert.That(McpReadWorld.IsError(reply), Is.False, reply.Body);
        var sentence = McpFixedTexts.Of(reason)!;
        Assert.That(MailToTheParentSince(before), Does.Contain(sentence), "the mail to the parent");
        Assert.That(await ParentReadsAsync($"/api/invoices/{invoiceId}"), Does.Contain(sentence), "the invoice of the parent");
    }

    [TestCaseSource(nameof(RefundReasons))]
    public async Task ARefundReason_IsTheFixedSentence_InTheMailAndAtTheInvoice(McpRefundReason reason)
    {
        var invoiceId = await Fresh().IdAsync("invoice!");
        await CampFlow.EnsureAsync(await _world.Scenario.OrganizerA.RecordPaymentAsync(invoiceId, 100m), HttpStatusCode.Created, "record a payment to refund");
        var before = Queue.Emails.Count;

        var reply = await _world.CallAsync(Actor.OrganizerA, "refund_invoice_payment", new { invoiceId, refundReason = reason.ToString() });

        Assert.That(McpReadWorld.IsError(reply), Is.False, reply.Body);
        var sentence = McpFixedTexts.Of(reason)!;
        Assert.That(MailToTheParentSince(before), Does.Contain(sentence), "the mail to the parent");
        Assert.That(await ParentReadsAsync($"/api/invoices/{invoiceId}"), Does.Contain(sentence), "the invoice of the parent");
    }

    [Test]
    public async Task ASentenceOfTheAssistant_InPlaceOfTheReasonOfAnInvoice_IsRefused_AndTheInvoiceIsLeftAsItWas()
    {
        var invoiceId = await Fresh().IdAsync("invoice!");
        await SetInvoiceStatusAsync(invoiceId, InvoiceStatus.Sent);
        var before = Queue.Emails.Count;

        var cancel = await _world.CallAsync(Actor.OrganizerA, "cancel_invoice", new JsonObject { ["invoiceId"] = invoiceId.ToString(), ["cancelReason"] = Own });
        var refund = await _world.CallAsync(Actor.OrganizerA, "refund_invoice_payment", new JsonObject { ["invoiceId"] = invoiceId.ToString(), ["refundReason"] = Own });

        Assert.That(McpReadWorld.IsError(cancel), Is.True, cancel.Body);
        Assert.That(McpReadWorld.IsError(refund), Is.True, refund.Body);
        Assert.That(await _world.WithDbAsync(db => db.Invoices.AsNoTracking().Where(i => i.Id == invoiceId).Select(i => i.Status).SingleAsync()), Is.EqualTo(InvoiceStatus.Sent));
        Assert.That(Queue.Emails.Skip(before).Where(e => e.To == ParentEmail), Is.Empty, "nothing was mailed to the parent");
    }

    // ===== the sentences themselves =====

    [Test]
    public void EveryChoice_HasASentenceOfItsOwn_AndNoSentenceNamesAPerson()
    {
        var sentences = new List<(string Choice, string? Sentence)>();
        sentences.AddRange(Enum.GetValues<McpRejectionReason>().Select(v => ($"rejection {v}", McpFixedTexts.Of(v))));
        sentences.AddRange(Enum.GetValues<McpCompletionRequest>().Select(v => ($"completion {v}", McpFixedTexts.Of(v))));
        sentences.AddRange(Enum.GetValues<McpDocumentRejectionReason>().Select(v => ($"document {v}", McpFixedTexts.Of(v))));
        sentences.AddRange(Enum.GetValues<McpInvoiceCancelReason>().Select(v => ($"cancel {v}", McpFixedTexts.Of(v))));
        sentences.AddRange(Enum.GetValues<McpRefundReason>().Select(v => ($"refund {v}", McpFixedTexts.Of(v))));

        Assert.Multiple(() =>
        {
            foreach (var (choice, sentence) in sentences)
            {
                Assert.That(sentence, Is.Not.Null.And.Not.Empty, choice);
                Assert.That(sentence, Does.EndWith("."), $"{choice}: a sentence");
                Assert.That(sentence, Does.Not.Match(@"\d|@|://"), $"{choice}: a fixed sentence holds no number, address or link");
            }
        });
    }
}
