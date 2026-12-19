using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Tabormat.Api.Demo;
using Tabormat.Application.Authorization;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Services;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;

namespace Tabormat.Api.Controllers;

/// <summary>
/// How parents sign in besides the e-mail and the password (the page "Přihlášení rodičů"): the OAuth client of the organization's Google project. The settings
/// are the instance's, so every organizer of it may change them; the administrator passes the policy and the service refuses him. The client secret is never
/// answered. The public demo refuses the changes.
/// </summary>
[ApiController]
[Route("api/instance/sign-in")]
[Authorize(Policy = PolicyNames.RequireOrganizer)]
public class SignInSettingsController(ISignInSettingsService settings, ICurrentUserService currentUser) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(SignInSettingsResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> GetSignInSettings(CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId)
        {
            return Unauthorized(new { error = "Uživatel není přihlášen." });
        }

        var (response, error, statusCode) = await settings.GetAsync(userId, cancellationToken);
        return response is null ? this.ServiceError(error, statusCode) : Ok(response);
    }

    /// <summary>Saves the client ID and a new secret (an empty one keeps the stored): 400 for a client ID that is not Google's or a missing secret, 409 without the key of the secrets.</summary>
    [HttpPut]
    [DemoBlocked(DemoTexts.SignIn)]
    [ProducesResponseType(typeof(SignInSettingsResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> UpdateSignInSettings([FromBody] UpdateSignInSettingsRequest request, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId)
        {
            return Unauthorized(new { error = "Uživatel není přihlášen." });
        }

        var clientNetwork = ClientNetwork.PartitionKey(HttpContext.Connection.RemoteIpAddress);
        var (response, error, statusCode) = await settings.UpdateAsync(userId, request, clientNetwork, cancellationToken);
        return response is null ? this.ServiceError(error, statusCode) : Ok(response);
    }

    /// <summary>Turns the sign-in with Google off (the client ID and the secret are removed); the Google accounts of the parents stay tied to their accounts.</summary>
    [HttpDelete]
    [DemoBlocked(DemoTexts.SignIn)]
    [ProducesResponseType(typeof(SignInSettingsResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> TurnOffGoogleSignIn(CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId)
        {
            return Unauthorized(new { error = "Uživatel není přihlášen." });
        }

        var clientNetwork = ClientNetwork.PartitionKey(HttpContext.Connection.RemoteIpAddress);
        var (response, error, statusCode) = await settings.TurnOffAsync(userId, clientNetwork, cancellationToken);
        return response is null ? this.ServiceError(error, statusCode) : Ok(response);
    }
}
