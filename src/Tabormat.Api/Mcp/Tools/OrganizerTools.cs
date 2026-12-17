using System.ComponentModel;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Tabormat.Application.Interfaces;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.Mcp.Tools;

/// <summary>How the parent pays an invoice: the bank account as text (it is printed on the invoice) and whether a QR code exists.</summary>
public sealed record PaymentInstructionsView([property: McpVerbatim] string? BankAccount, [property: McpVerbatim] string? Iban, bool QrAvailable);

/// <summary>One invoice. The address of its file is not here: a document is fetched with a signed link (<c>get_invoice_document_link</c>).</summary>
public sealed record InvoiceView(Guid Id, Guid ApplicationId, [property: McpVerbatim] string InvoiceNumber, InvoiceStatus Status, bool IsGenerated, decimal Amount, decimal PaidAmount,
    decimal AmountDue, string Currency, DateTime DueDate, [property: McpVerbatim] string? VariableSymbol, DateTime? IssuedAt, DateTime? SentAt, DateTime? PaidAt, DateTime? CancelledAt,
    int ReminderCount, DateTime? LastReminderSentAt, PaymentInstructionsView? PaymentInstructions, string? CancelReason, IReadOnlyList<PaymentSummary>? Payments);

/// <summary>An unpaid invoice of the organizer.</summary>
public sealed record UnpaidInvoiceView(Guid InvoiceId, [property: McpVerbatim] string InvoiceNumber, Guid ApplicationId, Guid CampId, string CampName, string? ChildFirstName,
    string? ChildLastName, decimal Amount, decimal PaidAmount, decimal AmountDue, string Currency, DateTime DueDate, InvoiceStatus Status, DateTime? SentAt);

/// <summary>The billing details of an organizer, as they are printed on its invoices.</summary>
public sealed record BillingView(string BillingName, string? Ico, string? Dic, string Street, string City, string PostalCode, string Country, [property: McpVerbatim] string? BankAccount,
    bool IsVatPayer);

/// <summary>The profile of the organizer.</summary>
public sealed record OrganizerProfileView(Guid OrganizerId, string OrganizationName, string? ShortName, string? Website, string ContactEmail, string? ContactPhone,
    bool IsVatPayer, BillingView? Billing);

/// <summary>
/// The numbers of the organizer's dashboard. <c>WaitlistedWithFreePlace</c> is how many waiting applications (substitutes) have a free place to be offered in their event, in
/// <c>CampsWithFreePlaceForWaitlist</c> events (<c>WaitlistCampId</c> when it is one).
/// </summary>
public sealed record OrganizerDashboardView(int TotalCamps, int ActiveCamps, int TotalApplications, int PendingApplications, int PendingDocuments, int UnpaidInvoices,
    int WaitlistedWithFreePlace, int CampsWithFreePlaceForWaitlist, Guid? WaitlistCampId);

/// <summary>A submitted application of one of the organizer's events.</summary>
public sealed record OrganizerApplicationView(Guid ApplicationId, Guid CampId, string CampName, string? ChildFirstName, string? ChildLastName, ApplicationStatus Status,
    DateTime? SubmittedAt);

/// <summary>A document uploaded for an application that waits for the organizer's review (the name; the content is the matter of <c>get_file_content</c>).</summary>
public sealed record PendingDocumentView(Guid DocumentId, Guid ApplicationId, Guid CampId, string CampName, string? ChildFirstName, string? ChildLastName,
    string DocumentName, DateTime UploadedAt, ApplicationStatus ApplicationStatus);

/// <summary>A privacy policy text with its version.</summary>
public sealed record PrivacyPolicyView(string Content, int Version, DateTime? UpdatedAt);

/// <summary>The signature that ends the organizer's e-mails. <c>IncludeEventBlock</c> is null for the default signature built from the profile (it is a setting of the saved one).</summary>
public sealed record EmailSignatureView(string Html, bool IsDefault, bool? IncludeEventBlock);

