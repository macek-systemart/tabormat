using System.ComponentModel;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Tabormat.Application.Interfaces;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.Mcp.Tools;

/// <summary>A payment on an invoice.</summary>
public sealed record PaymentSummary(Guid Id, decimal Amount, string Currency, PaymentStatus Status, DateTime? PaidAt, DateTime? RefundedAt);

/// <summary>An invoice as it is shown inside an application (no payment instructions, no file address).</summary>
public sealed record InvoiceBrief(Guid Id, [property: McpVerbatim] string InvoiceNumber, InvoiceStatus Status, decimal Amount, decimal PaidAmount, decimal AmountDue, string Currency,
    DateTime DueDate, IReadOnlyList<PaymentSummary>? Payments);

/// <summary>One application of the parent (what <c>list_my_applications</c> lists). <c>WaitlistPosition</c> is the place in the line while it waits for a place (status Waitlisted), null otherwise.</summary>
public sealed record MyApplicationSummary(Guid ApplicationId, Guid CampId, string CampName, EventType EventType, string? ChildFirstName, string? ChildLastName,
    ApplicationStatus Status, DateTime? SubmittedAt, bool? IsPaid, InvoiceStatus? InvoiceStatus, int? WaitlistPosition);

/// <summary>
/// One application. The texts the organizer wrote when rejecting it or asking for more (<c>RejectionReason</c>, <c>CompletionMessage</c>) are the organizer's own
/// words to the parent and are returned as they are; the birth number, the insurer and the health text of the child are the matter of <c>get_application_child</c>. While the application waits for a
/// place (status Waitlisted) <c>WaitlistPosition</c> is its place in the line and <c>WaitlistOffer</c> the offer of a place the organizer made to it, if one was.
/// </summary>
public sealed record ApplicationOverview(Guid ApplicationId, ApplicationStatus Status, DateTime? SubmittedAt, Guid CampId, string CampName, DateTime CampStartDate,
    DateTime CampEndDate, string? ChildFirstName, string? ChildLastName, int? ChildAge, PaymentStatus? PaymentStatus, DateTime? PaidAt, InvoiceBrief? Invoice,
    DateTime? DataProcessingConsentAt, DateTime? CampTermsConsentAt, DateTime? OrganizerPrivacyPolicyConsentAt,
    string? RejectionReason, string? CompletionMessage, DateTime? CompletionRequestedAt, DateTime? ResubmittedAt, int? WaitlistPosition, WaitlistOfferView? WaitlistOffer);

/// <summary>
/// The child of an application: name, birth date, age, gender, nationality. <c>HasHealthNote</c> says that the parent filled in the field of health restrictions (it may say "none"). The
/// birth number, the insurer and the text of the health restrictions are sensitive (<see cref="McpSensitiveAttribute"/>).
/// </summary>
public sealed record ChildProfile(Guid ApplicationId, string? FirstName, string? LastName, DateTime? DateOfBirth, int? Age, Gender? Gender, string? Nationality,
    bool HasHealthNote, [property: McpSensitive] string? BirthNumber = null, [property: McpSensitive] string? HealthInsuranceCompany = null,
    [property: McpSensitive] string? UntrustedHealthRestrictions = null);

/// <summary>A guardian of the child; the postal address is sensitive (<see cref="McpSensitiveAttribute"/>).</summary>
public sealed record GuardianContact(string? FirstName, string? LastName, Relationship? Relationship, string? Email, string? Phone, [property: McpSensitive] string? Address = null);

/// <summary>The guardians of an application.</summary>
public sealed record GuardiansOverview(Guid ApplicationId, GuardianContact? Primary, GuardianContact? Secondary);

/// <summary>
/// The consents given with an application. <c>HasParentNote</c> says that the parent wrote a free note ("additional information about the child"): the form invites
/// health details and birth numbers into it, so, like the health text, the note itself is sensitive (<see cref="McpSensitiveAttribute"/>; D-114, audit S1).
/// </summary>
public sealed record ConsentsOverview(Guid ApplicationId, bool DataProcessingConsent, DateTime? DataProcessingConsentAt, bool CampTermsConsent,
    DateTime? CampTermsConsentAt, bool OrganizerPrivacyPolicyConsent, DateTime? OrganizerPrivacyPolicyConsentAt, int OrganizerPrivacyPolicyVersion,
    int DataProcessingConsentVersion, int OrganizerPrivacyPolicyConsentTextVersion, bool HasParentNote,
    [property: McpSensitive] string? UntrustedParentNote = null);

