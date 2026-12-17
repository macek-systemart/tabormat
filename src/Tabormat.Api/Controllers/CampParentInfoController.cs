using Tabormat.Api.ApiKeys;
using Tabormat.Application.Authorization;
using Tabormat.Shared.DTOs;
using Tabormat.Application.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.Controllers;

/// <summary>
/// Informace pro rodiče u akce (D-123): co s sebou, kdy a kam přijet, kontakt během akce. Pořadatel je píše vlastním endpointem (ne přes celé PUT akce, které by přepsalo souběžné změny),
/// rodič s živou odeslanou přihláškou je čte.
/// </summary>
/// <remarks>Routa zůstává pod <c>api/Camps</c> jako ostatní části akce (kontrakt, D-037).</remarks>
[ApiController]
[Route("api/Camps")]
public class CampParentInfoController(ICampParentInfoService parentInfo, ICurrentUserService currentUser) : ControllerBase
{
    [HttpGet("{campId}/parent-info")]
    [ApiKeyAllowed(ApiKeyAccess.Read, "Informace pro rodiče u akce")]
    [Authorize]
    [ProducesResponseType(typeof(CampParentInfoResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetParentInfo(Guid campId, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId)
        {
            return Forbid();
        }

        var (response, error, statusCode) = await parentInfo.GetAsync(campId, userId, currentUser.IsAdmin, cancellationToken);
        return response is null ? this.ServiceError(error, statusCode) : Ok(response);
    }

    [HttpPut("{campId}/parent-info")]
    [ApiKeyAllowed(ApiKeyAccess.Write, "Upravit informace pro rodiče u akce")]
    [Authorize(Policy = PolicyNames.RequireOrganizer)]
    [ProducesResponseType(typeof(CampParentInfoResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> UpdateParentInfo(Guid campId, [FromBody] UpdateCampParentInfoRequest request, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return BadRequest(ModelState);
        }

        if (currentUser.UserId is not { } userId)
        {
            return Forbid();
        }

        var (response, error, statusCode) = await parentInfo.UpdateAsync(campId, userId, currentUser.IsAdmin, request, cancellationToken);
        return response is null ? this.ServiceError(error, statusCode) : Ok(response);
    }
}