/// <summary>
/// The organizer's own things (D-113): the profile and the dashboard, what needs attention (applications, documents to review, unpaid invoices), the privacy
/// policy and the signature. For organizers only: the organizer is always the user of the grant.
/// </summary>
[McpServerToolType]
public sealed class OrganizerTools(
    IOrganizerService organizerService, IOrganizerOverviewService overview, IOrganizerPrivacyPolicyService privacyPolicies,
    IOrganizerSignatureService signatures, IInvoiceQueryService invoices, McpToolHost host)
{
    [McpServerTool(Name = "get_invoice", Title = "Detail faktury", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(InvoiceView))]
    [Description("Returns one invoice: number, status, amounts, due date, variable symbol and how to pay it. Only the parent of the application and the organizer of the "
        + "event can read it. detail=full adds the payments and the cancellation reason. To get the PDF use get_invoice_document_link." + McpUntrusted.UserData)]
    [Authorize(Policy = McpPolicies.Read)]
    public Task<CallToolResult> GetInvoice(
        ClaimsPrincipal user,
        [Description("Id of the invoice.")] Guid invoiceId,
        [Description("concise (default) or full.")] string? detail = null,
        CancellationToken cancellationToken = default) =>
        host.RunAsync(user, async caller =>
        {
            var (full, detailError) = McpDetail.Parse(detail);
            if (detailError is not null)
            {
                return McpToolResult.Error(detailError);
            }

            var answer = await invoices.GetInvoiceDetailAsync(invoiceId, caller.UserId, caller.IsAdmin, cancellationToken);
            return McpToolResult.From(answer, i => new InvoiceView(i.Id, i.ApplicationId, i.InvoiceNumber, i.Status, i.IsGenerated, i.Amount, i.PaidAmount, i.AmountDue,
                i.Currency, i.DueDate, i.VariableSymbol, i.IssuedAt, i.SentAt, i.PaidAt, i.CancelledAt, i.ReminderCount, i.LastReminderSentAt,
                i.PaymentInstructions is null ? null : new PaymentInstructionsView(i.PaymentInstructions.BankAccount, i.PaymentInstructions.Iban, i.PaymentInstructions.QrAvailable),
                full ? i.CancelReason : null, full ? [.. i.Payments.Select(ApplicationTools.MapPayment)] : null));
        });

    [McpServerTool(Name = "list_unpaid_invoices", Title = "Nezaplacené faktury", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(McpPage<UnpaidInvoiceView>))]
    [Description("Lists the unpaid invoices of all events of the organizer (or of one event), the oldest due date first. Returns one page; pass nextCursor as cursor to "
        + "get the next one." + McpUntrusted.UserData)]
    [Authorize(Policy = McpPolicies.Read)]
    [Authorize(Policy = McpPolicies.Organizer)]
    public Task<CallToolResult> ListUnpaidInvoices(
        ClaimsPrincipal user,
        [Description("Only invoices of this event.")] Guid? campId = null,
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

            var answer = await overview.GetUnpaidInvoicesAsync(organizerId, caller.UserId, caller.IsAdmin, campId, page, pageSize, null, cancellationToken);
            return McpToolResult.From(answer, response => McpPaging.Of(response, i => new UnpaidInvoiceView(i.InvoiceId, i.InvoiceNumber, i.ApplicationId, i.CampId,
                i.CampName, i.ChildFirstName, i.ChildLastName, i.Amount, i.PaidAmount, i.AmountDue, i.Currency, i.DueDate, i.Status, i.SentAt)));
        }, cancellationToken);

    [McpServerTool(Name = "get_organizer_profile", Title = "Profil pořadatele", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(OrganizerProfileView))]
    [Description("Returns the profile of the organizer: name, contacts, whether it pays VAT and the billing details printed on its invoices." + McpUntrusted.UserData)]
    [Authorize(Policy = McpPolicies.Read)]
    [Authorize(Policy = McpPolicies.Organizer)]
    public Task<CallToolResult> GetOrganizerProfile(ClaimsPrincipal user, CancellationToken cancellationToken) =>
        host.RunAsOrganizerAsync(user, async (caller, organizerId) => McpToolResult.From(
            await organizerService.GetOrganizerProfileAsync(organizerId, caller.UserId, caller.IsAdmin, cancellationToken),
            p => new OrganizerProfileView(p.OrganizerId, p.OrganizationName, p.ShortName, p.Website, p.ContactEmail, p.ContactPhone, p.IsVatPayer,
                p.BillingInfo is null ? null : new BillingView(p.BillingInfo.BillingName, p.BillingInfo.ICO, p.BillingInfo.DIC, p.BillingInfo.Street, p.BillingInfo.City,
                    p.BillingInfo.PostalCode, p.BillingInfo.Country, p.BillingInfo.BankAccount, p.BillingInfo.IsVatPayer))), cancellationToken);

    [McpServerTool(Name = "get_organizer_dashboard", Title = "Přehled pořadatele", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(OrganizerDashboardView))]
    [Description("Returns the numbers of the organizer's dashboard: events, applications waiting for a decision, documents waiting for review, unpaid invoices and the substitutes who wait "
        + "for a place that is free (list_waitlist shows them).")]
    [Authorize(Policy = McpPolicies.Read)]
    [Authorize(Policy = McpPolicies.Organizer)]
    public Task<CallToolResult> GetOrganizerDashboard(ClaimsPrincipal user, CancellationToken cancellationToken) =>
        host.RunAsOrganizerAsync(user, async (caller, organizerId) => McpToolResult.From(
            await organizerService.GetDashboardAsync(organizerId, caller.UserId, caller.IsAdmin, cancellationToken),
            d => new OrganizerDashboardView(d.TotalCamps, d.ActiveCamps, d.TotalApplications, d.PendingApplications, d.PendingDocuments, d.UnpaidInvoices,
                d.WaitlistedWithFreePlace, d.CampsWithFreePlaceForWaitlist, d.WaitlistCampId)), cancellationToken);

    [McpServerTool(Name = "list_organizer_applications", Title = "Přihlášky pořadatele", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(McpPage<OrganizerApplicationView>))]
    [Description("Lists the submitted applications to all events of the organizer (or to one event), newest first. Returns one page; pass nextCursor as cursor to get "
        + "the next one." + McpUntrusted.UserData)]
    [Authorize(Policy = McpPolicies.Read)]
    [Authorize(Policy = McpPolicies.Organizer)]
    public Task<CallToolResult> ListOrganizerApplications(
        ClaimsPrincipal user,
        [Description("Only applications in these statuses, comma separated: New, PendingCompletion, Approved, Rejected, Cancelled, Waitlisted. All when left out.")] string? status = null,
        [Description("Only applications to this event.")] Guid? campId = null,
        [Description("The nextCursor of the previous page.")] string? cursor = null,
        [Description("Page size, 1 to 50 (default 20).")] int? limit = null,
        CancellationToken cancellationToken = default) =>
        host.RunAsOrganizerAsync(user, async (caller, organizerId) =>
        {
            var (page, pageSize, error) = McpPaging.Resolve(cursor, limit);
            if ((error ?? McpToolHost.CheckText(status, "status", 100)) is { } problem)
            {
                return McpToolResult.Error(problem);
            }

            var answer = await overview.GetApplicationsAsync(organizerId, caller.UserId, caller.IsAdmin, status, campId, page, pageSize, null, cancellationToken);
            return McpToolResult.From(answer, response => McpPaging.Of(response, a => new OrganizerApplicationView(a.ApplicationId, a.CampId, a.CampName,
                a.ChildFirstName, a.ChildLastName, a.Status, a.SubmittedAt)));
        }, cancellationToken);

    [McpServerTool(Name = "list_pending_documents", Title = "Dokumenty ke kontrole", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(McpPage<PendingDocumentView>))]
    [Description("Lists the documents parents uploaded that wait for the organizer's review, the longest waiting first: which application, which document, when. "
        + "The contents are not part of the list; get_file_content reads one file. Returns one page; pass nextCursor as cursor to get the next one." + McpUntrusted.UserData)]
    [Authorize(Policy = McpPolicies.Read)]
    [Authorize(Policy = McpPolicies.Organizer)]
    public Task<CallToolResult> ListPendingDocuments(
        ClaimsPrincipal user,
        [Description("Only documents of this event.")] Guid? campId = null,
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

            var answer = await overview.GetPendingDocumentsAsync(organizerId, caller.UserId, caller.IsAdmin, campId, page, pageSize, null, cancellationToken);
            return McpToolResult.From(answer, response => McpPaging.Of(response, d => new PendingDocumentView(d.DocumentId, d.ApplicationId, d.CampId, d.CampName,
                d.ChildFirstName, d.ChildLastName, d.DocumentName, d.UploadedAt, d.ApplicationStatus)));
        }, cancellationToken);

    [McpServerTool(Name = "get_organizer_privacy_policy", Title = "Zásady ochrany osobních údajů pořadatele", ReadOnly = true, Idempotent = true, Destructive = false,
        OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(PrivacyPolicyView))]
    [Description("Returns the privacy policy of the organizer (the one parents consent to) with its version; empty with version 0 while the organizer has written none "
        + "(Tabormat ships no wording)." + McpUntrusted.UserData)]
    [Authorize(Policy = McpPolicies.Read)]
    [Authorize(Policy = McpPolicies.Organizer)]
    public Task<CallToolResult> GetOrganizerPrivacyPolicy(ClaimsPrincipal user, CancellationToken cancellationToken = default) =>
        host.RunAsOrganizerAsync(user, async (caller, organizerId) =>
            McpToolResult.From(await privacyPolicies.GetAsync(organizerId, caller.UserId, caller.IsAdmin, cancellationToken),
                p => new PrivacyPolicyView(p.Content, p.Version, p.UpdatedAt)), cancellationToken);

    [McpServerTool(Name = "get_email_signature", Title = "E-mailový podpis", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(EmailSignatureView))]
    [Description("Returns the signature that ends the e-mails the organizer sends from Tabormat (HTML), whether it is the default one and whether it carries a block "
        + "about the event. With useDefault=true it returns the default signature as it is built now from the profile and the billing details instead of the saved one." + McpUntrusted.UserData)]
    [Authorize(Policy = McpPolicies.Read)]
    [Authorize(Policy = McpPolicies.Organizer)]
    public Task<CallToolResult> GetEmailSignature(
        ClaimsPrincipal user, [Description("Return the default signature instead of the saved one.")] bool useDefault = false, CancellationToken cancellationToken = default) =>
        host.RunAsOrganizerAsync(user, async (caller, organizerId) => useDefault
            ? McpToolResult.From(await signatures.GetDefaultAsync(organizerId, caller.UserId, caller.IsAdmin, cancellationToken), d => new EmailSignatureView(d.Html, true, null))
            : McpToolResult.From(await signatures.GetAsync(organizerId, caller.UserId, caller.IsAdmin, cancellationToken),
                s => new EmailSignatureView(s.Html, s.IsDefault, s.IncludeEventBlock)), cancellationToken);
}
