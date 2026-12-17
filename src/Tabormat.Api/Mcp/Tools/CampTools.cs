using System.ComponentModel;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Tabormat.Application.Interfaces;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.Mcp.Tools;

/// <summary>An event of the organizer (what <c>list_organizer_camps</c> lists).</summary>
public sealed record OrganizerCampSummary(Guid Id, string Name, EventType EventType, DateTime StartDate, DateTime EndDate, string? Location, int Capacity,
    int CurrentApplicationCount, int PendingApplicationCount, bool IsRegistrationOpen, decimal Price, string Currency, bool RequireBirthNumber,
    GenderCounts? GenderBreakdown);

/// <summary>
/// A participant (an application) of an event. <c>ParentEmail</c>, <c>ParentPhone</c> and <c>SubmittedAt</c> come only with <c>detail=full</c>. <c>WaitlistPosition</c> is the place in the
/// line while the application waits for a place (status Waitlisted), null otherwise.
/// </summary>
public sealed record ParticipantView(Guid ApplicationId, string? ChildFirstName, string? ChildLastName, int? Age, Gender? Gender, ApplicationStatus Status, bool? IsPaid,
    DateTime? SubmittedAt, string? ParentEmail, string? ParentPhone, int? WaitlistPosition);

/// <summary>An option of a select field.</summary>
public sealed record FieldOption(string Value, string Label, bool IsActive);

/// <summary>A custom question of an event. <c>IsSensitive</c> says the answers to it are hidden from an AI assistant unless the owner gave it access to every value.</summary>
public sealed record CustomFieldDefinition(Guid Id, CustomFieldType FieldType, string Label, string? Description, bool IsRequired, bool IsSensitive, int SortOrder,
    IReadOnlyList<FieldOption>? Options);

/// <summary>A document an event requires with the application.</summary>
public sealed record RequiredDocumentView(Guid Id, string Name, string? Description, DocumentType DocumentType, bool SubmissionRequired, IReadOnlyList<string> AllowedFileTypes,
    int? ValidityMonths, bool RequiresIssueDate, bool RequiresOriginal);

/// <summary>One condition of opening the registration of an event and whether it is met.</summary>
public sealed record ReadinessCondition(RegistrationCondition Condition, bool IsMet, string Message);

/// <summary>Whether an event (or a new one the organizer would make) can open its registration, and what is missing.</summary>
public sealed record RegistrationReadiness(bool CanOpen, bool IsRegistrationOpen, IReadOnlyList<ReadinessCondition> Conditions);

/// <summary>An e-mail template of an event in short.</summary>
public sealed record EmailTemplateBrief([property: McpVerbatim] string Code, string Name, string Subject, bool HasCustomVersion);

/// <summary>An e-mail template of an event with its text. <c>Html</c> only with <c>detail=full</c>.</summary>
public sealed record EmailTemplateDetail([property: McpVerbatim] string Code, string Name, string Subject, string TextBody, string? Html, bool IsHtmlMode, bool HasCustomVersion,
    IReadOnlyList<string> AvailableVariables);

/// <summary>The e-mail templates of an event: the list, or one template when a code was given.</summary>
public sealed record CampEmailTemplates(IReadOnlyList<EmailTemplateBrief>? Templates, EmailTemplateDetail? Template);

/// <summary>An e-mail template filled in with the data of an application (or with sample data).</summary>
public sealed record EmailPreview(string Subject, string Html);

/// <summary>How the invoices of the organizer (or of one event) are numbered.</summary>
public sealed record InvoiceNumberingView(string Scope, [property: McpVerbatim] string Template, int NextNumber, int Year, bool? OwnSeriesEnabled, [property: McpVerbatim] string? EventCode, [property: McpVerbatim] string? NextInvoiceNumber,
    string? NextInvoiceNumberError);

