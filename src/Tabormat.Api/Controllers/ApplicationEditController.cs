using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Tabormat.Api.ApiKeys;
using Tabormat.Application.Authorization;
using Tabormat.Application.Interfaces;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.Controllers;

/// <summary>
/// The changes of a sent application (D-143, D-144): what the parent may change now and until when, the history of the changes, and the deadline of the event. The routes stay under
/// <c>api/Applications</c> and <c>api/Camps</c> like the rest of the application and the event (contract, D-037).
/// </summary>
[ApiController]
public class ApplicationEditController(IApplicationEditService edit, IApplicationChangeLogService changeLog, ICurrentUserService currentUser) : ControllerBase
{
    [AllowTeam]
    [HttpGet("api/Applications/{applicationId}/edit-state")]
    [ApiKeyAllowed(ApiKeyAccess.Read, "Co smí rodič v přihlášce upravit")]
    [Authorize]
    [ProducesResponseType(typeof(ApplicationEditStateResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetApplicationEditState(Guid applicationId, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId)
        {
            return Forbid();
        }

        var (response, error, statusCode) = await edit.GetEditStateAsync(applicationId, userId, currentUser.IsAdmin, cancellationToken);
        return response is null ? this.ServiceError(error, statusCode) : Ok(response);
    }

    [AllowTeam]
    [HttpGet("api/Applications/{applicationId}/change-log")]
    [ApiKeyAllowed(ApiKeyAccess.Read, "Historie změn přihlášky")]
    [Authorize]
    [ProducesResponseType(typeof(List<ApplicationChangeLogItemResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetApplicationChangeLog(Guid applicationId, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId)
        {
            return Forbid();
        }

        var (items, error, statusCode) = await changeLog.ListAsync(
            applicationId, userId, currentUser.IsAdmin, hideSensitive: ApiKeyAuth.HidesSensitiveData(User), cancellationToken: cancellationToken);
        return items is null ? this.ServiceError(error, statusCode) : Ok(items);
    }

    [AllowTeam]
    [HttpGet("api/Camps/{campId}/parent-edit-deadline")]
    [ApiKeyAllowed(ApiKeyAccess.Read, "Do kdy smí rodiče upravovat přihlášky")]
    [Authorize(Policy = PolicyNames.RequireOrganizer)]
    [ProducesResponseType(typeof(ParentEditDeadlineResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetParentEditDeadline(Guid campId, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId)
        {
            return Forbid();
        }

        var (response, error, statusCode) = await edit.GetDeadlineAsync(campId, userId, currentUser.IsAdmin, cancellationToken);
        return response is null ? this.ServiceError(error, statusCode) : Ok(response);
    }

    [AllowTeam]
    [HttpPut("api/Camps/{campId}/parent-edit-deadline")]
    [ApiKeyAllowed(ApiKeyAccess.Write, "Upravit, do kdy smí rodiče upravovat přihlášky")]
    [Authorize(Policy = PolicyNames.RequireOrganizer)]
    [ProducesResponseType(typeof(ParentEditDeadlineResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> UpdateParentEditDeadline(Guid campId, [FromBody] UpdateParentEditDeadlineRequest request, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId)
        {
            return Forbid();
        }

        var (response, error, statusCode) = await edit.SetDeadlineAsync(campId, userId, currentUser.IsAdmin, request, cancellationToken);
        return response is null ? this.ServiceError(error, statusCode) : Ok(response);
    }
}
