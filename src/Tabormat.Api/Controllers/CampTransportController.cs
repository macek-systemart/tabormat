using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Tabormat.Api.ApiKeys;
using Tabormat.Application.Authorization;
using Tabormat.Application.Interfaces;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.Controllers;

/// <summary>
/// The ways to get to an event and home from it (D-145): the organizer keeps the list, a parent picks from it in the application. The routes stay under <c>api/Camps</c> like the event
/// they belong to (contract, D-037); ownership is checked by the service.
/// </summary>
[ApiController]
[Route("api/Camps")]
public class CampTransportController(ICampTransportService transport, ITransportOverviewService overview, ICurrentUserService currentUser) : ControllerBase
{
    [AllowTeam]
    [HttpGet("{campId}/transport-options")]
    [ApiKeyAllowed(ApiKeyAccess.Read, "Možnosti dopravy akce")]
    [Authorize]
    [ProducesResponseType(typeof(List<TransportOptionResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetTransportOptions(Guid campId, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId)
        {
            return Forbid();
        }

        var (items, error, statusCode) = await transport.GetByCampIdAsync(campId, userId, currentUser.IsAdmin, cancellationToken);
        return items is null ? this.ServiceError(error, statusCode) : Ok(items);
    }

    [AllowTeam]
    [HttpPost("{campId}/transport-options")]
    [ApiKeyAllowed(ApiKeyAccess.Write, "Přidat možnost dopravy")]
    [Authorize(Policy = PolicyNames.RequireOrganizer)]
    [ProducesResponseType(typeof(TransportOptionResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> CreateTransportOption(Guid campId, [FromBody] CreateTransportOptionRequest request, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId)
        {
            return Forbid();
        }

        var (response, error, statusCode) = await transport.CreateAsync(campId, userId, currentUser.IsAdmin, request, cancellationToken);
        return response is null ? this.ServiceError(error, statusCode) : StatusCode(StatusCodes.Status201Created, response);
    }

    [AllowTeam]
    [HttpPut("{campId}/transport-options/{optionId}")]
    [ApiKeyAllowed(ApiKeyAccess.Write, "Upravit možnost dopravy")]
    [Authorize(Policy = PolicyNames.RequireOrganizer)]
    [ProducesResponseType(typeof(TransportOptionResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> UpdateTransportOption(Guid campId, Guid optionId, [FromBody] UpdateTransportOptionRequest request, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId)
        {
            return Forbid();
        }

        var (response, error, statusCode) = await transport.UpdateAsync(campId, optionId, userId, currentUser.IsAdmin, request, cancellationToken);
        return response is null ? this.ServiceError(error, statusCode) : Ok(response);
    }

    [AllowTeam]
    [HttpDelete("{campId}/transport-options/{optionId}")]
    [ApiKeyAllowed(ApiKeyAccess.Write, "Smazat možnost dopravy")]
    [Authorize(Policy = PolicyNames.RequireOrganizer)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> DeleteTransportOption(Guid campId, Guid optionId, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId)
        {
            return Forbid();
        }

        var (error, statusCode) = await transport.DeleteAsync(campId, optionId, userId, currentUser.IsAdmin, cancellationToken);
        return error is null ? NoContent() : this.ServiceError(error, statusCode);
    }

    /// <summary>Who comes how: the children of the live applications grouped by the way there and the way back (no note, no adults who may collect a child, D-146).</summary>
    [AllowTeam]
    [HttpGet("{campId}/transport-overview")]
    [ApiKeyAllowed(ApiKeyAccess.Read, "Přehled dopravy akce")]
    [Authorize(Policy = PolicyNames.RequireOrganizer)]
    [ProducesResponseType(typeof(TransportOverviewResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetTransportOverview(Guid campId, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId)
        {
            return Forbid();
        }

        var (response, error, statusCode) = await overview.GetAsync(campId, userId, currentUser.IsAdmin, cancellationToken);
        return response is null ? this.ServiceError(error, statusCode) : Ok(response);
    }

    /// <summary>The overview "Kdo jak přijede" as a PDF for the leaders.</summary>
    [HttpGet("{campId}/transport-overview/pdf")]
    [ApiKeyAllowed(ApiKeyAccess.Read, "Přehled dopravy akce v PDF")]
    [Authorize(Policy = PolicyNames.RequireOrganizer)]
    [ProducesResponseType(typeof(Stream), StatusCodes.Status200OK, "application/pdf")]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> DownloadTransportOverview(Guid campId, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId)
        {
            return Forbid();
        }

        var (pdf, error, statusCode) = await overview.GetPdfAsync(campId, userId, currentUser.IsAdmin, cancellationToken);
        return pdf is null ? this.ServiceError(error, statusCode) : File(pdf, "application/pdf", "kdo-jak-prijede.pdf");
    }
}
