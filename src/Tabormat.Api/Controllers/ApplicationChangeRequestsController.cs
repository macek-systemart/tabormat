using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Tabormat.Api.ApiKeys;
using Tabormat.Application.Authorization;
using Tabormat.Application.Interfaces;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.Controllers;

/// <summary>
/// The requests of a parent to correct the core of a sent application and the organizer's decision (D-144). The routes stay under <c>api/Applications</c>, <c>api/Camps</c> and
/// <c>api/Organizers</c> like the application, the event and the organizer they belong to; ownership is checked by the service.
/// </summary>
[ApiController]
public class ApplicationChangeRequestsController(IApplicationChangeRequestService requests, ICurrentUserService currentUser) : ControllerBase
{
    [HttpPost("api/Applications/{applicationId}/change-requests")]
    [Authorize(Policy = PolicyNames.RequireParent)]
    [ProducesResponseType(typeof(ChangeRequestResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> CreateChangeRequest(Guid applicationId, [FromBody] CreateChangeRequestRequest request, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId)
        {
            return Forbid();
        }

        var (response, error, statusCode) = await requests.CreateAsync(applicationId, userId, currentUser.IsAdmin, request, cancellationToken);
        return response is null ? this.ServiceError(error, statusCode) : StatusCode(StatusCodes.Status201Created, response);
    }

    [AllowTeam]
    [HttpGet("api/Applications/{applicationId}/change-requests")]
    [ApiKeyAllowed(ApiKeyAccess.Read, "Žádosti rodiče o opravu přihlášky")]
    [Authorize]
    [ProducesResponseType(typeof(List<ChangeRequestResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetApplicationChangeRequests(Guid applicationId, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId)
        {
            return Forbid();
        }

        var (items, error, statusCode) = await requests.ListByApplicationAsync(applicationId, userId, currentUser.IsAdmin, cancellationToken);
        return items is null ? this.ServiceError(error, statusCode) : Ok(items);
    }

    [AllowTeam]
    [HttpGet("api/Camps/{campId}/change-requests")]
    [ApiKeyAllowed(ApiKeyAccess.Read, "Čekající žádosti o opravu v akci")]
    [Authorize(Policy = PolicyNames.RequireOrganizer)]
    [ProducesResponseType(typeof(PaginatedResponse<ChangeRequestResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetCampChangeRequests(
        Guid campId, [FromQuery] ChangeRequestStatus? status = null, [FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken cancellationToken = default)
    {
        if (currentUser.UserId is not { } userId)
        {
            return Forbid();
        }

        var (response, error, statusCode) = await requests.ListByCampAsync(campId, userId, currentUser.IsAdmin, status, page, pageSize, cancellationToken);
        return response is null ? this.ServiceError(error, statusCode) : Ok(response);
    }

    /// <summary>The waiting requests of all the organizer's events (the dashboard tile "Žádosti o opravu"), the longest waiting first.</summary>
    [HttpGet("api/Organizers/{organizerId}/change-requests")]
    [ApiKeyAllowed(ApiKeyAccess.Read, "Čekající žádosti o opravu ve všech akcích")]
    [Authorize(Policy = PolicyNames.RequireOrganizer)]
    [ProducesResponseType(typeof(PaginatedResponse<ChangeRequestResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetOrganizerChangeRequests(
        Guid organizerId, [FromQuery] Guid? campId = null, [FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken cancellationToken = default)
    {
        if (currentUser.UserId is not { } userId)
        {
            return Forbid();
        }

        var (response, error, statusCode) = await requests.ListPendingByOrganizerAsync(organizerId, userId, currentUser.IsAdmin, campId, page, pageSize, cancellationToken);
        return response is null ? this.ServiceError(error, statusCode) : Ok(response);
    }

    [AllowTeam]
    [HttpPost("api/ChangeRequests/{requestId}/approve")]
    [ApiKeyAllowed(ApiKeyAccess.Write, "Schválit žádost o opravu přihlášky")]
    [Authorize(Policy = PolicyNames.RequireOrganizer)]
    [ProducesResponseType(typeof(ChangeRequestResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> ApproveChangeRequest(Guid requestId, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId)
        {
            return Forbid();
        }

        var (response, error, statusCode) = await requests.ApproveAsync(requestId, userId, currentUser.IsAdmin, cancellationToken);
        return response is null ? this.ServiceError(error, statusCode) : Ok(response);
    }

    [AllowTeam]
    [HttpPost("api/ChangeRequests/{requestId}/reject")]
    [ApiKeyAllowed(ApiKeyAccess.Write, "Zamítnout žádost o opravu přihlášky")]
    [Authorize(Policy = PolicyNames.RequireOrganizer)]
    [ProducesResponseType(typeof(ChangeRequestResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> RejectChangeRequest(Guid requestId, [FromBody] RejectChangeRequestRequest request, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId)
        {
            return Forbid();
        }

        var (response, error, statusCode) = await requests.RejectAsync(requestId, userId, currentUser.IsAdmin, request, cancellationToken);
        return response is null ? this.ServiceError(error, statusCode) : Ok(response);
    }

    [HttpPost("api/ChangeRequests/{requestId}/withdraw")]
    [Authorize(Policy = PolicyNames.RequireParent)]
    [ProducesResponseType(typeof(ChangeRequestResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> WithdrawChangeRequest(Guid requestId, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId)
        {
            return Forbid();
        }

        var (response, error, statusCode) = await requests.WithdrawAsync(requestId, userId, currentUser.IsAdmin, cancellationToken);
        return response is null ? this.ServiceError(error, statusCode) : Ok(response);
    }
}
