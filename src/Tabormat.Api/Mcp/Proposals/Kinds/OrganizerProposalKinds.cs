using System.Text.Json.Nodes;
using Tabormat.Application.Authorization;
using Tabormat.Application.Interfaces;
using Tabormat.Shared.DTOs;

namespace Tabormat.Api.Mcp.Proposals.Kinds;

internal static class OrganizerProposalFields
{
    public static readonly IReadOnlyList<McpProposalField> Profile =
    [
        new("organizationName", "Název organizace"),
        new("shortName", "Zkrácený název"),
        new("website", "Web organizace"),
        new("contactEmail", "Kontaktní e-mail"),
        new("contactPhone", "Kontaktní telefon"),
    ];
}

/// <summary>A change of the profile of the organizer the assistant proposes (D-123): the name, the short name, the web and the contact that parents and the public read, made by <see cref="IOrganizerService.UpdateOrganizerProfileAsync"/>.</summary>
public sealed class OrganizerProfileProposalKind(IOrganizerService organizers, McpProposalOwnership ownership) : McpProposalKind<UpdateOrganizerRequest>
{
    public const string Code = "organizer_profile";

    public override string Kind => Code;

    public override string Title => "Změna profilu organizace";

    /// <summary>
    /// The web and the contact e-mail are what the guard of the texts allows (<see cref="McpTextAllowanceProvider"/>) and the name is the name of the instance in every account e-mail: a person
    /// always decides, even with the automatic use of proposals on, so the model never rewrites what it is judged by.
    /// </summary>
    public override bool AutoApplicable => false;

    public override string? TargetType => "Organizer";

    public override IReadOnlyList<McpProposalField> Fields => OrganizerProposalFields.Profile;

    protected override async Task<(UpdateOrganizerRequest? Request, string? TargetName, string? Error, int StatusCode)> ReadAsync(
        Guid? targetId, JsonObject delta, Caller caller, CancellationToken cancellationToken)
    {
        var (profile, error, status) = await ownership.OwnOrganizerAsync(targetId, caller, cancellationToken);
        return profile is null
            ? (null, null, error, status)
            : (new UpdateOrganizerRequest
            {
                OrganizationName = profile.OrganizationName,
                ShortName = profile.ShortName,
                Website = profile.Website,
                ContactEmail = profile.ContactEmail,
                ContactPhone = profile.ContactPhone,
            }, profile.OrganizationName, null, 200);
    }

    protected override async Task<(Guid? CreatedId, string? Error, int StatusCode)> WriteAsync(
        Guid? targetId, UpdateOrganizerRequest request, Caller caller, CancellationToken cancellationToken)
    {
        var (response, error, status) = await organizers.UpdateOrganizerProfileAsync(targetId!.Value, caller.UserId, caller.IsAdmin, request, cancellationToken);
        return response is null ? (null, error, status) : (null, null, 200);
    }

    public override string? LinkOf(Guid? targetId, Guid? createdId) => "/organizer/profile";
}

/// <summary>The signature of the e-mails of the organizer the assistant proposes (D-123): HTML that every e-mail to a parent ends with, made by <see cref="IOrganizerSignatureService.UpdateAsync"/> (it cleans the HTML).</summary>
public sealed class OrganizerSignatureProposalKind(IOrganizerSignatureService signatures, McpProposalOwnership ownership) : McpProposalKind<EmailSignatureRequest>
{
    public const string Code = "organizer_email_signature";

    public override string Kind => Code;

    public override string Title => "Podpis e-mailů";

    public override string? TargetType => "Organizer";

    public override IReadOnlyList<McpProposalField> Fields { get; } = [new("html", "Podpis e-mailů", IsHtml: true), new("includeEventBlock", "Přidat pod podpis blok o akci")];

    protected override async Task<(EmailSignatureRequest? Request, string? TargetName, string? Error, int StatusCode)> ReadAsync(
        Guid? targetId, JsonObject delta, Caller caller, CancellationToken cancellationToken)
    {
        var (profile, error, status) = await ownership.OwnOrganizerAsync(targetId, caller, cancellationToken);
        if (profile is null)
        {
            return (null, null, error, status);
        }

        var (signature, signatureError, signatureStatus) = await signatures.GetAsync(profile.OrganizerId, caller.UserId, caller.IsAdmin, cancellationToken);
        return signature is null
            ? (null, null, signatureError, signatureStatus)
            : (new EmailSignatureRequest { Html = signature.Html, IncludeEventBlock = signature.IncludeEventBlock }, profile.OrganizationName, null, 200);
    }

    protected override async Task<(Guid? CreatedId, string? Error, int StatusCode)> WriteAsync(
        Guid? targetId, EmailSignatureRequest request, Caller caller, CancellationToken cancellationToken)
    {
        var (response, error, status) = await signatures.UpdateAsync(targetId!.Value, caller.UserId, caller.IsAdmin, request, cancellationToken);
        return response is null ? (null, error, status) : (null, null, 200);
    }

    public override string? LinkOf(Guid? targetId, Guid? createdId) => "/organizer/mail-settings";
}

/// <summary>The template and the next number of the invoices of the organizer the assistant proposes (D-123, D-121): a number stands in the invoice, the e-mail and the PDF of every family, so it is written only by the click.</summary>
public sealed class OrganizerInvoiceNumberingProposalKind(IInvoiceNumberingService numbering, McpProposalOwnership ownership) : McpProposalKind<UpdateInvoiceNumberingRequest>
{
    public const string Code = "organizer_invoice_numbering";

    public override string Kind => Code;

    public override string Title => "Číslování faktur organizace";

    /// <summary>The numbers of invoices: a person always decides, even with the automatic use of proposals on.</summary>
    public override bool AutoApplicable => false;

    public override string? TargetType => "Organizer";

    public override IReadOnlyList<McpProposalField> Fields { get; } = [new("template", "Šablona čísla faktury"), new("nextNumber", "Příští pořadové číslo")];

    protected override async Task<(UpdateInvoiceNumberingRequest? Request, string? TargetName, string? Error, int StatusCode)> ReadAsync(
        Guid? targetId, JsonObject delta, Caller caller, CancellationToken cancellationToken)
    {
        var (profile, error, status) = await ownership.OwnOrganizerAsync(targetId, caller, cancellationToken);
        if (profile is null)
        {
            return (null, null, error, status);
        }

        var (current, numberingError, numberingStatus) = await numbering.GetForOrganizerAsync(profile.OrganizerId, caller.UserId, caller.IsAdmin, cancellationToken);
        return current is null
            ? (null, null, numberingError, numberingStatus)
            : (new UpdateInvoiceNumberingRequest { Template = current.Template, NextNumber = current.NextNumber }, profile.OrganizationName, null, 200);
    }

    protected override async Task<(Guid? CreatedId, string? Error, int StatusCode)> WriteAsync(
        Guid? targetId, UpdateInvoiceNumberingRequest request, Caller caller, CancellationToken cancellationToken)
    {
        var (response, error, status) = await numbering.UpdateForOrganizerAsync(targetId!.Value, caller.UserId, caller.IsAdmin, request, cancellationToken);
        return response is null ? (null, error, status) : (null, null, 200);
    }

    public override string? LinkOf(Guid? targetId, Guid? createdId) => "/organizer/profile";
}
