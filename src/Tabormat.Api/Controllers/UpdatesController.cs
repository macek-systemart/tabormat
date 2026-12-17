using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Tabormat.Api.ApiKeys;
using Tabormat.Api.Demo;
using Tabormat.Application.Authorization;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Services;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.Controllers;

/// <summary>
/// The update of the instance for its owner: what the last check of a new version found (the server asks <c>latest.json</c> itself, the browser never
/// does) and the deploy hook of Render. The admin reads the state (nothing of a tenant), only the owner starts the hook.
/// </summary>
[ApiController]
[Route("api/system/update")]
[Authorize(Policy = PolicyNames.RequireOrganizer)]
public class UpdatesController(IUpdateService updates, ICurrentUserService currentUser) : ControllerBase
{
    /// <summary>The state of the update: the running and the newest version, where the instance runs and whether the owner can start the deploy hook.</summary>
    [HttpGet]
    [ApiKeyAllowed(ApiKeyAccess.Read, "Dostupná aktualizace Tabormatu")]
    [ProducesResponseType(typeof(UpdateStatusResponse), StatusCodes.Status200OK)]
    public IActionResult GetUpdateStatus() => Ok(updates.GetStatus());

    /// <summary>
    /// Starts the deploy hook of Render (<c>Updates__RenderDeployHookUrl</c>): 204 once Render took it; the admin 403, a demo 403, no hook 409, a second
    /// start within 10 minutes 429, a hook that did not take it 502.
    /// </summary>
    [HttpPost("deploy-hook")]
    [DemoBlocked]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(StatusCodes.Status502BadGateway)]
    public async Task<IActionResult> TriggerDeployHook(CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId)
        {
            return Forbid();
        }

        var (started, error, statusCode) = await updates.TriggerDeployHookAsync(
            userId, currentUser.IsAdmin, ClientNetwork.PartitionKey(HttpContext.Connection.RemoteIpAddress), cancellationToken);
        return started ? NoContent() : this.ServiceError(error, statusCode);
    }
}
