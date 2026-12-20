using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Tabormat.Api.Demo;
using Tabormat.Application.Interfaces;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;

namespace Tabormat.Api.Controllers;

/// <summary>
/// The sign-in of parents with a passkey: the options for <c>navigator.credentials.get</c> (no account named, the passkey says whose it is) and the answer of the
/// authenticator, which opens the session like a login. Anonymous, limited per network like the login, refused on the demo (its accounts are the published ones).
/// </summary>
[ApiController]
[Route("api/auth/passkey")]
public class PasskeySignInController(IPasskeyService passkeys) : ControllerBase
{
    [HttpPost("options")]
    [DemoBlocked(DemoTexts.Accounts)]
    [AllowAnonymous]
    [EnableRateLimiting("auth")]
    [ProducesResponseType(typeof(PasskeyOptionsResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> StartPasskeySignIn(CancellationToken cancellationToken) =>
        Ok(await passkeys.StartSignInAsync(cancellationToken));

    [HttpPost("complete")]
    [DemoBlocked(DemoTexts.Accounts)]
    [AllowAnonymous]
    [EnableRateLimiting("auth")]
    [ProducesResponseType(typeof(LoginResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> CompletePasskeySignIn([FromBody] PasskeySignInRequest request, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return BadRequest(ModelState);
        }

        var (response, error, statusCode) = await passkeys.CompleteSignInAsync(request, cancellationToken);
        return response is null ? this.ServiceError(error, statusCode) : Ok(response);
    }
}
