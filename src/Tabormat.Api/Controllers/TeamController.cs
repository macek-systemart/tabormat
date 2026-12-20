using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Tabormat.Api.Demo;
using Tabormat.Application.Authorization;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Services;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;

namespace Tabormat.Api.Controllers;

[ApiController]
[Route("api/team")]
[Authorize(Policy = PolicyNames.RequireOrganizer)]
public class TeamController(ITeamService team, ICurrentUserService currentUser) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(TeamResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> GetTeam(CancellationToken ct)
    {
        if (currentUser.UserId is not { } userId) return Unauthorized();
        var (response, error, status) = await team.GetAsync(userId, ct);
        return response is null ? this.ServiceError(error, status) : Ok(response);
    }

    [HttpPost("invitations")]
    [DemoBlocked(DemoTexts.Team)]
    [EnableRateLimiting("auth")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> InviteTeamMember([FromBody] InviteTeamMemberRequest request, CancellationToken ct)
    {
        if (currentUser.UserId is not { } userId) return Unauthorized();
        return Result(await team.InviteAsync(userId, request, ct));
    }

    [HttpDelete("invitations/{invitationId:guid}")]
    [DemoBlocked(DemoTexts.Team)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> CancelTeamInvitation(Guid invitationId, CancellationToken ct)
    {
        if (currentUser.UserId is not { } userId) return Unauthorized();
        return Result(await team.CancelAsync(userId, invitationId, ct));
    }

    [HttpPut("members/{memberId:guid}")]
    [DemoBlocked(DemoTexts.Team)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> ChangeTeamRole(Guid memberId, [FromBody] ChangeTeamRoleRequest request, CancellationToken ct)
    {
        if (currentUser.UserId is not { } userId) return Unauthorized();
        return Result(await team.ChangeRoleAsync(userId, memberId, request, ct));
    }

    [HttpDelete("members/{memberId:guid}")]
    [DemoBlocked(DemoTexts.Team)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> RemoveTeamMember(Guid memberId, CancellationToken ct)
    {
        if (currentUser.UserId is not { } userId) return Unauthorized();
        return Result(await team.RemoveAsync(userId, memberId, ct));
    }

    [AllowAnonymous]
    [HttpPost("invitations/validate")]
    [EnableRateLimiting("auth")]
    [ProducesResponseType(typeof(TeamInvitationStatusResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> ValidateTeamInvitation([FromBody] ValidateTeamInvitationRequest request, CancellationToken ct) =>
        Ok(await team.ValidateAsync(request.Token, ct));

    [AllowAnonymous]
    [HttpPost("invitations/accept")]
    [DemoBlocked(DemoTexts.Team)]
    [EnableRateLimiting("auth")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> AcceptTeamInvitation([FromBody] AcceptTeamInvitationRequest request, CancellationToken ct) =>
        Result(await team.AcceptAsync(request, ClientNetwork.PartitionKey(HttpContext.Connection.RemoteIpAddress), ct));

    private IActionResult Result((string? Error, int StatusCode) result) =>
        result.Error is null ? NoContent() : this.ServiceError(result.Error, result.StatusCode);
}
