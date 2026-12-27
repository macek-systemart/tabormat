using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Tabormat.Api.IntegrationTests.Authz;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests.Mcp;

/// <summary>
/// The register of the write tools (D-120): what each one is called with and what its answer holds. A write call is made once per actor, against a target made for that call
/// (<see cref="McpToolCase.FreshArguments"/>, always a thing of tenant A: the stranger who calls it is refused, the owner is served). <see cref="McpToolCase.Arguments"/> only shows
/// the shape of a call (every parameter the tool takes), which the register tests read; it is never sent. The bulk tools are called with their default, <c>dryRun</c> true, so the
/// sweep changes nothing through them: the real runs are the subject of the tests of the bulk actions.
/// </summary>
public static class McpWriteCases
{
    private static string Day(int days) => DateTime.UtcNow.Date.AddDays(days).ToString("yyyy-MM-dd");

    private static string Unique(string prefix) => $"{prefix} {Guid.NewGuid():N}"[..Math.Min(prefix.Length + 9, 60)];

    private static Task<string> TextAsync(AuthzContext c, string token) => c.ValueAsync(token);

    private static Action<McpReadWorld, Actor, JsonNode> Has(params string[] properties) =>
        (_, _, node) =>
        {
            foreach (var property in properties)
            {
                Assert.That(node[property], Is.Not.Null, $"{property} in {node.ToJsonString()}");
            }
        };

    private static Action<McpReadWorld, Actor, JsonNode> Shows<T>(string property, T expected) =>
        (_, _, node) => Assert.That(node[property]!.GetValue<T>(), Is.EqualTo(expected), $"{property} in {node.ToJsonString()}");

    private static async Task<Guid> AttachmentOfAsync(McpReadWorld w, Guid emailId) =>
        await w.WithDbAsync(db => db.InboundEmailAttachments.Where(a => a.InboundEmailId == emailId).Select(a => a.Id).SingleAsync());

    private static McpToolCase Write(string tool, Func<McpReadWorld, object> shape, Func<McpReadWorld, AuthzContext, Actor, Task<object>> fresh,
        Action<McpReadWorld, Actor, JsonNode> check, Refusal refusal = Refusal.Nobody, string? skipSweepBecause = null) =>
        new(tool, (w, _) => shape(w), (_, _) => string.Empty, refusal, check, Writes: true, FreshArguments: (w, actor) => fresh(w, new AuthzContext(w.Scenario), actor), SkipSweepBecause: skipSweepBecause);

    private static bool IsParent(Actor actor) => actor is Actor.ParentA or Actor.ParentB;

