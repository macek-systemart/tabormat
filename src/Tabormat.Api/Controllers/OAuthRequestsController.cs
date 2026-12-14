using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Services;
using Tabormat.Shared.DTOs;

namespace Tabormat.Api.Controllers;

/// <summary>
/// The consent of a signed-in user to an AI application (D-108, D-107): the page <c>/pripojeni-ai#request=…</c> of the SPA reads the request the authorization
/// endpoint stored, shows the application, the host it returns to and the role, and approves (with the access the user chose) or denies it. The answer is the address
/// the browser goes to next (back to the application with a code, or with <c>access_denied</c>). Any signed-in user may connect an application to their own account;
/// what the application may then do is limited by the role and by the access granted. The id of the request is the only tie to the authorization, so it is a
/// secret (256 bits, ten minutes, decided once); it is kept out of the logs (<c>RequestPathRedaction</c>). The approval needs a recent sign-in (the password
/// entered in the last 15 minutes, the <c>auth_time</c> claim of the access token) or the password of the account in the body (D-119).
/// </summary>
[ApiController]
[Route("api/oauth/requests")]
[Authorize]
public class OAuthRequestsController(IOAuthConsentService consent, ICurrentUserService currentUser) : ControllerBase
{
    [HttpGet("{requestId}")]
    [ProducesResponseType(typeof(OAuthRequestResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetOAuthRequest(string requestId, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId)
        {
            return Unauthorized(new { error = "Uživatel není přihlášen." });
        }

        var (response, error, statusCode) = await consent.GetRequestAsync(userId, requestId, currentUser.AuthenticatedAt, cancellationToken);
        return response is null ? this.ServiceError(error, statusCode) : Ok(response);
    }

    [HttpPost("{requestId}/approve")]
    [ProducesResponseType(typeof(OAuthRedirectResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> ApproveOAuthConnection(string requestId, [FromBody] ApproveOAuthRequest request, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId)
        {
            return Unauthorized(new { error = "Uživatel není přihlášen." });
        }

        // Password attempts count like the ones of a login: per (e-mail, network of the client), see LoginLockout.
        var clientNetwork = ClientNetwork.PartitionKey(HttpContext.Connection.RemoteIpAddress);
        var (response, error, statusCode) = await consent.ApproveAsync(
            userId, requestId, request.Access!.Value, request.Password, currentUser.AuthenticatedAt, clientNetwork, cancellationToken);
        if (response is not null)
        {
            return Ok(response);
        }

        // The refusals that ask for the password (403, 429) say so with "reauth": the page shows the password field and keeps the request.
        // 403 and not 401 on purpose: the frontend refreshes the session on every 401 and would repeat the call with a token that is no fresher.
        return statusCode is StatusCodes.Status403Forbidden or StatusCodes.Status429TooManyRequests
            ? StatusCode(statusCode, new { error, reauth = true })
            : this.ServiceError(error, statusCode);
    }

    [HttpPost("{requestId}/deny")]
    [ProducesResponseType(typeof(OAuthRedirectResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> DenyOAuthConnection(string requestId, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId)
        {
            return Unauthorized(new { error = "Uživatel není přihlášen." });
        }

        var (response, error, statusCode) = await consent.DenyAsync(userId, requestId, cancellationToken);
        return response is null ? this.ServiceError(error, statusCode) : Ok(response);
    }
}
