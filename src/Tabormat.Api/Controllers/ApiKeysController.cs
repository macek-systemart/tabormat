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

/// <summary>
/// The keys of the REST API of an organizer (the page "REST API"): the list, a new key and the revocation. A key never reaches these endpoints, so it cannot make another one or revoke its
/// siblings. The administrator passes the policy and the service refuses him. The public demo makes no keys.
/// </summary>
[ApiController]
[Route("api/api-keys")]
[Authorize(Policy = PolicyNames.RequireOrganizer)]
public class ApiKeysController(IApiKeyService keys, ICurrentUserService currentUser) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(IReadOnlyList<ApiKeyResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> ListApiKeys(CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId)
        {
            return Unauthorized(new { error = "Uživatel není přihlášen." });
        }

        var (response, error, statusCode) = await keys.ListAsync(userId, cancellationToken);
        return response is null ? this.ServiceError(error, statusCode) : Ok(response);
    }

    /// <summary>Makes a key with the password of the account; the answer is the only place that ever carries the key.</summary>
    [HttpPost]
    [DemoBlocked(DemoTexts.ApiKeys)]
    [EnableRateLimiting("password-check")]
    [ProducesResponseType(typeof(CreateApiKeyResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> CreateApiKey([FromBody] CreateApiKeyRequest request, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId)
        {
            return Unauthorized(new { error = "Uživatel není přihlášen." });
        }

        var (response, error, statusCode) = await keys.CreateAsync(userId, request, Network(), cancellationToken);
        return response is null ? this.ServiceError(error, statusCode) : StatusCode(StatusCodes.Status201Created, response);
    }

    [HttpDelete("{keyId:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> RevokeApiKey(Guid keyId, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId)
        {
            return Unauthorized(new { error = "Uživatel není přihlášen." });
        }

        var (error, statusCode) = await keys.RevokeAsync(userId, keyId, Network(), cancellationToken);
        return error is null ? NoContent() : this.ServiceError(error, statusCode);
    }

    private string Network() => ClientNetwork.PartitionKey(HttpContext.Connection.RemoteIpAddress);
}
