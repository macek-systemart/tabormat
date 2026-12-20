using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Tabormat.Api.ApiKeys;
using Tabormat.Application.Authorization;
using Tabormat.Application.Interfaces;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.Controllers;

/// <summary>
/// The waitlist of a full event (D-128, D-129): the organizer's list of the waiting applications and the offer of a place to one of them, and the parent's answer to the offer.
/// </summary>
/// <remarks>The routes sit under the event (the list) and under the application (the offer and its answers), where the participants and the status of the application already are.</remarks>
[ApiController]
[Route("api")]
public class WaitlistController : ControllerBase
{
    private readonly IWaitlistService _waitlistService;
    private readonly ICurrentUserService _currentUserService;

    public WaitlistController(IWaitlistService waitlistService, ICurrentUserService currentUserService)
    {
        _waitlistService = waitlistService;
        _currentUserService = currentUserService;
    }

    [AllowTeam]
    [HttpGet("Camps/{campId}/waitlist")]
    [ApiKeyAllowed(ApiKeyAccess.Read, "Náhradníci akce")]
    [Authorize(Policy = PolicyNames.RequireOrganizer)]
    [ProducesResponseType(typeof(WaitlistResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetWaitlist(
        Guid campId,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 10,
        CancellationToken cancellationToken = default)
    {
        var userId = _currentUserService.UserId;
        if (userId is null)
        {
            return Forbid();
        }

        var (response, error, statusCode) = await _waitlistService.GetWaitlistAsync(
            campId, userId.Value, _currentUserService.IsAdmin, page, pageSize, cancellationToken);

        return response is null ? this.ServiceError(error, statusCode) : Ok(response);
    }

    [AllowTeam]
    [HttpPost("Applications/{applicationId}/waitlist-offer")]
    [ApiKeyAllowed(ApiKeyAccess.Write, "Nabídnout místo náhradníkovi")]
    [Authorize(Policy = PolicyNames.RequireOrganizer)]
    [ProducesResponseType(typeof(WaitlistOfferResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> OfferWaitlistPlace(Guid applicationId, CancellationToken cancellationToken)
    {
        var userId = _currentUserService.UserId;
        if (userId is null)
        {
            return Forbid();
        }

        var (response, error, statusCode) = await _waitlistService.OfferPlaceAsync(
            applicationId, userId.Value, _currentUserService.IsAdmin, cancellationToken);

        return response is null ? this.ServiceError(error, statusCode) : StatusCode(StatusCodes.Status201Created, response);
    }

    [HttpPost("Applications/{applicationId}/waitlist-offer/accept")]
    [Authorize(Policy = PolicyNames.RequireParent)]
    [ProducesResponseType(typeof(WaitlistOfferAnswerResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> AcceptWaitlistOffer(Guid applicationId, CancellationToken cancellationToken)
    {
        var userId = _currentUserService.UserId;
        if (userId is null)
        {
            return Forbid();
        }

        var (response, error, statusCode) = await _waitlistService.AcceptOfferAsync(
            applicationId, userId.Value, _currentUserService.IsAdmin, cancellationToken);

        return response is null ? this.ServiceError(error, statusCode) : Ok(response);
    }

    [HttpPost("Applications/{applicationId}/waitlist-offer/decline")]
    [Authorize(Policy = PolicyNames.RequireParent)]
    [ProducesResponseType(typeof(WaitlistOfferAnswerResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> DeclineWaitlistOffer(Guid applicationId, CancellationToken cancellationToken)
    {
        var userId = _currentUserService.UserId;
        if (userId is null)
        {
            return Forbid();
        }

        var (response, error, statusCode) = await _waitlistService.DeclineOfferAsync(
            applicationId, userId.Value, _currentUserService.IsAdmin, cancellationToken);

        return response is null ? this.ServiceError(error, statusCode) : Ok(response);
    }
}
