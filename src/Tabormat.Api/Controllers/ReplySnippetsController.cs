using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Tabormat.Api.ApiKeys;
using Tabormat.Api.Mcp;
using Tabormat.Application.Authorization;
using Tabormat.Application.Interfaces;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.Controllers;

/// <summary>
/// Rychlé odpovědi pořadatele (D-125): texty s proměnnými, které pořadatel vkládá do odpovědi z mailboxu, do hromadného e-mailu nebo do konceptu asistenta. Spravuje je jen pořadatel
/// (admin čte); odpověď sama nikdy neodejde rodiči, vkládá se do textu, který odešle člověk.
/// </summary>
/// <remarks>Routa zůstává pod <c>api/Organizers</c> jako ostatní části pořadatele (kontrakt, D-037).</remarks>
[ApiController]
[Route("api/Organizers")]
[Authorize(Policy = PolicyNames.RequireOrganizer)]
public class ReplySnippetsController(IReplySnippetService snippets, ICurrentUserService currentUser, ReplySnippetWarnings warnings) : ControllerBase
{
    [HttpGet("{organizerId}/reply-snippets")]
    [ApiKeyAllowed(ApiKeyAccess.Read, "Rychlé odpovědi")]
    [ProducesResponseType(typeof(ReplySnippetListResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetReplySnippets(Guid organizerId, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId)
        {
            return Forbid();
        }

        var (response, error, statusCode) = await snippets.ListAsync(organizerId, userId, currentUser.IsAdmin, cancellationToken);
        if (response is null)
        {
            return this.ServiceError(error, statusCode);
        }

        await warnings.FillAsync(response.Items, organizerId, userId, currentUser.IsAdmin, cancellationToken);
        return Ok(response);
    }

    /// <summary>Adds a quick reply at the end of the list. 400 for an empty or too long name or text, or when the organizer keeps the most he may (100).</summary>
    [HttpPost("{organizerId}/reply-snippets")]
    [ApiKeyAllowed(ApiKeyAccess.Write, "Přidat rychlou odpověď")]
    [ProducesResponseType(typeof(ReplySnippetResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> CreateReplySnippet(Guid organizerId, [FromBody] SaveReplySnippetRequest request, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return BadRequest(ModelState);
        }

        if (currentUser.UserId is not { } userId)
        {
            return Forbid();
        }

        // A person saving it: the reply is no longer marked as written by an AI application.
        var (response, error, statusCode) = await snippets.CreateAsync(organizerId, userId, currentUser.IsAdmin, request.Name, request.Body, null, cancellationToken);
        return response is null ? this.ServiceError(error, statusCode) : StatusCode(StatusCodes.Status201Created, response);
    }

    [HttpPut("{organizerId}/reply-snippets/{snippetId:guid}")]
    [ApiKeyAllowed(ApiKeyAccess.Write, "Upravit rychlou odpověď")]
    [ProducesResponseType(typeof(ReplySnippetResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> UpdateReplySnippet(Guid organizerId, Guid snippetId, [FromBody] SaveReplySnippetRequest request, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return BadRequest(ModelState);
        }

        if (currentUser.UserId is not { } userId)
        {
            return Forbid();
        }

        var (response, error, statusCode) = await snippets.UpdateAsync(organizerId, snippetId, userId, currentUser.IsAdmin, request.Name, request.Body, null, cancellationToken);
        return response is null ? this.ServiceError(error, statusCode) : Ok(response);
    }

    [HttpDelete("{organizerId}/reply-snippets/{snippetId:guid}")]
    [ApiKeyAllowed(ApiKeyAccess.Write, "Smazat rychlou odpověď")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> DeleteReplySnippet(Guid organizerId, Guid snippetId, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId)
        {
            return Forbid();
        }

        var (deleted, error, statusCode) = await snippets.DeleteAsync(organizerId, snippetId, userId, currentUser.IsAdmin, cancellationToken);
        return deleted ? NoContent() : this.ServiceError(error, statusCode);
    }

    /// <summary>Sets the order of the quick replies: the ids are all of them, once each, in the new order (400 otherwise).</summary>
    [HttpPut("{organizerId}/reply-snippets/order")]
    [ApiKeyAllowed(ApiKeyAccess.Write, "Změnit pořadí rychlých odpovědí")]
    [ProducesResponseType(typeof(ReplySnippetListResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> ReorderReplySnippets(Guid organizerId, [FromBody] ReorderReplySnippetsRequest request, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return BadRequest(ModelState);
        }

        if (currentUser.UserId is not { } userId)
        {
            return Forbid();
        }

        var (response, error, statusCode) = await snippets.ReorderAsync(organizerId, userId, currentUser.IsAdmin, request.Ids, cancellationToken);
        if (response is null)
        {
            return this.ServiceError(error, statusCode);
        }

        await warnings.FillAsync(response.Items, organizerId, userId, currentUser.IsAdmin, cancellationToken);
        return Ok(response);
    }

    /// <summary>The text of a quick reply with the variables of one application filled in; sends and saves nothing. A variable that cannot be filled in stays in the text.</summary>
    [HttpPost("{organizerId}/reply-snippets/{snippetId:guid}/render")]
    [ApiKeyAllowed(ApiKeyAccess.Read, "Rychlá odpověď s doplněnými údaji, nic se neodešle")]
    [ProducesResponseType(typeof(RenderedReplySnippetResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> RenderReplySnippet(Guid organizerId, Guid snippetId, [FromBody] RenderReplySnippetRequest request, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId)
        {
            return Forbid();
        }

        var (response, error, statusCode) = await snippets.RenderAsync(organizerId, snippetId, request.ApplicationId, userId, currentUser.IsAdmin, cancellationToken);
        return response is null ? this.ServiceError(error, statusCode) : Ok(response);
    }
}
