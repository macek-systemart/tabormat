using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Tabormat.Application.Interfaces;
using Tabormat.Shared.DTOs;

namespace Tabormat.Api.Controllers;

/// <summary>
/// The AI applications a user has connected (D-108): the list for the tab of the AI assistant and the disconnection, which revokes the grant and with it every
/// token of the application at once. A user sees and disconnects only their own; the grant of another user answers 404 exactly as a missing one does.
/// </summary>
[ApiController]
[Route("api/mcp/grants")]
[Authorize]
public class McpGrantsController(IMcpGrantService grants, ICurrentUserService currentUser) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(IReadOnlyList<McpGrantResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> ListMcpGrants(CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId)
        {
            return Unauthorized(new { error = "Uživatel není přihlášen." });
        }

        return Ok(await grants.ListAsync(userId, cancellationToken));
    }

    [HttpDelete("{grantId:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> DisconnectMcpGrant(Guid grantId, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId)
        {
            return Unauthorized(new { error = "Uživatel není přihlášen." });
        }

        var (error, statusCode) = await grants.DisconnectAsync(userId, grantId, cancellationToken);
        return error is null ? NoContent() : this.ServiceError(error, statusCode);
    }
}
