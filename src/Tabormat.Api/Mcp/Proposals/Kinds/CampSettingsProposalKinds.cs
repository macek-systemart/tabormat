using System.ComponentModel.DataAnnotations;
using System.Text.Json.Nodes;
using Tabormat.Application.Authorization;
using Tabormat.Application.Interfaces;
using Tabormat.Shared.DTOs;

namespace Tabormat.Api.Mcp.Proposals.Kinds;

/// <summary>An e-mail template of an event as a proposal states it; <c>Code</c> says which template (a selector, not a change).</summary>
public sealed class CampEmailTemplateDraft
{
    [Required]
    [StringLength(100, MinimumLength = 1)]
    public string Code { get; set; } = string.Empty;

    [Required]
    [StringLength(200, MinimumLength = 1)]
    public string Subject { get; set; } = string.Empty;

    [Required]
    [StringLength(10000, MinimumLength = 1)]
    public string Body { get; set; } = string.Empty;

    public bool IsHtmlMode { get; set; }
}

/// <summary>The text of an e-mail template of an event the assistant proposes (D-123): the subject and the body that parents receive, made by <see cref="ICampEmailTemplateService.UpsertAsync"/> (it cleans the HTML and checks the variables).</summary>
public sealed class CampEmailTemplateProposalKind(ICampEmailTemplateService templates, McpProposalOwnership ownership) : McpProposalKind<CampEmailTemplateDraft>
{
    public const string Code = "camp_email_template";

    public override string Kind => Code;

    public override string Title => "E-mailová šablona akce";

    public override string? TargetType => "Camp";

    public override IReadOnlyList<McpProposalField> Fields { get; } =
    [
        new("code", "Šablona", IsSelector: true),
        new("subject", "Předmět e-mailu", IsText: true),
        new("body", "Text e-mailu", IsHtml: true, HtmlModeField: "isHtmlMode"),
        new("isHtmlMode", "Text je HTML"),
    ];

    protected override async Task<(CampEmailTemplateDraft? Request, string? TargetName, string? Error, int StatusCode)> ReadAsync(
        Guid? targetId, JsonObject delta, Caller caller, CancellationToken cancellationToken)
    {
        var (camp, error, status) = await ownership.OwnCampAsync(targetId, caller, cancellationToken);
        if (camp is null)
        {
            return (null, null, error, status);
        }

        var code = delta["code"]?.GetValue<string>();
        if (string.IsNullOrWhiteSpace(code))
        {
            return (null, null, "Chybí šablona (code).", 400);
        }

        var (template, templateError, templateStatus) = await templates.GetByCodeAsync(camp.Id, code, caller.UserId, caller.IsAdmin, cancellationToken);
        return template is null
            ? (null, null, templateError, templateStatus)
            : (new CampEmailTemplateDraft
            {
                Code = template.Code,
                Subject = template.Subject,
                // The text of the template in its mode, as the editor of templates takes it: the HTML layout of the platform is the body of a template that is not customized, but its mode is the text.
                Body = template.IsHtmlMode ? template.Body : template.TextBody,
                IsHtmlMode = template.IsHtmlMode,
            }, $"{camp.Name}: {template.Name}", null, 200);
    }

    protected override async Task<(Guid? CreatedId, string? Error, int StatusCode)> WriteAsync(
        Guid? targetId, CampEmailTemplateDraft request, Caller caller, CancellationToken cancellationToken)
    {
        var upsert = new UpsertCampEmailTemplateRequest { Subject = request.Subject, Body = request.Body, IsHtmlMode = request.IsHtmlMode };
        var (response, error, status) = await templates.UpsertAsync(targetId!.Value, request.Code, caller.UserId, caller.IsAdmin, upsert, cancellationToken);
        return response is null ? (null, error, status) : (null, null, 200);
    }

    public override string? LinkOf(Guid? targetId, Guid? createdId) => targetId is { } id ? $"/organizer/camps/{id}?tab=email-templates" : null;
}

/// <summary>The own series of invoice numbers of an event the assistant proposes (D-123, D-121): the template, the next number and the code of the event stand in every invoice of the event, so they are written only by the click.</summary>
public sealed class CampInvoiceNumberingProposalKind(IInvoiceNumberingService numbering, McpProposalOwnership ownership) : McpProposalKind<UpdateCampInvoiceNumberingRequest>
{
    public const string Code = "camp_invoice_numbering";

    public override string Kind => Code;

    public override string Title => "Číslování faktur akce";

    /// <summary>The numbers of invoices: a person always decides, even with the automatic use of proposals on.</summary>
    public override bool AutoApplicable => false;

    public override string? TargetType => "Camp";

    public override IReadOnlyList<McpProposalField> Fields { get; } =
    [
        new("ownSeriesEnabled", "Vlastní číselná řada akce"),
        new("template", "Šablona čísla faktury"),
        new("nextNumber", "Příští pořadové číslo"),
        new("eventCode", "Kód akce"),
    ];

    protected override async Task<(UpdateCampInvoiceNumberingRequest? Request, string? TargetName, string? Error, int StatusCode)> ReadAsync(
        Guid? targetId, JsonObject delta, Caller caller, CancellationToken cancellationToken)
    {
        var (camp, error, status) = await ownership.OwnCampAsync(targetId, caller, cancellationToken);
        if (camp is null)
        {
            return (null, null, error, status);
        }

        var (current, numberingError, numberingStatus) = await numbering.GetForCampAsync(camp.Id, caller.UserId, caller.IsAdmin, null, cancellationToken);
        return current is null
            ? (null, null, numberingError, numberingStatus)
            : (new UpdateCampInvoiceNumberingRequest
            {
                OwnSeriesEnabled = current.OwnSeriesEnabled,
                Template = current.OwnTemplate,
                NextNumber = current.OwnNextNumber,
                EventCode = current.EventCode,
            }, camp.Name, null, 200);
    }

    protected override async Task<(Guid? CreatedId, string? Error, int StatusCode)> WriteAsync(
        Guid? targetId, UpdateCampInvoiceNumberingRequest request, Caller caller, CancellationToken cancellationToken)
    {
        var (response, error, status) = await numbering.UpdateForCampAsync(targetId!.Value, caller.UserId, caller.IsAdmin, request, cancellationToken);
        return response is null ? (null, error, status) : (null, null, 200);
    }

    public override string? LinkOf(Guid? targetId, Guid? createdId) => targetId is { } id ? $"/organizer/camps/{id}?tab=invoices" : null;
}
