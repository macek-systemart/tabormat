using Tabormat.Api.ApiKeys;
using Tabormat.Application.Authorization;
using Tabormat.Application.Interfaces;
using Tabormat.Shared.DTOs;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.Controllers;

/// <summary>
/// Přehledy pořadatele napříč všemi jeho tábory (B-032): přihlášky podle stavu, dokumenty ke kontrole a neuhrazené
/// faktury. Čte vlastník a admin (D-050); vlastnictví kontroluje služba.
/// </summary>
[ApiController]
[Route("api/organizers/{organizerId}")]
[Authorize(Policy = PolicyNames.RequireOrganizer)]
public class OrganizerOverviewsController : ControllerBase
{
    private readonly IOrganizerOverviewService _overviewService;
    private readonly ICurrentUserService _currentUserService;

    public OrganizerOverviewsController(IOrganizerOverviewService overviewService, ICurrentUserService currentUserService)
    {
        _overviewService = overviewService;
        _currentUserService = currentUserService;
    }

    /// <summary>
    /// Submitted applications of all the organizer's camps. <paramref name="status"/>: comma-separated status names
    /// (<c>New,PendingCompletion</c>), empty = all. <paramref name="sortBy"/>: <c>submittedAt</c>, <c>camp</c>, with
    /// <c>_desc</c> descending; newest first by default.
    /// </summary>
    [HttpGet("applications")]
    [ApiKeyAllowed(ApiKeyAccess.Read, "Přihlášky ze všech akcí")]
    [ProducesResponseType(typeof(PaginatedResponse<OrganizerApplicationListItemResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetOrganizerApplications(
        Guid organizerId,
        [FromQuery] string? status = null,
        [FromQuery] Guid? campId = null,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        [FromQuery] string? sortBy = null,
        CancellationToken cancellationToken = default)
    {
        var userId = _currentUserService.UserId;
        if (userId is null)
        {
            return Forbid();
        }

        var (response, error, statusCode) = await _overviewService.GetApplicationsAsync(
            organizerId, userId.Value, _currentUserService.IsAdmin, status, campId, page, pageSize, sortBy, cancellationToken);

        return response is null ? this.ServiceError(error, statusCode) : Ok(response);
    }

    /// <summary>
    /// Uploaded documents of submitted applications waiting for review (the dashboard tile "Dokumenty ke kontrole" and the
    /// queue of a camp's Dokumenty tab with <paramref name="campId"/>). <paramref name="sortBy"/>: <c>uploadedAt</c>,
    /// <c>camp</c>, with <c>_desc</c> descending; the longest waiting first by default.
    /// </summary>
    [HttpGet("pending-documents")]
    [ApiKeyAllowed(ApiKeyAccess.Read, "Dokumenty čekající na kontrolu")]
    [ProducesResponseType(typeof(PaginatedResponse<OrganizerPendingDocumentListItemResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetOrganizerPendingDocuments(
        Guid organizerId,
        [FromQuery] Guid? campId = null,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        [FromQuery] string? sortBy = null,
        CancellationToken cancellationToken = default)
    {
        var userId = _currentUserService.UserId;
        if (userId is null)
        {
            return Forbid();
        }

        var (response, error, statusCode) = await _overviewService.GetPendingDocumentsAsync(
            organizerId, userId.Value, _currentUserService.IsAdmin, campId, page, pageSize, sortBy, cancellationToken);

        return response is null ? this.ServiceError(error, statusCode) : Ok(response);
    }

    /// <summary>
    /// Invoices the parents still owe (the dashboard tile "Neuhrazené faktury"): issued, sent, partially paid (D-053) or
    /// overdue, without invoices of cancelled applications and of free events. <paramref name="sortBy"/>: <c>dueDate</c>, <c>camp</c>, with
    /// <c>_desc</c> descending; the earliest due first by default.
    /// </summary>
    [HttpGet("unpaid-invoices")]
    [ApiKeyAllowed(ApiKeyAccess.Read, "Neuhrazené faktury")]
    [ProducesResponseType(typeof(PaginatedResponse<OrganizerUnpaidInvoiceListItemResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetOrganizerUnpaidInvoices(
        Guid organizerId,
        [FromQuery] Guid? campId = null,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        [FromQuery] string? sortBy = null,
        CancellationToken cancellationToken = default)
    {
        var userId = _currentUserService.UserId;
        if (userId is null)
        {
            return Forbid();
        }

        var (response, error, statusCode) = await _overviewService.GetUnpaidInvoicesAsync(
            organizerId, userId.Value, _currentUserService.IsAdmin, campId, page, pageSize, sortBy, cancellationToken);

        return response is null ? this.ServiceError(error, statusCode) : Ok(response);
    }
}
