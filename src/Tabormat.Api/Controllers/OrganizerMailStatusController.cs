using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Tabormat.Api.ApiKeys;
using Tabormat.Application.Authorization;
using Tabormat.Application.Interfaces;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.Controllers;

/// <summary>The summary of the mailbox and of the sending of the organizer for the organizer itself (D-098): counts and states, no content.</summary>
[ApiController]
[Route("api/organizers/{organizerId:guid}/mail-status")]
[Authorize(Policy = PolicyNames.RequireOrganizer)]
public class OrganizerMailStatusController : ControllerBase
{
    private readonly IOrganizerMailStatusService _mailStatusService;
    private readonly ICurrentUserService _currentUserService;

    public OrganizerMailStatusController(IOrganizerMailStatusService mailStatusService, ICurrentUserService currentUserService)
    {
        _mailStatusService = mailStatusService;
        _currentUserService = currentUserService;
    }

    /// <summary>
    /// How many e-mails the mailbox holds (unassigned, unread, archived), when the last one came, how many messages wait for processing or failed,
    /// how the organizer sends (the SMTP server of the instance or an own one, its last failure), how the download of the own mailbox stands and how many e-mails
    /// to parents failed in the last 30 days. Only the organizer it belongs to and the admin (who reads, D-050) get it.
    /// </summary>
    [HttpGet]
    [ApiKeyAllowed(ApiKeyAccess.Read, "Stav odesílání e-mailů organizace")]
    [ProducesResponseType(typeof(OrganizerMailStatusResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetMailStatus(Guid organizerId, CancellationToken cancellationToken)
    {
        var userId = _currentUserService.UserId;
        if (userId is null)
            return Forbid();

        var (response, error, statusCode) = await _mailStatusService.GetForCallerAsync(
            organizerId, userId.Value, _currentUserService.IsAdmin, cancellationToken);
        return response is null ? this.ServiceError(error, statusCode) : Ok(response);
    }
}
