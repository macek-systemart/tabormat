using Tabormat.Application.Authorization;
using Tabormat.Shared.DTOs;
using Tabormat.Application.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Tabormat.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
public class ParentsController : ControllerBase
{
    private readonly IParticipantQueryService _queryService;
    private readonly ICurrentUserService _currentUserService;

    public ParentsController(
        IParticipantQueryService queryService,
        ICurrentUserService currentUserService)
    {
        _queryService = queryService;
        _currentUserService = currentUserService;
    }

    [HttpGet("me/applications")]
    [Authorize(Policy = PolicyNames.RequireParent)]
    [ProducesResponseType(typeof(PaginatedResponse<ParentApplicationListItemResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> GetMyApplications(
        [FromQuery] string? status = null,
        [FromQuery] Guid? campId = null,
        [FromQuery] DateTime? submittedFrom = null,
        [FromQuery] DateTime? submittedTo = null,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 10,
        [FromQuery] string sortBy = "submittedAt",
        CancellationToken cancellationToken = default)
    {
        var userId = _currentUserService.UserId;
        if (userId is null)
        {
            return Forbid();
        }

        var (response, error, statusCode) = await _queryService.GetParentApplicationsAsync(
            userId.Value, status, campId, submittedFrom, submittedTo, page, pageSize, sortBy, cancellationToken);

        if (response is null)
        {
            return this.ServiceError(error, statusCode);
        }

        return Ok(response);
    }
}