/// <summary>An invoice of an event in a list.</summary>
public sealed record CampInvoiceView(Guid Id, [property: McpVerbatim] string InvoiceNumber, Guid ApplicationId, string? ChildFirstName, string? ChildLastName, decimal Amount, decimal PaidAmount,
    decimal AmountDue, string Currency, DateTime DueDate, InvoiceStatus Status, bool IsGenerated, DateTime? SentAt, DateTime? PaidAt, IReadOnlyList<PaymentSummary>? Payments);

/// <summary>
/// The events of an organizer and what belongs to them (D-113): participants, the custom questions, the required documents, the e-mail templates, the
/// invoices of the event. Every tool here is for organizers only; the organizer is the user of the grant, and the services check that every camp id
/// belongs to that organizer (a foreign one is told the same as one that does not exist).
/// </summary>
[McpServerToolType]
public sealed class CampTools(
    ICampService camps, IParticipantQueryService participants, ICustomFieldService customFields, ICampRequiredDocumentService requiredDocuments,
    ICampEmailTemplateService emailTemplates, IInvoiceNumberingService numbering, IInvoiceQueryService invoices, McpToolHost host)
{
    [McpServerTool(Name = "list_organizer_camps", Title = "Moje akce", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(McpPage<OrganizerCampSummary>))]
    [Description("Lists the events (camps, trainings) of the organizer with their dates, capacity, number of applications and whether registration is open. "
        + "Returns one page; pass nextCursor as cursor to get the next one." + McpUntrusted.UserData)]
    [Authorize(Policy = McpPolicies.Read)]
    [Authorize(Policy = McpPolicies.Organizer)]
    public Task<CallToolResult> ListOrganizerCamps(
        ClaimsPrincipal user,
        [Description("The nextCursor of the previous page.")] string? cursor = null,
        [Description("Page size, 1 to 50 (default 20).")] int? limit = null,
        CancellationToken cancellationToken = default) =>
        host.RunAsOrganizerAsync(user, async (caller, organizerId) =>
        {
            var (page, pageSize, error) = McpPaging.Resolve(cursor, limit);
            if (error is not null)
            {
                return McpToolResult.Error(error);
            }

            var answer = await camps.GetCampsByOrganizerIdAsync(organizerId, caller.UserId, caller.IsAdmin, page, pageSize, "createdAt", cancellationToken);
            return McpToolResult.From(answer, response => McpPaging.Of(response, c => new OrganizerCampSummary(c.Id, c.Name, c.EventType, c.StartDate, c.EndDate,
                c.Location, c.Capacity, c.CurrentApplicationCount, c.PendingApplicationCount, c.IsRegistrationOpen, c.Price, c.Currency, c.RequireBirthNumber,
                PublicTools.Map(c.GenderBreakdown))));
        }, cancellationToken);

    [McpServerTool(Name = "list_camp_participants", Title = "Účastníci akce", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(McpPage<ParticipantView>))]
    [Description("Lists the participants (submitted applications) of one event of the organizer: name and age of the child, status and whether it is paid. detail=full "
        + "adds the e-mail and phone of the parent and the time of submission. Returns one page; pass nextCursor as cursor to get the next one." + McpUntrusted.UserData)]
    [Authorize(Policy = McpPolicies.Read)]
    [Authorize(Policy = McpPolicies.Organizer)]
    public Task<CallToolResult> ListCampParticipants(
        ClaimsPrincipal user,
        [Description("Id of the event.")] Guid campId,
        [Description("Only applications in this status: New, PendingCompletion, Approved, Rejected, Cancelled or Waitlisted.")] string? status = null,
        [Description("Only paid (true) or unpaid (false) applications.")] bool? isPaid = null,
        [Description("Only children of at least this age.")] int? minAge = null,
        [Description("Only children of at most this age.")] int? maxAge = null,
        [Description("Only applications submitted on or after this day (yyyy-MM-dd, the day in Prague).")] string? submittedFrom = null,
        [Description("Only applications submitted on or before this day (yyyy-MM-dd, the day in Prague, the whole day).")] string? submittedTo = null,
        [Description("concise (default) or full.")] string? detail = null,
        [Description("The nextCursor of the previous page.")] string? cursor = null,
        [Description("Page size, 1 to 50 (default 20).")] int? limit = null,
        CancellationToken cancellationToken = default) =>
        host.RunAsync(user, async caller =>
        {
            var (page, pageSize, pagingError) = McpPaging.Resolve(cursor, limit);
            var (full, detailError) = McpDetail.Parse(detail);
            var (from, fromError) = McpToolHost.ParseSubmissionDay(submittedFrom, "submittedFrom", endOfDay: false);
            var (to, toError) = McpToolHost.ParseSubmissionDay(submittedTo, "submittedTo", endOfDay: true);
            if ((pagingError ?? detailError ?? fromError ?? toError ?? McpToolHost.CheckText(status, "status", 30)) is { } problem)
            {
                return McpToolResult.Error(problem);
            }

            var answer = await participants.GetParticipantsByCampIdAsync(campId, caller.UserId, caller.IsAdmin, status, from, to, minAge, maxAge, isPaid, page,
                pageSize, "createdAt", cancellationToken);
            return McpToolResult.From(answer, response => McpPaging.Of(response, p => new ParticipantView(p.ApplicationId, p.ChildFirstName, p.ChildLastName, p.Age,
                p.Gender, p.Status, p.IsPaid, full ? p.SubmittedAt : null, full ? p.ParentEmail : null, full ? p.ParentPhone : null, p.WaitlistPosition)));
        });

    [McpServerTool(Name = "list_camp_custom_fields", Title = "Vlastní pole akce", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(McpPage<CustomFieldDefinition>))]
    [Description("Lists the custom questions of an event (label, type, whether required, the options of a select). isSensitive=true means the answers to the question "
        + "are hidden from AI assistants unless the organizer allowed AI access to all data." + McpUntrusted.UserData)]
    [Authorize(Policy = McpPolicies.Read)]
    [Authorize(Policy = McpPolicies.ParentOrOrganizer)]
    public Task<CallToolResult> ListCampCustomFields(
        ClaimsPrincipal user,
        [Description("Id of the event.")] Guid campId,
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

            return McpToolResult.From(await customFields.GetByCampIdAsync(campId, caller.UserId, caller.IsAdmin, cancellationToken), list => McpPaging.Slice<CustomFieldDefinition>([.. list.Select(f =>
                new CustomFieldDefinition(f.Id, f.FieldType, f.Label, f.Description, f.IsRequired, f.IsSensitive, f.SortOrder,
                    f.Options?.Select(o => new FieldOption(o.Value, o.Label, o.IsActive)).ToArray()))], page, pageSize));
        });

    [McpServerTool(Name = "list_camp_required_documents", Title = "Požadované dokumenty akce", ReadOnly = true, Idempotent = true, Destructive = false,
        OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(McpPage<RequiredDocumentView>))]
    [Description("Lists the documents an event requires with the application (a medical certificate, a signed consent) and the file types accepted for each." + McpUntrusted.UserData)]
    [Authorize(Policy = McpPolicies.Read)]
    [Authorize(Policy = McpPolicies.ParentOrOrganizer)]
    public Task<CallToolResult> ListCampRequiredDocuments(
        ClaimsPrincipal user,
        [Description("Id of the event.")] Guid campId,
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

            return McpToolResult.From(await requiredDocuments.GetByCampIdAsync(campId, caller.UserId, caller.IsAdmin, cancellationToken), list => McpPaging.Slice<RequiredDocumentView>([.. list.Select(d =>
                new RequiredDocumentView(d.Id, d.Name, d.Description, d.DocumentType, d.SubmissionRequired, d.AllowedFileTypes, d.ValidityMonths, d.RequiresIssueDate, d.RequiresOriginal))], page, pageSize));
        });

    [McpServerTool(Name = "get_registration_readiness", Title = "Připravenost k otevření přihlášek", ReadOnly = true, Idempotent = true, Destructive = false,
        OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(RegistrationReadiness))]
    [Description("Tells whether registration of an event can be opened and which conditions are not met (the privacy policy and the consent texts of the organizer). "
        + "Without campId it answers for a new event the organizer would create.")]
    [Authorize(Policy = McpPolicies.Read)]
    [Authorize(Policy = McpPolicies.Organizer)]
    public Task<CallToolResult> GetRegistrationReadiness(
        ClaimsPrincipal user, [Description("Id of the event; leave out for a new one.")] Guid? campId = null, CancellationToken cancellationToken = default) =>
        host.RunAsOrganizerAsync(user, async (caller, organizerId) =>
        {
            var answer = campId is { } id
                ? await camps.GetRegistrationReadinessAsync(id, caller.UserId, caller.IsAdmin, cancellationToken)
                : await camps.GetNewCampRegistrationReadinessAsync(organizerId, caller.UserId, caller.IsAdmin, cancellationToken);
            return McpToolResult.From(answer, r => new RegistrationReadiness(r.CanOpen, r.IsRegistrationOpen,
                [.. r.Conditions.Select(c => new ReadinessCondition(c.Condition, c.IsMet, c.Message))]));
        }, cancellationToken);

    [McpServerTool(Name = "get_camp_email_templates", Title = "E-mailové šablony akce", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(CampEmailTemplates))]
    [Description("Returns the e-mail templates an event sends (confirmation, approval, reminders): the list, or one template with its text and the variables it can "
        + "use when a templateCode is given. detail=full adds the HTML of the template." + McpUntrusted.UserData)]
    [Authorize(Policy = McpPolicies.Read)]
    [Authorize(Policy = McpPolicies.Organizer)]
    public Task<CallToolResult> GetCampEmailTemplates(
        ClaimsPrincipal user,
        [Description("Id of the event.")] Guid campId,
        [Description("Code of one template; leave out to list them all.")] string? templateCode = null,
        [Description("concise (default) or full.")] string? detail = null,
        CancellationToken cancellationToken = default) =>
        host.RunAsync(user, async caller =>
        {
            var (full, detailError) = McpDetail.Parse(detail);
            if ((detailError ?? McpToolHost.CheckText(templateCode, "templateCode", 60)) is { } problem)
            {
                return McpToolResult.Error(problem);
            }

            if (string.IsNullOrEmpty(templateCode))
            {
                return McpToolResult.From(await emailTemplates.GetAllAsync(campId, caller.UserId, caller.IsAdmin, cancellationToken),
                    list => new CampEmailTemplates([.. list.Select(t => new EmailTemplateBrief(t.Code, t.Name, t.Subject, t.HasCustomVersion))], null));
            }

            return McpToolResult.From(await emailTemplates.GetByCodeAsync(campId, templateCode, caller.UserId, caller.IsAdmin, cancellationToken),
                t => new CampEmailTemplates(null, new EmailTemplateDetail(t.Code, t.Name, t.Subject, t.TextBody, full ? t.Body : null, t.IsHtmlMode,
                    t.HasCustomVersion, t.AvailableVariables)));
        });

    [McpServerTool(Name = "preview_camp_email_template", Title = "Náhled e-mailové šablony", ReadOnly = true, Idempotent = true, Destructive = false,
        OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(EmailPreview))]
    [Description("Renders an e-mail template of an event the way it would be sent, with the data of an application when applicationId is given and with sample data "
        + "otherwise. Nothing is sent." + McpUntrusted.UserData)]
    [Authorize(Policy = McpPolicies.Read)]
    [Authorize(Policy = McpPolicies.Organizer)]
    public Task<CallToolResult> PreviewCampEmailTemplate(
        ClaimsPrincipal user,
        [Description("Id of the event.")] Guid campId,
        [Description("Code of the template.")] string templateCode,
        [Description("Id of an application of the event to fill in; leave out for sample data.")] Guid? applicationId = null,
        CancellationToken cancellationToken = default) =>
        host.RunAsync(user, async caller =>
            McpToolHost.CheckText(templateCode, "templateCode", 60) is { } problem
                ? McpToolResult.Error(problem)
                : McpToolResult.From(await emailTemplates.GetPreviewAsync(campId, templateCode, applicationId, caller.UserId, caller.IsAdmin, cancellationToken),
                    r => new EmailPreview(r.Subject, r.Body)));

    [McpServerTool(Name = "get_invoice_numbering", Title = "Číslování faktur", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(InvoiceNumberingView))]
    [Description("Returns how invoices are numbered: the template and the next number of the organizer, or of one event (which can have its own series) when campId "
        + "is given.")]
    [Authorize(Policy = McpPolicies.Read)]
    [Authorize(Policy = McpPolicies.Organizer)]
    public Task<CallToolResult> GetInvoiceNumbering(
        ClaimsPrincipal user,
        [Description("Id of the event; leave out for the organizer's series.")] Guid? campId = null,
        [Description("Year of the series of an event; the current one when left out.")] int? year = null,
        CancellationToken cancellationToken = default) =>
        host.RunAsOrganizerAsync(user, async (caller, organizerId) =>
        {
            if (campId is not { } id)
            {
                return McpToolResult.From(await numbering.GetForOrganizerAsync(organizerId, caller.UserId, caller.IsAdmin, cancellationToken),
                    n => new InvoiceNumberingView("organizer", n.Template, n.NextNumber, n.Year, null, null, null, null));
            }

            return McpToolResult.From(await numbering.GetForCampAsync(id, caller.UserId, caller.IsAdmin, year, cancellationToken),
                n => new InvoiceNumberingView("camp", n.OrganizerTemplate, n.OwnNextNumber, n.Year, n.OwnSeriesEnabled, n.EventCode, n.NextInvoiceNumber,
                    n.NextInvoiceNumberError));
        }, cancellationToken);

    [McpServerTool(Name = "list_camp_invoices", Title = "Faktury akce", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(McpPage<CampInvoiceView>))]
    [Description("Lists the invoices of one event of the organizer with their amounts, due dates and payment status. detail=full adds the payments of each invoice. "
        + "Returns one page; pass nextCursor as cursor to get the next one." + McpUntrusted.UserData)]
    [Authorize(Policy = McpPolicies.Read)]
    [Authorize(Policy = McpPolicies.Organizer)]
    public Task<CallToolResult> ListCampInvoices(
        ClaimsPrincipal user,
        [Description("Id of the event.")] Guid campId,
        [Description("Only invoices in this status: Draft, Issued, Sent, PartiallyPaid, Paid, Overdue or Cancelled.")] string? status = null,
        [Description("true: only invoices in the status Paid; false: every invoice that is not Paid, drafts, cancelled and partly paid ones included.")] bool? isPaid = null,
        [Description("Only invoices in the status Overdue, which the system sets when an unpaid invoice is past its due date (an invoice that became overdue a moment ago may not have it yet).")] bool overdueOnly = false,
        [Description("concise (default) or full.")] string? detail = null,
        [Description("The nextCursor of the previous page.")] string? cursor = null,
        [Description("Page size, 1 to 50 (default 20).")] int? limit = null,
        CancellationToken cancellationToken = default) =>
        host.RunAsync(user, async caller =>
        {
            var (page, pageSize, pagingError) = McpPaging.Resolve(cursor, limit);
            var (full, detailError) = McpDetail.Parse(detail);
            if ((pagingError ?? detailError ?? McpToolHost.CheckText(status, "status", 30)) is { } problem)
            {
                return McpToolResult.Error(problem);
            }

            var answer = await invoices.GetInvoicesByCampIdAsync(campId, caller.UserId, caller.IsAdmin, status, isPaid, overdueOnly, page, pageSize, "createdAt", cancellationToken);
            return McpToolResult.From(answer, response => McpPaging.Of(response, i => new CampInvoiceView(i.Id, i.InvoiceNumber, i.ApplicationId, i.ChildFirstName,
                i.ChildLastName, i.Amount, i.PaidAmount, i.AmountDue, i.Currency, i.DueDate, i.Status, i.IsGenerated, i.SentAt, i.PaidAt,
                full ? [.. i.Payments.Select(ApplicationTools.MapPayment)] : null)));
        });
}
