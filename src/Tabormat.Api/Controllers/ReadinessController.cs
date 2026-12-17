using Tabormat.Api.ApiKeys;
using Tabormat.Application.Authorization;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Tabormat.Api.Controllers;

/// <summary>
/// Připravenost přihlášek (D-124, W7): co ještě chybí u jedné přihlášky (rodič, pořadatel akce, admin), přehled přihlášek akce, které nejsou připravené (pořadatel), a počet takových přihlášek
/// u akcí, které brzy začínají (dlaždice přehledu). Jedna služba <see cref="IApplicationReadinessService"/> pro kartu rodiče, tabulku pořadatele i nástroje AI asistenta.
/// </summary>
[ApiController]
public class ReadinessController(IApplicationReadinessService readiness, ICurrentUserService currentUser) : ControllerBase
{
    [HttpGet("api/Applications/{applicationId}/readiness")]
    [ApiKeyAllowed(ApiKeyAccess.Read, "Co přihlášce chybí")]
    [Authorize]
    [ProducesResponseType(typeof(ApplicationReadinessResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetApplicationReadiness(Guid applicationId, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId)
        {
            return Forbid();
        }

        var (response, error, statusCode) = await readiness.GetApplicationReadinessAsync(applicationId, userId, currentUser.IsAdmin, cancellationToken);
        return response is null ? this.ServiceError(error, statusCode) : Ok(response);
    }

    /// <param name="campId">The event.</param>
    /// <param name="kinds">Only applications with an item of one of these kinds (comma separated names of <see cref="ReadinessItemKind"/>); all when empty.</param>
    /// <param name="status">Only applications in this status.</param>
    [HttpGet("api/Camps/{campId}/readiness")]
    [ApiKeyAllowed(ApiKeyAccess.Read, "Co přihláškám akce chybí")]
    [Authorize(Policy = PolicyNames.RequireOrganizer)]
    [ProducesResponseType(typeof(CampReadinessResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetCampReadiness(
        Guid campId,
        [FromQuery] string? kinds = null,
        [FromQuery] string? status = null,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken cancellationToken = default)
    {
        if (currentUser.UserId is not { } userId)
        {
            return Forbid();
        }

        var parsedKinds = new List<ReadinessItemKind>();
        foreach (var name in (kinds ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!Enum.TryParse<ReadinessItemKind>(name, true, out var kind) || !Enum.IsDefined(kind))
            {
                return BadRequest(new { error = "Neplatná hodnota filtru druhu položky." });
            }

            parsedKinds.Add(kind);
        }

        ApplicationStatus? statusFilter = null;
        if (!string.IsNullOrWhiteSpace(status))
        {
            if (!Enum.TryParse<ApplicationStatus>(status, true, out var parsed) || !Enum.IsDefined(parsed))
            {
                return BadRequest(new { error = "Neplatná hodnota filtru stavu." });
            }

            statusFilter = parsed;
        }

        var (response, error, statusCode) = await readiness.GetCampReadinessAsync(
            campId, userId, currentUser.IsAdmin, new CampReadinessQuery(parsedKinds, statusFilter, page, pageSize), cancellationToken);
        return response is null ? this.ServiceError(error, statusCode) : Ok(response);
    }

    [HttpGet("api/organizers/{organizerId}/readiness-soon")]
    [ApiKeyAllowed(ApiKeyAccess.Read, "Nedodělky u blížících se akcí")]
    [Authorize]
    [ProducesResponseType(typeof(ReadinessSoonResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetReadinessSoon(Guid organizerId, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId)
        {
            return Forbid();
        }

        var (response, error, statusCode) = await readiness.GetSoonAsync(organizerId, userId, currentUser.IsAdmin, cancellationToken);
        return response is null ? this.ServiceError(error, statusCode) : Ok(response);
    }
}
