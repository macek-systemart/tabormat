using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Tabormat.Api.Mcp.Proposals;
using Tabormat.Application.Interfaces;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.Controllers;

/// <summary>
/// The changes AI assistants proposed (D-123, B-413): the user reads them with the difference against the present state, uses one (the same services and validation as the REST call of the
/// change) or throws it away. The tools of the MCP server only save proposals and never reach these routes: a token of the MCP scheme is not accepted here, so a proposal is decided by a
/// person with a JWT of the application, never by the assistant that wrote it. A user reaches only the own proposals; another's is a 404.
/// </summary>
[ApiController]
[Route("api/mcp/proposals")]
[Authorize]
public class McpProposalsController(McpProposalService proposals, ICurrentUserService currentUser) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(List<McpProposalResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> ListMcpProposals(
        [FromQuery] McpProposalStatus? status = null, [FromQuery] string? kind = null, [FromQuery] Guid? targetId = null, CancellationToken cancellationToken = default)
    {
        if (currentUser.UserId is not { } userId)
        {
            return Unauthorized(new { error = "Uživatel není přihlášen." });
        }

        return Ok(await proposals.ListAsync(userId, currentUser.IsAdmin, status, kind, targetId, cancellationToken));
    }

    [HttpGet("{proposalId:guid}")]
    [ProducesResponseType(typeof(McpProposalResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetMcpProposal(Guid proposalId, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId)
        {
            return Unauthorized(new { error = "Uživatel není přihlášen." });
        }

        var (response, error, statusCode) = await proposals.GetAsync(proposalId, userId, currentUser.IsAdmin, cancellationToken);
        return response is null ? this.ServiceError(error, statusCode) : Ok(response);
    }

    [HttpPost("{proposalId:guid}/apply")]
    [ProducesResponseType(typeof(ApplyMcpProposalResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> ApplyMcpProposal(Guid proposalId, [FromBody] ApplyMcpProposalRequest request, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId)
        {
            return Unauthorized(new { error = "Uživatel není přihlášen." });
        }

        var (response, error, statusCode) = await proposals.ApplyAsync(proposalId, userId, currentUser.IsAdmin, request.ConfirmChanged, cancellationToken);
        return response is null ? this.ServiceError(error, statusCode) : Ok(response);
    }

    [HttpDelete("{proposalId:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> DiscardMcpProposal(Guid proposalId, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId)
        {
            return Unauthorized(new { error = "Uživatel není přihlášen." });
        }

        var (error, statusCode) = await proposals.DiscardAsync(proposalId, userId, cancellationToken);
        return error is null ? NoContent() : this.ServiceError(error, statusCode);
    }
}
