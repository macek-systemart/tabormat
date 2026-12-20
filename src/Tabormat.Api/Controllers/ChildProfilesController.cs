using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Tabormat.Application.Authorization;
using Tabormat.Application.Interfaces;
using Tabormat.Shared.DTOs;

namespace Tabormat.Api.Controllers;

[ApiController]
[Route("api/parents/me/children")]
[Authorize(Policy = PolicyNames.RequireParent)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public class ChildProfilesController(IChildProfileService profiles, ICurrentUserService user) : ControllerBase
{
    private Caller? Current => user.UserId is { } id ? new Caller(id, user.IsAdmin) : null;

    [HttpGet]
    [ProducesResponseType(typeof(MyChildrenResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetMyChildren(CancellationToken cancellationToken) =>
        Current is { } caller ? ResultOf(await profiles.ListAsync(caller, cancellationToken)) : Forbid();

    [HttpPost]
    [ProducesResponseType(typeof(ChildProfileDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> CreateChildProfile([FromBody] ChildProfileDto request, CancellationToken cancellationToken) =>
        Current is { } caller ? ResultOf(await profiles.SaveAsync(caller, null, request, cancellationToken)) : Forbid();

    [HttpPut("{childProfileId}")]
    [ProducesResponseType(typeof(ChildProfileDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> UpdateChildProfile(Guid childProfileId, [FromBody] ChildProfileDto request, CancellationToken cancellationToken) =>
        Current is { } caller ? ResultOf(await profiles.SaveAsync(caller, childProfileId, request, cancellationToken)) : Forbid();

    [HttpDelete("{childProfileId}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> DeleteChildProfile(Guid childProfileId, CancellationToken cancellationToken)
    {
        if (Current is not { } caller) return Forbid();
        var result = await profiles.DeleteAsync(caller, childProfileId, cancellationToken);
        return result.IsDenied ? this.ServiceError(result.Error, result.StatusCode) : NoContent();
    }

    [HttpPost("from-application/{applicationId}")]
    [ProducesResponseType(typeof(ChildProfileDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> LinkChildApplication(Guid applicationId, [FromBody] LinkChildApplicationRequest request, CancellationToken cancellationToken) =>
        Current is { } caller ? ResultOf(await profiles.LinkAsync(caller, applicationId, request.ChildProfileId, cancellationToken)) : Forbid();

    [HttpPost("{childProfileId}/prefill")]
    [ProducesResponseType(typeof(ChildPrefillResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetChildPrefill(Guid childProfileId, [FromBody] ChildPrefillRequest request, CancellationToken cancellationToken) =>
        Current is { } caller ? ResultOf(await profiles.PrefillAsync(caller, childProfileId, request, cancellationToken)) : Forbid();

    private IActionResult ResultOf<T>((T? Response, string? Error, int StatusCode) result) where T : class =>
        result.Response is null ? this.ServiceError(result.Error, result.StatusCode) : Ok(result.Response);
}