/// <summary>
/// The value of a custom field of an application. A field the organizer marked sensitive is listed (its label tells what was asked), but without the access to every value
/// (<see cref="McpDataAccess"/>) its value is not returned: <c>Hidden</c> is true and every value field is null.
/// </summary>
public sealed record CustomFieldValueView(Guid CustomFieldId, string Label, CustomFieldType FieldType, bool Hidden, string? UntrustedText, decimal? Number,
    DateTime? Date, bool? Checked, IReadOnlyList<string>? SelectedOptions, string? UntrustedFileName);

/// <summary>The custom fields of an application with their values.</summary>
public sealed record ApplicationCustomFields(Guid ApplicationId, IReadOnlyList<CustomFieldValueView> Fields, string Notice);

/// <summary>
/// A required document of an application with the file the parent uploaded (the name, the size and the state; the content is the matter of <c>get_file_content</c>), and what the organizer of the event checks on it (W1): the
/// issue date, whether the document is valid on the last day of the event (<c>Validity</c>, <c>ValidUntil</c>, <c>ValidityDetail</c> in the words the parent reads, <c>ValidityAcceptedAnyway</c> when
/// the organizer accepted a document that expires before the end), whether the type asks for the issue date and for the paper original at the entry, where the original is, and whether the
/// parent used a document of an earlier application again.
/// </summary>
public sealed record ApplicationDocumentView(Guid Id, Guid RequiredDocumentId, string RequiredDocumentName, string UntrustedFileName, long FileSize, string ContentType,
    ApplicationDocumentStatus Status, string? ReviewComment, DateTime UploadedAt, DateTime? ReviewedAt, bool UploadedByOrganizer, DateTime? IssuedOn, DocumentValidityState Validity,
    DateTime? ValidUntil, string? ValidityDetail, bool ValidityAcceptedAnyway, bool RequiresIssueDate, bool RequiresOriginal, DateTime? OriginalPresentedAt, DateTime? OriginalReturnedAt,
    bool IsReused);

/// <summary>
/// A document of an earlier application of the parent that can be used again for a required document of an application (W1, D-140): the same child, the same type, valid for the event. It says
/// only what the parent needs to recognize it (<c>SourceCampName</c> is the name of the event it was uploaded for); the file itself is not part of the answer.
/// </summary>
public sealed record ReusableDocumentView(Guid SourceDocumentId, Guid RequiredDocumentId, string SourceCampName, string UntrustedFileName, DateTime UploadedAt, DateTime? IssuedOn,
    DateTime? ValidUntil);

/// <summary>An extra file attached to an application ("Další soubor"): name, type, size and source; <c>Note</c> only with <c>detail=full</c>. The content is the matter of <c>get_file_content</c>.</summary>
public sealed record ApplicationFileView(Guid Id, string UntrustedFileName, string ContentType, long Size, DateTime CreatedAt, ApplicationFileSource Source, string? Note);

/// <summary>
/// An e-mail the system or the organizer sent about an application, with the text the parent got, cut at a limit (<c>TextTruncated</c>; the rest is in the conversation <c>ThreadId</c>). With
/// <c>TextStored</c> false there is no text and <c>TextNote</c> says why. The text is untrusted: an answer can quote the mail it answers.
/// </summary>
public sealed record SentEmailView(Guid Id, Guid ThreadId, string Subject, ApplicationEmailType EmailType, DateTime SentAt, string? SentBy, [property: McpVerbatim] string? TemplateCode,
    EmailDeliveryStatus DeliveryStatus, string? UntrustedText, bool TextTruncated, bool TextStored, string? TextNote, IReadOnlyList<string> AttachmentNames);

