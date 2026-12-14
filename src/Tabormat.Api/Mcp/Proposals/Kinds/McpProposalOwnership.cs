using Tabormat.Application.Authorization;
using Tabormat.Application.Interfaces;
using Tabormat.Shared.DTOs;

namespace Tabormat.Api.Mcp.Proposals.Kinds;

/// <summary>
/// Who may be the target of a proposal (D-123): the read of an event, an organizer or an invoice that a kind needs for the present state is open to more people than the owner (the detail of an
/// event is public), so the kinds ask here and a target of somebody else is a 404 that says nothing about its existence. The write at the click is refused to anybody but the owner by the service
/// of the REST call as well; this is the first fence, so that nobody learns what a foreign target holds from a proposal.
/// </summary>
public sealed class McpProposalOwnership(ICampService camps, IOrganizerRepository organizers, IOrganizerService organizerService, IInvoiceQueryService invoices)
{
    public const string CampNotFound = "Akce nenalezena.";

    public const string OrganizerNotFound = "Organizace nenalezena.";

    public const string InvoiceNotFound = "Faktura nenalezena.";

    /// <summary>The detail of an event of the caller; an event of another organizer is a 404, an admin reads any.</summary>
    public async Task<(CampDetailResponse? Camp, string? Error, int StatusCode)> OwnCampAsync(Guid? campId, Caller caller, CancellationToken cancellationToken)
    {
        if (campId is not { } id)
        {
            return (null, "Chybí akce.", 400);
        }

        var (detail, error, status) = await camps.GetCampDetailAsync(id, caller.UserId, caller.IsAdmin, cancellationToken);
        if (detail is null)
        {
            return (null, error, status == 403 ? 404 : status);
        }

        if (caller.IsAdmin)
        {
            return (detail, null, 200);
        }

        var organizer = await organizers.GetByUserIdAsync(caller.UserId, cancellationToken);
        return organizer is not null && organizer.Id == detail.OrganizerId ? (detail, null, 200) : (null, CampNotFound, 404);
    }

    /// <summary>The profile of an organizer of the caller; the profile of another is a 404.</summary>
    public async Task<(OrganizerProfileResponse? Profile, string? Error, int StatusCode)> OwnOrganizerAsync(Guid? organizerId, Caller caller, CancellationToken cancellationToken)
    {
        if (organizerId is not { } id)
        {
            return (null, "Chybí organizace.", 400);
        }

        var (profile, error, status) = await organizerService.GetOrganizerProfileAsync(id, caller.UserId, caller.IsAdmin, cancellationToken);
        return profile is null ? (null, status == 403 ? OrganizerNotFound : error, status == 403 ? 404 : status) : (profile, null, 200);
    }

    /// <summary>An invoice of an event of the caller; the invoice of another organizer (or one that is a parent's own) is a 404.</summary>
    public async Task<(InvoiceDetailResponse? Invoice, string? Error, int StatusCode)> OwnInvoiceAsync(Guid? invoiceId, Caller caller, CancellationToken cancellationToken)
    {
        if (invoiceId is not { } id)
        {
            return (null, "Chybí faktura.", 400);
        }

        var (invoice, error, status) = await invoices.GetInvoiceDetailAsync(id, caller.UserId, caller.IsAdmin, cancellationToken);
        return invoice is null ? (null, status == 403 ? InvoiceNotFound : error, status == 403 ? 404 : status) : (invoice, null, 200);
    }
}
