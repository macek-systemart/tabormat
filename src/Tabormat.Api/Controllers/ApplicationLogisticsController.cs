using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Tabormat.Api.ApiKeys;
using Tabormat.Application.Authorization;
using Tabormat.Application.Interfaces;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.Controllers;

/// <summary>
/// The transport and the handover of the child of an application (D-145, D-146): the chosen options, the adults who may collect the child, the consent to a departure without an adult and the
/// request to collect the child earlier. The routes stay under <c>api/Applications</c> like the application (contract, D-037); the parent of the application and the organizer of its event
/// are the callers, the admin is refused by the service (the adults are personal data of people who are not users).
/// </summary>
[ApiController]
public class ApplicationLogisticsController(IApplicationLogisticsService logistics, ICurrentUserService currentUser) : ControllerBase
{
    [AllowTeam]
    [HttpGet("api/Applications/{applicationId}/logistics")]
    [ApiKeyAllowed(ApiKeyAccess.Read, "Doprava a vyzvedávání dítěte")]
    [Authorize]
    [ProducesResponseType(typeof(ApplicationLogisticsResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetApplicationLogistics(Guid applicationId, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId)
        {
            return Forbid();
        }

        var (response, error, statusCode) = await logistics.GetAsync(applicationId, userId, currentUser.IsAdmin, cancellationToken);
        return response is null ? this.ServiceError(error, statusCode) : Ok(response);
    }

    [AllowTeam]
    [HttpPut("api/Applications/{applicationId}/logistics")]
    [ApiKeyAllowed(ApiKeyAccess.Write, "Upravit dopravu a vyzvedávání dítěte")]
    [Authorize]
    [ProducesResponseType(typeof(ApplicationLogisticsResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> UpdateApplicationLogistics(Guid applicationId, [FromBody] UpdateApplicationLogisticsRequest request, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId)
        {
            return Forbid();
        }

        var (response, error, statusCode) = await logistics.UpdateAsync(applicationId, userId, currentUser.IsAdmin, request, cancellationToken);
        return response is null ? this.ServiceError(error, statusCode) : Ok(response);
    }

    [HttpPost("api/Applications/{applicationId}/early-pickup")]
    [Authorize(Policy = PolicyNames.RequireParent)]
    [ProducesResponseType(typeof(ApplicationLogisticsResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> RequestEarlyPickup(Guid applicationId, [FromBody] RequestEarlyPickupRequest request, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId)
        {
            return Forbid();
        }

        var (response, error, statusCode) = await logistics.RequestEarlyPickupAsync(applicationId, userId, currentUser.IsAdmin, request, cancellationToken);
        return response is null ? this.ServiceError(error, statusCode) : Ok(response);
    }

    [HttpDelete("api/Applications/{applicationId}/early-pickup")]
    [Authorize(Policy = PolicyNames.RequireParent)]
    [ProducesResponseType(typeof(ApplicationLogisticsResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> WithdrawEarlyPickup(Guid applicationId, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId)
        {
            return Forbid();
        }

        var (response, error, statusCode) = await logistics.WithdrawEarlyPickupAsync(applicationId, userId, currentUser.IsAdmin, cancellationToken);
        return response is null ? this.ServiceError(error, statusCode) : Ok(response);
    }

    [AllowTeam]
    [HttpPost("api/Applications/{applicationId}/early-pickup/confirm")]
    [ApiKeyAllowed(ApiKeyAccess.Write, "Potvrdit dřívější vyzvednutí dítěte")]
    [Authorize(Policy = PolicyNames.RequireOrganizer)]
    [ProducesResponseType(typeof(ApplicationLogisticsResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> ConfirmEarlyPickup(Guid applicationId, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId)
        {
            return Forbid();
        }

        var (response, error, statusCode) = await logistics.ConfirmEarlyPickupAsync(applicationId, userId, currentUser.IsAdmin, cancellationToken);
        return response is null ? this.ServiceError(error, statusCode) : Ok(response);
    }
}
