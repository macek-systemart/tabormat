using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Tabormat.Api.Mcp;
using Tabormat.Application.Interfaces;
using Tabormat.Shared.DTOs;

namespace Tabormat.Api.Controllers;

/// <summary>
/// What the AI applications a user has connected did with the account (D-108, D-120): the calls of the tools that write, newest first, for the tab of the AI assistant.
/// A user sees only their own entries; there is no way to ask for another user's.
/// </summary>
[ApiController]
[Route("api/mcp/audit")]
[Authorize]
public class McpAuditController(IMcpAuditService audit, ICurrentUserService currentUser) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(PaginatedResponse<McpAuditEntryResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> ListMcpAuditEntries([FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken cancellationToken = default)
    {
        if (currentUser.UserId is not { } userId)
        {
            return Unauthorized(new { error = "Uživatel není přihlášen." });
        }

        var entries = await audit.ListAsync(userId, page, pageSize, cancellationToken);
        foreach (var entry in entries.Items)
        {
            entry.ToolTitle = McpToolTitles.TitleOf(entry.Tool);
        }

        return Ok(entries);
    }
}