/// <summary>
/// The applications and what hangs on them (D-113). The administrator is offered only <c>get_application</c> (D-108, question 10): the child, the guardians,
/// the consents, the custom fields, the documents and the files are for the parent and the organizer of the application, and the service checks which of the
/// two the caller is for every id.
/// </summary>
[McpServerToolType]
public sealed class ApplicationTools(
    IParticipantQueryService queries, IChildInfoService children, IGuardianService guardians, IConsentsService consents, ICustomFieldValueService customFields,
    IApplicationDocumentService documents, IApplicationFileService files, McpToolHost host)
{
    private const int ConciseTextLimit = 500;
    private const int FullTextLimit = 20_000;

    internal static SentEmailView Map(ApplicationEmailLogResponse e, McpTextBudget budget)
    {
        var (text, nextFrom, _) = budget.Take(e.BodyText);
        return new SentEmailView(e.Id, e.ThreadId, e.Subject, e.EmailType, e.SentAt, e.SentByUserName, e.TemplateCode, e.DeliveryStatus, e.IsBodyStored ? text : null, nextFrom is not null,
            e.IsBodyStored, e.IsBodyStored ? null : McpTextBudget.NotStoredNote, e.AttachmentNames);
    }

    internal static InvoiceBrief? Map(ApplicationDetailInvoiceSummary? invoice, bool full) => invoice is null
        ? null
        : new(invoice.Id, invoice.InvoiceNumber, invoice.Status, invoice.Amount, invoice.PaidAmount, invoice.AmountDue, invoice.Currency, invoice.DueDate,
            full ? [.. invoice.Payments.Select(MapPayment)] : null);

    internal static PaymentSummary MapPayment(InvoicePaymentResponse p) => new(p.Id, p.Amount, p.Currency, p.Status, p.PaidAt, p.RefundedAt);

    internal static ChildProfile Map(Guid applicationId, GetChildInfoResponse c) =>
        new(applicationId, c.FirstName, c.LastName, c.DateOfBirth, c.Age, c.Gender, c.Nationality, !string.IsNullOrWhiteSpace(c.HealthRestrictions),
            c.BirthNumber, c.HealthInsuranceCompany?.Name ?? c.HealthInsuranceCompanyOther, c.HealthRestrictions);

    internal static GuardianContact? Map(PrimaryGuardianResponse? g) => g is null ? null : new(g.FirstName, g.LastName, g.Relationship, g.Email, g.Phone, g.Address);

    internal static GuardianContact? Map(SecondaryGuardianResponse? g) => g is null ? null : new(g.FirstName, g.LastName, g.Relationship, g.Email, g.Phone, g.Address);

    internal static CustomFieldValueView Map(ApplicationCustomFieldValueItem v) => v.IsSensitive && !McpDataAccess.AllowsSensitive
        ? new(v.CustomFieldId, v.CustomFieldLabel, v.FieldType, true, null, null, null, null, null, null)
        : new(v.CustomFieldId, v.CustomFieldLabel, v.FieldType, false, v.StringValue, v.NumberValue, v.DateValue, v.BoolValue,
            v.SelectedOptionLabels ?? v.MultiSelectValues, v.FileName);

    [McpServerTool(Name = "list_my_applications", Title = "Moje přihlášky", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(McpPage<MyApplicationSummary>))]
    [Description("Lists the applications of the parent (the children the parent signed up), newest first, with their status and whether they are paid. Returns one "
        + "page; pass nextCursor as cursor to get the next one." + McpUntrusted.UserData)]
    [Authorize(Policy = McpPolicies.Read)]
    [Authorize(Policy = McpPolicies.Parent)]
    public Task<CallToolResult> ListMyApplications(
        ClaimsPrincipal user,
        [Description("Only applications in this status: New, PendingCompletion, Approved, Rejected, Cancelled or Waitlisted.")] string? status = null,
        [Description("Only applications to this event.")] Guid? campId = null,
        [Description("The nextCursor of the previous page.")] string? cursor = null,
        [Description("Page size, 1 to 50 (default 20).")] int? limit = null,
        CancellationToken cancellationToken = default) =>
        host.RunAsync(user, async caller =>
        {
            var (page, pageSize, error) = McpPaging.Resolve(cursor, limit);
            error ??= McpToolHost.CheckText(status, "status", 30);
            if (error is not null)
            {
                return McpToolResult.Error(error);
            }

            var answer = await queries.GetParentApplicationsAsync(caller.UserId, status, campId, null, null, page, pageSize, "createdAt", cancellationToken);
            return McpToolResult.From(answer, response => McpPaging.Of(response, a => new MyApplicationSummary(a.ApplicationId, a.CampId, a.CampName, a.EventType,
                a.ChildFirstName, a.ChildLastName, a.Status, a.SubmittedAt, a.IsPaid, a.InvoiceStatus, a.WaitlistPosition)));
        });

    [McpServerTool(Name = "get_application", Title = "Detail přihlášky", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(ApplicationOverview))]
    [Description("Returns one application: its status, the event, the name and age of the child, the invoice and the payment, and when the consents were given. "
        + "Only the parent who made it and the organizer of the event can read it. detail=full adds the payments of the invoice." + McpUntrusted.UserData)]
    [Authorize(Policy = McpPolicies.Read)]
    public Task<CallToolResult> GetApplication(
        ClaimsPrincipal user,
        [Description("Id of the application.")] Guid applicationId,
        [Description("concise (default) or full.")] string? detail = null,
        CancellationToken cancellationToken = default) =>
        host.RunAsync(user, async caller =>
        {
            var (full, detailError) = McpDetail.Parse(detail);
            if (detailError is not null)
            {
                return McpToolResult.Error(detailError);
            }

            var answer = await queries.GetApplicationDetailAsync(applicationId, caller.UserId, caller.IsAdmin, cancellationToken);
            return McpToolResult.From(answer, a => new ApplicationOverview(a.ApplicationId, a.Status, a.SubmittedAt, a.Camp.Id, a.Camp.Name, a.Camp.StartDate,
                a.Camp.EndDate, a.ChildSummary?.FirstName, a.ChildSummary?.LastName, a.ChildSummary?.Age, a.Payment?.Status, a.Payment?.PaidAt, Map(a.Invoice, full),
                a.DataProcessingConsentAt, a.CampTermsConsentAt, a.OrganizerPrivacyPolicyConsentAt, a.RejectionReason,
                a.CompletionMessage, a.CompletionRequestedAt, a.ResubmittedAt, a.WaitlistPosition,
                a.WaitlistOffer is null ? null : new WaitlistOfferView(a.WaitlistOffer.OfferId, a.WaitlistOffer.ApplicationId, a.WaitlistOffer.CampId, a.WaitlistOffer.Status,
                    a.WaitlistOffer.OfferedAt, a.WaitlistOffer.ExpiresAt)));
        });

    [McpServerTool(Name = "get_application_child", Title = "Dítě v přihlášce", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(ChildProfile))]
    [Description("Returns the child of an application: name, date of birth, age, gender and nationality, and whether a health note was filled in. The birth number, "
        + "the health insurer and the health note itself are there only when the organizer allowed AI access to all data." + McpUntrusted.UserData)]
    [Authorize(Policy = McpPolicies.Read)]
    [Authorize(Policy = McpPolicies.ParentOrOrganizer)]
    public Task<CallToolResult> GetApplicationChild(ClaimsPrincipal user, [Description("Id of the application.")] Guid applicationId, CancellationToken cancellationToken) =>
        host.RunAsync(user, async caller => McpToolResult.From(
            await children.GetChildInfoAsync(applicationId, caller.UserId, caller.RoleName, caller.IsAdmin, cancellationToken), c => Map(applicationId, c)));

    [McpServerTool(Name = "get_application_guardians", Title = "Zákonní zástupci v přihlášce", ReadOnly = true, Idempotent = true, Destructive = false,
        OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(GuardiansOverview))]
    [Description("Returns the guardians (parents) named in an application with their e-mail and phone: the primary guardian and, when given, a second one. The address is there only when "
        + "the organizer allowed AI access to all data." + McpUntrusted.UserData)]
    [Authorize(Policy = McpPolicies.Read)]
    [Authorize(Policy = McpPolicies.ParentOrOrganizer)]
    public Task<CallToolResult> GetApplicationGuardians(ClaimsPrincipal user, [Description("Id of the application.")] Guid applicationId, CancellationToken cancellationToken) =>
        host.RunAsync(user, async caller => McpToolResult.From(
            await guardians.GetGuardiansAsync(applicationId, caller.UserId, caller.RoleName, caller.IsAdmin, cancellationToken),
            g => new GuardiansOverview(applicationId, Map(g.PrimaryGuardian), Map(g.SecondaryGuardian))));

    [McpServerTool(Name = "get_application_consents", Title = "Souhlasy v přihlášce", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(ConsentsOverview))]
    [Description("Returns which consents were given with an application (data processing, the terms of the event, the privacy policy of the organizer), when, to which "
        + "version of the organizer's privacy policy and consent texts, and whether the parent wrote a free note (the note itself is there only when the organizer allowed AI access to all data)."
        + McpUntrusted.UserData)]
    [Authorize(Policy = McpPolicies.Read)]
    [Authorize(Policy = McpPolicies.ParentOrOrganizer)]
    public Task<CallToolResult> GetApplicationConsents(ClaimsPrincipal user, [Description("Id of the application.")] Guid applicationId, CancellationToken cancellationToken) =>
        host.RunAsync(user, async caller => McpToolResult.From(
            await consents.GetConsentsAsync(applicationId, caller.UserId, caller.RoleName, caller.IsAdmin, cancellationToken),
            c => new ConsentsOverview(applicationId, c.DataProcessingConsent, c.DataProcessingConsentAt, c.CampTermsConsent, c.CampTermsConsentAt,
                c.OrganizerPrivacyPolicyConsent, c.OrganizerPrivacyPolicyConsentAt, c.OrganizerPrivacyPolicyVersion,
                c.DataProcessingConsentVersion, c.OrganizerPrivacyPolicyConsentTextVersion, !string.IsNullOrWhiteSpace(c.ParentNote), c.ParentNote)));

    [McpServerTool(Name = "get_application_custom_fields", Title = "Vlastní pole přihlášky", ReadOnly = true, Idempotent = true, Destructive = false,
        OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(ApplicationCustomFields))]
    [Description("Returns the answers a parent gave to the custom questions of an event. A question the organizer marked as sensitive is listed with hidden=true and "
        + "no answer, unless the organizer allowed AI access to all data. Of an uploaded file only the name is returned; get_file_content reads it." + McpUntrusted.UserData)]
    [Authorize(Policy = McpPolicies.Read)]
    [Authorize(Policy = McpPolicies.ParentOrOrganizer)]
    public Task<CallToolResult> GetApplicationCustomFields(ClaimsPrincipal user, [Description("Id of the application.")] Guid applicationId, CancellationToken cancellationToken) =>
        host.RunAsync(user, async caller => McpToolResult.From(
            await customFields.GetValuesAsync(applicationId, caller.UserId, caller.RoleName, caller.IsAdmin, cancellationToken),
            v => new ApplicationCustomFields(applicationId, [.. v.Values.Select(Map)], McpUntrusted.Notice)));

    [McpServerTool(Name = "list_application_documents", Title = "Dokumenty přihlášky", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(McpPage<ApplicationDocumentView>))]
    [Description("Lists the documents an application has to carry (a medical certificate, a consent form) with the file uploaded for each: name, size and review "
        + "status. The contents are not part of the list; get_file_content reads one file." + McpUntrusted.UserData)]
    [Authorize(Policy = McpPolicies.Read)]
    [Authorize(Policy = McpPolicies.ParentOrOrganizer)]
    public Task<CallToolResult> ListApplicationDocuments(
        ClaimsPrincipal user,
        [Description("Id of the application.")] Guid applicationId,
        [Description("The nextCursor of the previous page.")] string? cursor = null,
        [Description("Page size, 1 to 50 (default 20).")] int? limit = null,
        CancellationToken cancellationToken = default) =>
        host.RunAsync(user, async caller =>
        {
            var (page, pageSize, error) = McpPaging.Resolve(cursor, limit);
            if (error is not null)
            {
                return McpToolResult.Error(error);
            }

            var answer = await documents.GetDocumentsAsync(applicationId, caller.UserId, caller.RoleName, caller.IsAdmin, cancellationToken);
            return McpToolResult.From(answer, list => McpPaging.Slice<ApplicationDocumentView>([.. list.Select(d => new ApplicationDocumentView(d.Id, d.RequiredDocumentId,
                d.RequiredDocumentName, d.FileName, d.FileSize, d.ContentType, d.Status, d.ReviewComment, d.UploadedAt, d.ReviewedAt, d.UploadedByOrganizer, d.IssuedOn, d.Validity,
                d.ValidUntil, d.ValidityDetail, d.ValidityAcceptedAnyway, d.RequiresIssueDate, d.RequiresOriginal, d.OriginalPresentedAt, d.OriginalReturnedAt, d.IsReused))],
                page, pageSize));
        });

    [McpServerTool(Name = "list_reusable_documents", Title = "Dokumenty k opětovnému použití", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(McpPage<ReusableDocumentView>))]
    [Description("Lists the documents of the parent's earlier applications that can be used again for the required documents of this application: the same child, the same type of document, "
        + "and valid on the last day of this event. At most one for each required document, with the event it was uploaded for, the issue date and the day its validity ends. The contents of the "
        + "files are not part of the list. Use reuse_document with the sourceDocumentId and the requiredDocumentId of one of them." + McpUntrusted.UserData)]
    [Authorize(Policy = McpPolicies.Read)]
    [Authorize(Policy = McpPolicies.Parent)]
    public Task<CallToolResult> ListReusableDocuments(
        ClaimsPrincipal user,
        [Description("Id of the application.")] Guid applicationId,
        [Description("The nextCursor of the previous page.")] string? cursor = null,
        [Description("Page size, 1 to 50 (default 20).")] int? limit = null,
        CancellationToken cancellationToken = default) =>
        host.RunAsync(user, async caller =>
        {
            var (page, pageSize, error) = McpPaging.Resolve(cursor, limit);
            if (error is not null)
            {
                return McpToolResult.Error(error);
            }

            var answer = await documents.GetReusableDocumentsForApplicationAsync(applicationId, caller.UserId, caller.IsAdmin, cancellationToken);
            return McpToolResult.From(answer, list => McpPaging.Slice<ReusableDocumentView>([.. list.Select(d => new ReusableDocumentView(d.SourceDocumentId, d.RequiredDocumentId,
                d.SourceCampName, d.FileName, d.UploadedAt, d.IssuedOn, d.ValidUntil))], page, pageSize));
        });

    [McpServerTool(Name = "list_application_files", Title = "Další soubory přihlášky", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(McpPage<ApplicationFileView>))]
    [Description("Lists the extra files attached to an application: name, type, size and where they came from. The contents are not part of the list; get_file_content reads one file. "
        + "detail=full adds the note the organizer wrote to a file." + McpUntrusted.UserData)]
    [Authorize(Policy = McpPolicies.Read)]
    [Authorize(Policy = McpPolicies.ParentOrOrganizer)]
    public Task<CallToolResult> ListApplicationFiles(
        ClaimsPrincipal user,
        [Description("Id of the application.")] Guid applicationId,
        [Description("concise (default) or full.")] string? detail = null,
        [Description("The nextCursor of the previous page.")] string? cursor = null,
        [Description("Page size, 1 to 50 (default 20).")] int? limit = null,
        CancellationToken cancellationToken = default) =>
        host.RunAsync(user, async caller =>
        {
            var (page, pageSize, error) = McpPaging.Resolve(cursor, limit);
            var (full, detailError) = McpDetail.Parse(detail);
            if ((error ?? detailError) is { } problem)
            {
                return McpToolResult.Error(problem);
            }

            var answer = await files.GetFilesAsync(applicationId, caller.UserId, caller.RoleName, caller.IsAdmin, cancellationToken);
            return McpToolResult.From(answer, list => McpPaging.Slice<ApplicationFileView>([.. list.Select(f => new ApplicationFileView(f.Id, f.FileName, f.ContentType,
                f.Size, f.CreatedAt, f.Source, full ? f.Note : null))], page, pageSize));
        });

    [McpServerTool(Name = "list_application_emails", Title = "E-maily k přihlášce", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(McpPage<SentEmailView>))]
    [Description("Lists the e-mails the system and the organizer sent to the parent about an application, newest first, with their delivery status, the names of their attachments and the start of "
        + "their text as untrustedText (500 characters; detail=full up to 20000). textTruncated says that the text goes on; textStored false means that Tabormat does not have it (textNote says why). "
        + "Pass threadId to get_mail_thread to read the whole conversation with the answers of the parent." + McpUntrusted.UserData)]
    [Authorize(Policy = McpPolicies.Read)]
    [Authorize(Policy = McpPolicies.Organizer)]
    public Task<CallToolResult> ListApplicationEmails(
        ClaimsPrincipal user,
        [Description("Id of the application.")] Guid applicationId,
        [Description("concise (default) or full.")] string? detail = null,
        [Description("The nextCursor of the previous page.")] string? cursor = null,
        [Description("Page size, 1 to 50 (default 20).")] int? limit = null,
        CancellationToken cancellationToken = default) =>
        host.RunAsync(user, async caller =>
        {
            var (page, pageSize, error) = McpPaging.Resolve(cursor, limit);
            var (full, detailError) = McpDetail.Parse(detail);
            if ((error ?? detailError) is { } problem)
            {
                return McpToolResult.Error(problem);
            }

            var answer = await queries.GetApplicationEmailLogsAsync(applicationId, caller.UserId, caller.IsAdmin, cancellationToken);
            var budget = new McpTextBudget(full ? FullTextLimit : ConciseTextLimit);
            return McpToolResult.From(answer, list => McpPaging.Of<SentEmailView>(
                [.. list.Skip((page - 1) * pageSize).Take(pageSize).Select(e => Map(e, budget))], list.Count, page, pageSize));
        });
}
