using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Tabormat.Api.ApiKeys;
using Tabormat.Application.Authorization;
using Tabormat.Application.Interfaces;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.Controllers;

/// <summary>
/// The mail about one application by conversations: the e-mails sent about it, the messages of the mailbox assigned to it and the answers to them. Only for the organizer of its event: <b>the admin
/// is refused with 403</b>, because received mail is the organizer's alone.
/// </summary>
[ApiController]
[Route("api/applications/{applicationId:guid}/mail-threads")]
[Authorize(Policy = PolicyNames.RequireOrganizer)]
public class ApplicationMailThreadsController : ControllerBase
{
    private readonly IMailThreadService _threads;
    private readonly ICurrentUserService _currentUserService;

    public ApplicationMailThreadsController(IMailThreadService threads, ICurrentUserService currentUserService)
    {
        _threads = threads;
        _currentUserService = currentUserService;
    }

    /// <summary>The conversations about the application, the one with the newest message first. An answer sent from the mailbox is in its conversation once. Archived messages are there too.</summary>
    [HttpGet]
    [ApiKeyAllowed(ApiKeyAccess.Read, "Konverzace o přihlášce")]
    [ProducesResponseType(typeof(PaginatedResponse<MailThreadSummaryResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> ListApplicationMailThreads(
        Guid applicationId, [FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken cancellationToken = default)
    {
        if (_currentUserService.UserId is not { } userId)
            return Forbid();

        var (response, error, statusCode) = await _threads.ListApplicationThreadsAsync(
            applicationId, userId, _currentUserService.IsAdmin, page, pageSize, cancellationToken);
        return response is null ? this.ServiceError(error, statusCode) : Ok(response);
    }

    /// <summary>One conversation about the application with a page of its messages, the newest first: only the messages that belong to the application. It does not mark anything as read.</summary>
    [HttpGet("{threadId:guid}")]
    [ApiKeyAllowed(ApiKeyAccess.Read, "Konverzace o přihlášce se zprávami")]
    [ProducesResponseType(typeof(MailThreadResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetApplicationMailThread(
        Guid applicationId, Guid threadId, [FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken cancellationToken = default)
    {
        if (_currentUserService.UserId is not { } userId)
            return Forbid();

        var (response, error, statusCode) = await _threads.GetApplicationThreadAsync(
            applicationId, userId, _currentUserService.IsAdmin, threadId, page, pageSize, cancellationToken);
        return response is null ? this.ServiceError(error, statusCode) : Ok(response.ForCaller(User));
    }
}
