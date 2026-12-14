using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Tabormat.Api.Demo;
using Tabormat.Application.Interfaces;
using Tabormat.Shared.DTOs;

namespace Tabormat.Api.Controllers;

/// <summary>
/// The first-run setup of the instance: the organization, its owner and the own SMTP server are created together, once the owner has entered a code
/// that came through that server. Anonymous by nature (nobody has an account yet), so it is guarded three ways: it exists only while the instance has no
/// organizer (404 after that), every write needs the setup token of the operator (403) and the writes share the limit of the sign-in endpoints.
/// </summary>
[ApiController]
[Route("api/setup")]
[AllowAnonymous]
public class SetupController(ISetupService setupService) : ControllerBase
{
    /// <summary>
    /// Whether the setup is open. Always 200 and nothing else about the instance: the login and the home page ask it to show the link to the setup,
    /// so a closed one must not be an error in the console of every visitor.
    /// </summary>
    [HttpGet("status")]
    [ProducesResponseType(typeof(SetupStatusResponse), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetSetupStatus(CancellationToken cancellationToken) =>
        Ok(await setupService.GetStatusAsync(cancellationToken));

    /// <summary>
    /// Checks the data of the wizard and sends the owner a code through the new SMTP server (nothing is stored until the code comes back). A server that
    /// did not deliver is a 200 with the category of the failure; 400 for a value the request itself shows, 403 for a wrong token, 404 when the setup is
    /// closed, 409 when the e-mail has an account or the instance has no key for passwords, 429 after too many codes.
    /// </summary>
    [HttpPost("smtp-test")]
    [DemoBlocked]
    [EnableRateLimiting("auth")]
    [ProducesResponseType(typeof(SetupSendCodeResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> SendSetupCode([FromBody] SetupSendCodeRequest request, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return BadRequest(ModelState);
        }

        var (response, error, statusCode) = await setupService.SendCodeAsync(request, cancellationToken);

        return response is null ? this.ServiceError(error, statusCode) : Ok(response);
    }

    /// <summary>
    /// With the right code, creates the organization, the verified owner and the verified own SMTP in one transaction and signs the owner in (the same
    /// answer as a login). 400 for a wrong, expired or used-up code, 403 for a wrong token, 404 when the setup is closed (also for the second of two
    /// setups that finish at once), 409 when the e-mail has an account.
    /// </summary>
    [HttpPost("complete")]
    [DemoBlocked]
    [EnableRateLimiting("auth")]
    [ProducesResponseType(typeof(LoginResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> CompleteSetup([FromBody] SetupCompleteRequest request, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return BadRequest(ModelState);
        }

        var (response, error, statusCode) = await setupService.CompleteAsync(request, cancellationToken);

        return response is null ? this.ServiceError(error, statusCode) : Ok(response);
    }
}
