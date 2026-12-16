using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Tabormat.Api.Demo;
using Tabormat.Application.Interfaces;
using Tabormat.Shared.DTOs;

namespace Tabormat.Api.Controllers;

/// <summary>
/// „Vlastní pořadatel“ of the public demo: a visitor makes a trial organization of his own with made-up accounts and is signed in to it. Anonymous by nature
/// (a demo registers nobody), so it exists only on a demo (404 anywhere else), is limited by the network of the client and by a cap of the instance, and takes
/// nothing about the visitor.
/// </summary>
[ApiController]
[Route("api/demo/organizers")]
[AllowAnonymous]
[DemoOnly]
public class DemoOrganizersController(IDemoTrialOrganizerService organizers) : ControllerBase
{
    /// <summary>
    /// Makes the organization, its event and a few applications (all or nothing) and signs its organizer in. 409 when the demo is full until the nightly
    /// reset, 429 after too many of one network, 503 when others are being made. The answer carries a password, so nothing may keep it.
    /// </summary>
    [HttpPost]
    [EnableRateLimiting(DemoOrganizersRateLimit.Name)]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    [ProducesResponseType(typeof(CreateDemoOrganizerResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType(StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> CreateDemoOrganizer([FromBody] CreateDemoOrganizerRequest request, CancellationToken cancellationToken)
    {
        var (response, error, statusCode) = await organizers.CreateAsync(request, cancellationToken);
        return response is null ? this.ServiceError(error, statusCode) : StatusCode(statusCode, response);
    }
}