    /// <summary>One entry per write tool; the key is the name of the tool.</summary>
    public static IReadOnlyList<McpToolCase> All { get; } =
    [
        // ---- events and what belongs to them ------------------------------------------------------------------------------------------------------------------------
        Write("delete_camp", w => new { campId = w.CampId },
            async (_, c, _) => new { campId = await c.IdAsync("camp!") }, Has("message"), Refusal.OrganizerStrangers),
        Write("set_camp_registration_open", w => new { campId = w.CampId, open = true },
            async (_, c, _) => new { campId = await c.IdAsync("camp!"), open = true }, Shows("isRegistrationOpen", true), Refusal.OrganizerStrangers),
        Write("update_camp_custom_field", w => new { campId = w.CampId, fieldId = w.OrdinaryFieldId, clearDescription = false, isRequired = false, isSensitive = false },
            async (_, c, _) => new { campId = await c.IdAsync("camp!"), fieldId = await c.IdAsync("customField!"), isRequired = false }, Has("id", "label"), Refusal.OrganizerStrangers),
        Write("delete_camp_custom_field", w => new { campId = w.CampId, fieldId = w.OrdinaryFieldId },
            async (_, c, _) => new { campId = await c.IdAsync("camp!"), fieldId = await c.IdAsync("customField!") }, Has("message"), Refusal.OrganizerStrangers),
        Write("update_camp_required_document", w => new { campId = w.CampId, documentId = w.RequiredDocumentId, clearDescription = false, documentType = "Jine", submissionRequired = false, allowedFileTypes = new[] { ".pdf" } },
            async (_, c, _) => new { campId = await c.IdAsync("camp!"), documentId = await c.IdAsync("requiredDocument!"), submissionRequired = true }, Has("id", "name"), Refusal.OrganizerStrangers),
        Write("delete_camp_required_document", w => new { campId = w.CampId, documentId = w.RequiredDocumentId },
            async (_, c, _) => new { campId = await c.IdAsync("camp!"), documentId = await c.IdAsync("requiredDocument!") }, Has("message"), Refusal.OrganizerStrangers),
        Write("delete_camp_email_template", w => new { campId = w.CampId, templateCode = w.TemplateCode },
            async (_, c, _) => new { campId = await c.IdAsync("camp!"), templateCode = await TextAsync(c, "templateCode!") }, Has("message"), Refusal.OrganizerStrangers),

        Write("draft_application_conversation_reply", w => new { applicationId = w.MarkedApplicationId, lastSequence = 1, body = "b" },
            async (w, c, _) =>
            {
                var applicationId = await c.IdAsync("approvedApplication!");
                var message = await w.SendParentMessageAsync(applicationId, McpReadWorld.ConversationMarker);
                return new { applicationId, lastSequence = message.Sequence, body = McpReadWorld.ConversationDraftMarker };
            }, Has("message"), Refusal.OrganizerStrangers),

        // ---- the mailbox --------------------------------------------------------------------------------------------------------------------------------------------
        Write("assign_inbox_message", w => new { emailId = w.MarkedMailId, applicationId = w.MarkedApplicationId, campId = w.CampId },
            async (w, c, _) => new { emailId = await c.IdAsync("inboxEmail!"), applicationId = w.ApplicationId }, Has("id"), Refusal.OrganizerStrangers),
        Write("set_inbox_message_state", w => new { emailId = w.MarkedMailId, isRead = true, isArchived = false },
            async (_, c, _) => new { emailId = await c.IdAsync("inboxEmail!"), isRead = true }, Shows("isRead", true), Refusal.OrganizerStrangers),
        Write("bulk_set_inbox_message_state", w => new { emailIds = new[] { w.MarkedMailId }, action = "Read", dryRun = true, previewToken = "shape" },
            async (_, c, _) => new { emailIds = new[] { await c.IdAsync("inboxEmail!") }, action = "Read" }, Has("dryRun", "items"), Refusal.OrganizerStrangersAsMissingItems),
        Write("bulk_delete_inbox_messages", w => new { emailIds = new[] { w.MarkedMailId }, dryRun = true, previewToken = "shape" },
            async (_, c, _) => new { emailIds = new[] { await c.IdAsync("inboxEmail!") } }, Has("dryRun", "items"), Refusal.OrganizerStrangersAsMissingItems),
        Write("mark_all_inbox_messages_read", w => new { campId = w.CampId, applicationId = w.MarkedApplicationId, unassigned = false, archived = false, search = "s" },
            (_, _, _) => Task.FromResult<object>(new { }), Has("affected")),
        Write("delete_inbox_message", w => new { emailId = w.MarkedMailId },
            async (_, c, _) => new { emailId = await c.IdAsync("inboxEmail!") }, Has("message"), Refusal.OrganizerStrangers),
        Write("save_inbox_attachment_as_document", w => new { emailId = w.MarkedMailId, attachmentId = w.InboxAttachmentId, applicationId = w.MarkedApplicationId, requiredDocumentId = w.RequiredDocumentId },
            async (w, c, _) =>
            {
                var emailId = await c.IdAsync("inboxEmail!");
                var applicationId = await c.IdAsync("application!");
                await w.MakeMailFromTheGuardianAsync(emailId, applicationId);
                return new { emailId, attachmentId = await AttachmentOfAsync(w, emailId), applicationId, requiredDocumentId = w.RequiredDocumentId };
            }, Has("documentId", "status"), Refusal.OrganizerStrangers),
        Write("save_inbox_attachment_as_file", w => new { emailId = w.MarkedMailId, attachmentId = w.InboxAttachmentId, applicationId = w.MarkedApplicationId, note = "n" },
            async (w, c, _) =>
            {
                var emailId = await c.IdAsync("inboxEmail!");
                var applicationId = await c.IdAsync("application!");
                await w.MakeMailFromTheGuardianAsync(emailId, applicationId);
                return new { emailId, attachmentId = await AttachmentOfAsync(w, emailId), applicationId, note = "poznámka" };
            }, Has("id", "untrustedFileName"), Refusal.OrganizerStrangers),
        Write("reply_to_inbox_message", w => new { emailId = w.MarkedMailId, body = "b" },
            async (_, c, _) => new { emailId = await c.IdAsync("inboxEmail!"), body = "Dobrý den, děkujeme za zprávu." }, Has("note"), Refusal.OrganizerStrangers),

        // ---- proposals of the assistant (D-123): the call saves a proposal and changes nothing -----------------------------------------------------------------------
        Write("propose_event_parent_info", w => new { campId = w.CampId, html = "<p>h</p>" },
            async (_, c, _) => new { campId = await c.IdAsync("camp!"), html = "<p>Co s sebou: pláštěnku.</p>" }, Has("proposalId", "note"), Refusal.OrganizerStrangers),
        Write("propose_event_change", w => new { campId = w.CampId, name = "n", description = "d", location = "l", websiteUrl = "https://example.test", price = 1m, capacity = 1, minAge = 1, maxAge = 1, startDate = Day(1), endDate = Day(2), registrationOpenFrom = Day(1), registrationOpenTo = Day(2), eventType = "Camp", requireBirthNumber = true, showCapacity = true, termsEnabled = true, termsText = "t", allowWaitlist = true, waitlistOfferDays = 7, clear = new[] { "description" } },
            async (_, c, _) => new { campId = await c.IdAsync("camp!"), description = "Nový popis akce." }, Has("proposalId", "note"), Refusal.OrganizerStrangers),
        Write("propose_new_event", _ => new { name = "n", startDate = Day(1), endDate = Day(2), capacity = 1, price = 1m, description = "d", location = "l", websiteUrl = "https://example.test", minAge = 1, maxAge = 1, registrationOpenFrom = Day(1), registrationOpenTo = Day(2), eventType = "Camp", requireBirthNumber = true, showCapacity = true, termsEnabled = true, termsText = "t", allowWaitlist = true, waitlistOfferDays = 7 },
            (_, _, _) => Task.FromResult<object>(new { name = Unique("Návrh akce"), startDate = Day(40), endDate = Day(45), capacity = 20, price = 1500m }), Has("proposalId", "note")),
        Write("propose_custom_field", w => new { campId = w.CampId, fieldId = w.CampId, fieldType = "ShortText", label = "l", description = "d", isRequired = true, isSensitive = false, sortOrder = 1, options = new[] { "o" }, validationMinLength = 1, validationMaxLength = 1, validationRegex = "r", validationMinValue = 1m, validationMaxValue = 1m, validationMinDate = Day(1), validationMaxDate = Day(2), validationMaxSelectCount = 1, validationAllowedFileTypes = new[] { ".pdf" }, validationMaxFileSizeMB = 1, clearDescription = false },
            async (_, c, _) => new { campId = await c.IdAsync("camp!"), fieldId = await c.IdAsync("customField!"), label = "Nový text otázky" }, Has("proposalId", "note"), Refusal.OrganizerStrangers),
        Write("propose_required_document", w => new { campId = w.CampId, documentId = w.CampId, name = "n", description = "d", documentType = "Jine", submissionRequired = true, allowedFileTypes = new[] { ".pdf" }, clearDescription = false, validityMonths = 24, clearValidity = false, requiresIssueDate = true, requiresOriginal = true },
            async (_, c, _) => new { campId = await c.IdAsync("camp!"), documentId = await c.IdAsync("requiredDocument!"), name = "Nový název dokumentu" }, Has("proposalId", "note"), Refusal.OrganizerStrangers),
        Write("propose_document_issued_date", w => new { applicationId = w.MarkedApplicationId, documentId = w.MarkedDocumentId, issuedOn = Day(-30) },
            async (_, c, _) => new { applicationId = await c.IdAsync("application!"), documentId = await c.IdAsync("document!"), issuedOn = Day(-30) }, Has("proposalId", "note"), Refusal.OrganizerStrangers),
        Write("propose_event_email_template", w => new { campId = w.CampId, templateCode = w.TemplateCode, subject = "s", body = "b", isHtmlMode = false },
            async (_, c, _) => new { campId = await c.IdAsync("camp!"), templateCode = await TextAsync(c, "templateCode!"), subject = "Nový předmět" }, Has("proposalId", "note"), Refusal.OrganizerStrangers),
        Write("propose_organizer_profile", _ => new { organizationName = "n", shortName = "s", website = "https://example.test", contactEmail = "a@example.test", contactPhone = "1", clear = new[] { "website" } },
            (_, _, _) => Task.FromResult<object>(new { shortName = "Nové jméno" }), Has("proposalId", "note")),
        Write("propose_email_signature", _ => new { html = "<p>h</p>", includeEventBlock = true },
            (_, _, _) => Task.FromResult<object>(new { html = "<p>S pozdravem, tým akce</p>" }), Has("proposalId", "note")),
        Write("propose_invoice_numbering", w => new { campId = w.CampId, template = "t", nextNumber = 1, ownSeriesEnabled = true, eventCode = "e" },
            async (_, c, _) => new { campId = await c.IdAsync("camp!"), nextNumber = 500 }, Has("proposalId", "note"), Refusal.OrganizerStrangers),
        Write("propose_invoice_payment", w => new { invoiceId = w.UploadedInvoiceId, amount = 1m, paidAt = Day(0) },
            async (_, c, _) => new { invoiceId = await c.IdAsync("invoice!"), amount = 100m }, Has("proposalId", "note"), Refusal.OrganizerStrangers),
        Write("propose_invoice_generation", w => new { campId = w.CampId, applicationIds = new[] { w.MarkedApplicationId }, issueDate = Day(0), dueDate = Day(14) },
            async (_, c, _) => new { campId = await c.IdAsync("camp!"), applicationIds = new[] { await c.IdAsync("approvedApplication!") }, dueDate = Day(14) }, Has("proposalId", "note"), Refusal.OrganizerStrangers),

        // ---- the quick replies of the organizer (D-125) and a draft of a bulk e-mail (D-126) --------------------------------------------------------------------------
        Write("create_reply_snippet", _ => new { name = "n", body = "b" },
            (_, _, _) => Task.FromResult<object>(new { name = Unique("Rychlá odpověď"), body = "Dobrý den, {{guardianName}}, připomínáme: {{missingItems}}" }), Has("id", "name", "body", "writtenByAiAssistant"), Refusal.Nobody),
        Write("update_reply_snippet", w => new { snippetId = w.CampId, name = "n", body = "b" },
            async (_, c, _) => new { snippetId = await c.IdAsync("snippet!"), body = "Nový text rychlé odpovědi." }, Has("id", "body", "writtenByAiAssistant"), Refusal.OrganizerStrangers),
        Write("delete_reply_snippet", w => new { snippetId = w.CampId },
            async (_, c, _) => new { snippetId = await c.IdAsync("snippet!") }, Has("message"), Refusal.OrganizerStrangers),
        Write("draft_bulk_email", w => new { campId = w.CampId, applicationIds = new[] { w.MarkedApplicationId }, subject = "s", body = "b" },
            async (w, c, _) => new { campId = w.CampId, applicationIds = new[] { await c.IdAsync("application!") }, subject = "Chybí vám doklady", body = "Dobrý den, {{guardianName}}, chybí: {{missingItems}}" },
            Has("proposalId", "note"), Refusal.OrganizerStrangers),

        // ---- applications, invoices and mail to parents -------------------------------------------------------------------------------------------------------------
        Write("update_application_status", w => new { applicationId = w.MarkedApplicationId, newStatus = "Approved", rejectionReason = "Other", completionRequest = "Other" },
            async (_, c, _) => new { applicationId = await c.IdAsync("application!"), newStatus = "Rejected", rejectionReason = "CapacityFull" }, Shows("status", "Rejected"), Refusal.OrganizerStrangers),
        Write("bulk_update_application_status", w => new { campId = w.CampId, applicationIds = new[] { w.MarkedApplicationId }, newStatus = "Approved", rejectionReason = "Other", completionRequest = "Other", dryRun = true, previewToken = "shape" },
            async (w, c, _) => new { campId = w.CampId, applicationIds = new[] { await c.IdAsync("application!") }, newStatus = "Approved" }, Has("dryRun", "items"), Refusal.OrganizerStrangersAsMissingItems),
        Write("review_application_document", w => new { applicationId = w.MarkedApplicationId, documentId = w.MarkedDocumentId, status = "Rejected", reason = "Other" },
            async (_, c, _) => new { applicationId = await c.IdAsync("application!"), documentId = await c.IdAsync("document!"), status = "Rejected", reason = "Unreadable" }, Shows("status", "Rejected"), Refusal.OrganizerStrangers),
        Write("generate_invoices", w => new { campId = w.CampId, applicationIds = new[] { w.MarkedApplicationId }, dryRun = true, previewToken = "shape" },
            async (w, c, _) => new { campId = w.CampId, applicationIds = new[] { await c.IdAsync("approvedApplication!") } }, Has("dryRun", "items"), Refusal.OrganizerStrangersAsMissingItems),
        Write("send_invoices", w => new { invoiceIds = new[] { w.UploadedInvoiceId }, dryRun = true, previewToken = "shape" },
            async (_, c, _) => new { invoiceIds = new[] { await c.IdAsync("invoice!") } }, Has("dryRun", "items"), Refusal.OrganizerStrangersAsMissingItems),
        Write("record_invoice_payment", w => new { invoiceId = w.UploadedInvoiceId },
            async (_, c, _) => new { invoiceId = await c.IdAsync("invoice!") }, Has("paymentId", "invoiceId"), Refusal.OrganizerStrangers),
        Write("refund_invoice_payment", w => new { invoiceId = w.UploadedInvoiceId, paymentId = w.InboxEmailId, refundReason = "Other" },
            async (w, c, _) =>
            {
                var invoiceId = await c.IdAsync("invoice!");
                await CampFlow.EnsureAsync(await w.Scenario.OrganizerA.RecordPaymentAsync(invoiceId, 100m), System.Net.HttpStatusCode.Created, "record a payment to refund");
                return new { invoiceId, refundReason = "Overpaid" };
            }, Has("paymentId", "invoiceId"), Refusal.OrganizerStrangers),
        Write("cancel_invoice", w => new { invoiceId = w.UploadedInvoiceId, cancelReason = "Other" },
            async (_, c, _) => new { invoiceId = await c.IdAsync("invoice!"), cancelReason = "IssuedByMistake" }, Has("invoiceId", "invoiceNumber"), Refusal.OrganizerStrangers),
        Write("send_invoice_reminder", w => new { invoiceIds = new[] { w.UploadedInvoiceId }, dryRun = true, previewToken = "shape" },
            async (_, c, _) => new { invoiceIds = new[] { await c.IdAsync("invoice!") } }, Has("dryRun", "items"), Refusal.OrganizerStrangersAsMissingItems),

        // ---- transport, handover and changes after sending (D-143..D-147) -------------------------------------------------------------------------------------------------
        Write("delete_camp_transport_option", w => new { campId = w.CampId, optionId = w.TransportOptionId },
            async (_, c, _) => new { campId = await c.IdAsync("camp!"), optionId = await c.IdAsync("transportOption!") }, Has("message"), Refusal.OrganizerStrangers),
        Write("propose_transport_option", w => new { campId = w.CampId, optionId = w.TransportOptionId, direction = "Outbound", name = "n", place = "p", clearPlace = false, time = "07:30" },
            async (_, c, _) => new { campId = await c.IdAsync("camp!"), direction = "Outbound", name = Unique("Autobus z Brna"), place = "Nádraží", time = "07:30" }, Has("proposalId", "note"), Refusal.OrganizerStrangers),
        Write("update_application_logistics", w => new { applicationId = w.MarkedApplicationId, outboundOptionId = w.TransportOptionId, outboundOwnTransport = false, returnOptionId = w.TransportOptionId, returnOwnTransport = true },
            async (_, c, _) => new { applicationId = await c.IdAsync("application!"), outboundOwnTransport = true, returnOwnTransport = true }, Shows("outboundOwnTransport", true), Refusal.StrangersOfAnyRole),
        Write("update_application_handover", w => new { applicationId = w.MarkedApplicationId, note = "n", authorizedPersons = new[] { new { name = "n", relationship = "r", phone = "p" } } },
            async (_, c, _) => new
            {
                applicationId = await c.IdAsync("application!"), note = "Vyzvedne babička.",
                authorizedPersons = new[] { new { name = "Jana Nováková", relationship = "babička", phone = "777123456" } },
            }, Has("applicationId", "authorizedPersons"), Refusal.StrangersOfAnyRole),
        Write("confirm_early_pickup", w => new { applicationId = w.MarkedApplicationId },
            async (w, c, _) =>
            {
                var applicationId = await c.IdAsync("application!");
                await CampFlow.EnsureAsync(await w.Scenario.ParentA.Client.PostAsJsonAsync($"/api/applications/{applicationId}/early-pickup",
                    new RequestEarlyPickupRequest { Date = DateTime.UtcNow.Date.AddMonths(3).AddDays(2), Time = new TimeOnly(14, 0), Reason = "rodinná oslava" }), HttpStatusCode.OK, "an early pickup to confirm");
                return new { applicationId };
            }, Has("applicationId", "earlyPickup"), Refusal.OrganizerStrangers),
        Write("request_application_correction", w => new { applicationId = w.MarkedApplicationId, firstName = "F", lastName = "L", dateOfBirth = "2014-05-10", note = "n" },
            async (_, c, _) => new { applicationId = await c.IdAsync("application!"), firstName = "Opravené", note = "překlep" }, Has("id", "status"), Refusal.StrangersOfAnyRole),
        Write("review_change_request", w => new { applicationId = w.MarkedApplicationId, requestId = w.ChangeRequestId, decision = "Approve" },
            async (_, c, _) => new { applicationId = await c.IdAsync("application!"), requestId = await c.IdAsync("changeRequest!"), decision = "Approve" }, Has("id", "status"), Refusal.OrganizerStrangers),

        // ---- documents of an application: the paper original, the urge of a missing document, the reuse of a document (W1) -------------------------------------------------
        Write("mark_original_presented", w => new { applicationId = w.MarkedApplicationId, documentId = w.MarkedDocumentId },
            async (_, c, _) => new { applicationId = await c.IdAsync("originalApplication!"), documentId = await c.IdAsync("originalDocument!") },
            Shows("state", "Presented"), Refusal.OrganizerStrangers),
        Write("mark_original_returned", w => new { applicationId = w.MarkedApplicationId, documentId = w.MarkedDocumentId },
            async (w, c, _) =>
            {
                // Only an original that was presented is given back: the organizer ticks the presentation first, the way he does at the entry.
                var applicationId = await c.IdAsync("originalApplication!");
                var documentId = await c.IdAsync("originalDocument!");
                await CampFlow.EnsureAsync(await w.Scenario.OrganizerA.Client.PutAsJsonAsync($"/api/applications/{applicationId}/documents/{documentId}/original",
                    new SetDocumentOriginalRequest { State = DocumentOriginalState.Presented }), System.Net.HttpStatusCode.OK, "present the original to give back");
                return new { applicationId, documentId };
            }, Shows("state", "Returned"), Refusal.OrganizerStrangers),
        Write("send_missing_documents_reminder", w => new { campId = w.CampId, requiredDocumentId = w.RequiredDocumentId, dryRun = true, previewToken = "shape" },
            (w, _, _) => Task.FromResult<object>(new { campId = w.CampId }), Has("dryRun", "items"), Refusal.OrganizerStrangers),

        // ---- parents ------------------------------------------------------------------------------------------------------------------------------------------------
        Write("create_application_draft", w => new { campId = w.CampId },
            (w, _, _) => Task.FromResult<object>(new { campId = w.CampId }), Has("applicationId"), Refusal.Nobody),
        Write("update_application_child", w => new { applicationId = w.MarkedApplicationId, firstName = "F", lastName = "L", dateOfBirth = "2014-05-10", gender = "Male", nationality = "CZ" },
            async (_, c, _) => new { applicationId = await c.IdAsync("filledDraft!"), firstName = "Matyáš" }, Has("applicationId", "firstName"), Refusal.StrangersOfAnyRole),
        Write("update_application_guardians", w => new { applicationId = w.MarkedApplicationId, firstName = "F", lastName = "L", relationship = "Mother", phone = "777123456", secondFirstName = "F", secondLastName = "L", secondRelationship = "Father", secondEmail = "druhy@example.test", secondPhone = "777123457", removeSecondary = false },
            async (_, c, _) => new { applicationId = await c.IdAsync("filledDraft!"), phone = "777123457" }, Has("applicationId", "primary"), Refusal.StrangersOfAnyRole),
        Write("update_application_custom_fields", w => new { applicationId = w.MarkedApplicationId, values = new[] { new { customFieldId = w.OrdinaryFieldId, value = "v" } } },
            async (w, c, _) => new { applicationId = await c.IdAsync("filledDraft!"), values = new[] { new { customFieldId = Guid.Parse(w.Scenario.Shared("customField")), value = "Odpověď v testu" } } }, Has("applicationId", "fields"), Refusal.StrangersOfAnyRole),
        Write("submit_application", w => new { applicationId = w.MarkedApplicationId },
            async (_, c, _) => new { applicationId = await c.IdAsync("filledDraft!") }, Has("submitted", "applicationId"), Refusal.StrangersOfAnyRole),
        Write("cancel_application", w => new { applicationId = w.MarkedApplicationId },
            async (_, c, _) => new { applicationId = await c.IdAsync("application!") }, Has("applicationId", "status"), Refusal.StrangersOfAnyRole),
        Write("reuse_document", w => new { applicationId = w.MarkedApplicationId, requiredDocumentId = w.RequiredDocumentId, sourceDocumentId = w.MarkedDocumentId },
            async (w, c, _) =>
            {
                // An earlier application of the same child (the seeded ones are all of one) with a document that was really uploaded, because the copy reads the file, and an application that gets the copy.
                var requiredDocumentId = Guid.Parse(w.Scenario.Shared("requiredDocument"));
                var earlier = await new AuthzContext(w.Scenario).IdAsync("application!");
                var upload = await w.Scenario.ParentA.UploadDocumentAsync(earlier, requiredDocumentId);
                await CampFlow.EnsureAsync(upload, System.Net.HttpStatusCode.Created, "upload the document to reuse");
                var source = (await upload.Content.ReadFromJsonAsync<UploadApplicationDocumentResponse>())!;
                return new { applicationId = await c.IdAsync("application!"), requiredDocumentId, sourceDocumentId = source.DocumentId };
            }, Has("documentId", "status"), Refusal.StrangersOfAnyRole),
        Write("offer_waitlist_spot", w => new { applicationId = w.MarkedApplicationId },
            async (_, c, _) => new { applicationId = await c.IdAsync("waitlistedApplication!") }, Has("offerId", "expiresAt"), Refusal.OrganizerStrangers),
        Write("accept_waitlist_offer", w => new { applicationId = w.MarkedApplicationId },
            async (_, c, _) => new { applicationId = await c.IdAsync("offeredApplication!") }, Shows("status", "New"), Refusal.StrangersOfAnyRole),
        Write("decline_waitlist_offer", w => new { applicationId = w.MarkedApplicationId },
            async (_, c, _) => new { applicationId = await c.IdAsync("offeredApplication!") }, Shows("offerStatus", "Declined"), Refusal.StrangersOfAnyRole),
        Write("delete_application_draft", w => new { applicationId = w.MarkedApplicationId },
            async (_, c, _) => new { applicationId = await c.IdAsync("draft!") }, Has("message"), Refusal.StrangersOfAnyRole),
        Write("delete_application_document", w => new { applicationId = w.MarkedApplicationId, documentId = w.MarkedDocumentId },
            async (w, c, actor) => IsParent(actor)
                ? new { applicationId = await c.IdAsync("draft!"), documentId = await c.IdAsync("draftDocument!") }
                : new { applicationId = await c.IdAsync("application!"), documentId = await c.IdAsync("onBehalfDocument!") },
            Has("message"), Refusal.StrangersOfAnyRole),
        Write("delete_application_file", w => new { applicationId = w.MarkedApplicationId, fileId = w.MarkedApplicationFileId },
            async (w, c, actor) => IsParent(actor)
                ? new { applicationId = await c.IdAsync("application!"), fileId = await c.IdAsync("parentFile!") }
                : new { applicationId = Guid.Parse(w.Scenario.Shared("application")), fileId = await c.IdAsync("applicationFile!") },
            Has("message"), Refusal.StrangersOfAnyRole),
    ];
}
