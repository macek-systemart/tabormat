using Tabormat.Api.ApiKeys;
using Tabormat.Application.Authorization;
using Tabormat.Shared.DTOs;
using Tabormat.Application.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.Controllers;

/// <summary>Faktury tábora: seznam a hromadné vystavení faktur k přihláškám.</summary>
/// <remarks>Routy zůstávají pod <c>api/Camps</c> beze změny (kontrakt, D-037); odděleno z <c>CampsController</c> (audit A10).</remarks>
[ApiController]
[Route("api/Camps")]
public class CampInvoicesController : ControllerBase
{
    private readonly IInvoiceQueryService _invoiceQueryService;
    private readonly IInvoiceIssuingService _invoiceIssuingService;
    private readonly IInvoiceNumberingService _invoiceNumberingService;
    private readonly ICurrentUserService _currentUserService;

    public CampInvoicesController(
        IInvoiceQueryService invoiceQueryService,
        IInvoiceIssuingService invoiceIssuingService,
        IInvoiceNumberingService invoiceNumberingService,
        ICurrentUserService currentUserService)
    {
        _invoiceQueryService = invoiceQueryService;
        _invoiceIssuingService = invoiceIssuingService;
        _invoiceNumberingService = invoiceNumberingService;
        _currentUserService = currentUserService;
    }

    [HttpGet("{campId}/invoices")]
    [ApiKeyAllowed(ApiKeyAccess.Read, "Faktury akce")]
    [Authorize(Policy = PolicyNames.RequireOrganizer)]
    [ProducesResponseType(typeof(PaginatedResponse<CampInvoiceListItemResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetInvoices(
        Guid campId,
        [FromQuery] string? status = null,
        [FromQuery] bool? isPaid = null,
        [FromQuery] bool overdueOnly = false,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 10,
        [FromQuery] string sortBy = "createdAt",
        CancellationToken cancellationToken = default)
    {
        var userId = _currentUserService.UserId;
        if (userId is null)
        {
            return Forbid();
        }

        var isAdmin = _currentUserService.IsAdmin;

        var (response, error, statusCode) = await _invoiceQueryService.GetInvoicesByCampIdAsync(
            campId, userId.Value, isAdmin, status, isPaid, overdueOnly, page, pageSize, sortBy, cancellationToken);

        if (response is null)
        {
            return this.ServiceError(error, statusCode);
        }

        return Ok(response);
    }

    [HttpPost("{campId}/invoices/generate-bulk")]
    [ApiKeyAllowed(ApiKeyAccess.Write, "Vystavit faktury hromadně")]
    [Authorize(Policy = PolicyNames.RequireOrganizer)]
    [ProducesResponseType(typeof(BulkGenerateInvoiceResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> BulkGenerateInvoices(
        Guid campId,
        [FromBody] BulkGenerateInvoiceRequest request,
        CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return BadRequest(ModelState);
        }

        var userId = _currentUserService.UserId;
        if (userId is null)
        {
            return Forbid();
        }

        var isAdmin = _currentUserService.IsAdmin;

        var (response, error, statusCode) = await _invoiceIssuingService.GenerateBulkInvoicesAsync(
            campId, userId.Value, isAdmin, request, cancellationToken);

        if (response is null)
        {
            return this.ServiceError(error, statusCode);
        }

        return Ok(response);
    }

    /// <summary>
    /// Numbering of the camp's invoices (D-054): own series, event code and the number the next generated invoice gets in
    /// the year (default the current year in Prague; the dialogs pass the year of the chosen issue date). The admin reads.
    /// </summary>
    [HttpGet("{campId}/invoice-numbering")]
    [ApiKeyAllowed(ApiKeyAccess.Read, "Číselná řada faktur akce")]
    [Authorize(Policy = PolicyNames.RequireOrganizer)]
    [ProducesResponseType(typeof(CampInvoiceNumberingResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetCampInvoiceNumbering(Guid campId, [FromQuery] int? year = null, CancellationToken cancellationToken = default)
    {
        var userId = _currentUserService.UserId;
        if (userId is null)
        {
            return Forbid();
        }

        var (response, error, statusCode) = await _invoiceNumberingService.GetForCampAsync(
            campId, userId.Value, _currentUserService.IsAdmin, year, cancellationToken);

        return response is null ? this.ServiceError(error, statusCode) : Ok(response);
    }

    /// <summary>
    /// Sets the camp's own invoice series and event code (D-054): 400 for an invalid template, code or number, 409 when the
    /// next number would repeat an issued invoice.
    /// </summary>
    [HttpPut("{campId}/invoice-numbering")]
    [ApiKeyAllowed(ApiKeyAccess.Write, "Upravit číselnou řadu faktur akce")]
    [Authorize(Policy = PolicyNames.RequireOrganizer)]
    [ProducesResponseType(typeof(CampInvoiceNumberingResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> UpdateCampInvoiceNumbering(
        Guid campId,
        [FromBody] UpdateCampInvoiceNumberingRequest request,
        CancellationToken cancellationToken)
    {
        var userId = _currentUserService.UserId;
        if (userId is null)
        {
            return Forbid();
        }

        var (response, error, statusCode) = await _invoiceNumberingService.UpdateForCampAsync(
            campId, userId.Value, _currentUserService.IsAdmin, request, cancellationToken);

        return response is null ? this.ServiceError(error, statusCode) : Ok(response);
    }
}
