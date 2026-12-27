using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Tabormat.Api.Demo;
using Tabormat.Application.Interfaces;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;

namespace Tabormat.Api.Controllers;

/// <summary>
/// The sign-in and the registration of parents with Google: the start (the address of Google's page and the binding of the tab) and the redemption of the
/// ticket the callback (<c>GET /api/auth/google/callback</c>, <see cref="GoogleSignIn.GoogleSignInEndpoints"/>) put into the fragment of the page of the SPA.
/// Anonymous, limited per network like the login, refused on the demo (its accounts are the published ones).
/// </summary>
[ApiController]
[Route("api/auth/google")]
public class GoogleSignInController(IGoogleSignInService google) : ControllerBase
{
    [HttpPost("start")]
    [DemoBlocked(DemoTexts.Accounts)]
    [AllowAnonymous]
    [EnableRateLimiting("auth")]
    [ProducesResponseType(typeof(GoogleSignInStartResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> StartGoogleSignIn([FromBody] GoogleSignInStartRequest request, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return BadRequest(ModelState);
        }

        var (response, error, statusCode) = await google.StartAsync(request.ReturnUrl, cancellationToken);
        return response is null ? this.ServiceError(error, statusCode) : Ok(response);
    }

    [HttpPost("complete")]
    [DemoBlocked(DemoTexts.Accounts)]
    [AllowAnonymous]
    [EnableRateLimiting("auth")]
    [ProducesResponseType(typeof(GoogleSignInCompleteResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> CompleteGoogleSignIn([FromBody] GoogleSignInCompleteRequest request, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return BadRequest(ModelState);
        }

        var (response, error, statusCode) = await google.CompleteAsync(request, cancellationToken);
        return response is null ? this.ServiceError(error, statusCode) : Ok(response);
    }
}
