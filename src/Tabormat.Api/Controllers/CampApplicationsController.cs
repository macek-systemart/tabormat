using Tabormat.Application.Authorization;
using Tabormat.Shared.DTOs;
using Tabormat.Application.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Tabormat.Api.Controllers;

/// <summary>Založení přihlášky rodičem k táboru; dál se vyplňuje a odesílá přes <c>api/applications</c>.</summary>
/// <remarks>Routy zůstávají pod <c>api/Camps</c> beze změny (kontrakt, D-037); odděleno z <c>CampsController</c> (audit A10).</remarks>
[ApiController]
[Route("api/Camps")]
public class CampApplicationsController : ControllerBase
{
    private readonly IApplicationLifecycleService _lifecycleService;
    private readonly ICurrentUserService _currentUserService;

    public CampApplicationsController(
        IApplicationLifecycleService lifecycleService,
        ICurrentUserService currentUserService)
    {
        _lifecycleService = lifecycleService;
        _currentUserService = currentUserService;
    }

    [HttpPost("{campId}/applications")]
    [Authorize(Policy = PolicyNames.RequireParent)]
    [ProducesResponseType(typeof(CreateApplicationResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> CreateApplication(Guid campId, CancellationToken cancellationToken)
    {
        var userId = _currentUserService.UserId;
        if (userId is null)
        {
            return Forbid();
        }

        var (response, error, statusCode) = await _lifecycleService.CreateApplicationAsync(
            campId, userId.Value, _currentUserService.IsAdmin, cancellationToken);

        if (response is null)
        {
            return this.ServiceError(error, statusCode);
        }

        return StatusCode(statusCode, response);
    }
}
