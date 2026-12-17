using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Tabormat.Api.Demo;
using Tabormat.Api.Mcp;
using Tabormat.Application.Authorization;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Services;
using Tabormat.Shared.DTOs;

namespace Tabormat.Api.Controllers;

/// <summary>
/// The AI assistant of the instance as its owner sets it (the page "AI asistent → Nástroje"): MCP on or off for every connected AI application, the automatic use of proposals,
/// the access to every value of the data and the switches of single tools. The settings are the instance's, so every organizer of it may change them; the administrator passes the policy and the service refuses him.
/// A token of the MCP scheme is not accepted here, so an AI client cannot change what it may do. The public demo refuses the changes.
/// </summary>
[ApiController]
[Route("api/mcp/settings")]
[Authorize(Policy = PolicyNames.RequireOrganizer)]
public class McpSettingsController(McpInstanceSettingsService settings, ICurrentUserService currentUser) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(McpSettingsResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> GetMcpSettings(CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId)
        {
            return Unauthorized(new { error = "Uživatel není přihlášen." });
        }

        var (response, error, statusCode) = await settings.GetAsync(userId, cancellationToken);
        return response is null ? this.ServiceError(error, statusCode) : Ok(response);
    }

    /// <summary>
    /// The main switch, the automatic use of proposals and the access of AI applications to every value of the data. Turning the access on takes its confirmation (400); turning the
    /// automatic use on takes the confirmed warning and the password (400, locked 429), and a save of the automatic use that
    /// another save changed meanwhile is refused (409). No limit of requests of its own: the main switch is flipped freely, and the password is checked through the counters of a sign-in.
    /// </summary>
    [HttpPut]
    [DemoBlocked]
    [ProducesResponseType(typeof(McpSettingsResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> UpdateMcpSettings([FromBody] UpdateMcpSettingsRequest request, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId)
        {
            return Unauthorized(new { error = "Uživatel není přihlášen." });
        }

        var clientNetwork = ClientNetwork.PartitionKey(HttpContext.Connection.RemoteIpAddress);
        var (response, error, statusCode) = await settings.UpdateAsync(userId, request, clientNetwork, cancellationToken);
        return response is null ? this.ServiceError(error, statusCode) : Ok(response);
    }

    [HttpPut("tools")]
    [DemoBlocked]
    [ProducesResponseType(typeof(McpSettingsResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> UpdateMcpTools([FromBody] UpdateMcpToolsRequest request, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId)
        {
            return Unauthorized(new { error = "Uživatel není přihlášen." });
        }

        var (response, error, statusCode) = await settings.UpdateToolsAsync(userId, request, cancellationToken);
        return response is null ? this.ServiceError(error, statusCode) : Ok(response);
    }
}
