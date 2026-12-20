using Tabormat.Api.ApiKeys;
using Tabormat.Application.Authorization;
using Tabormat.Shared.DTOs;
using Tabormat.Application.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.Controllers;

/// <summary>Povinné dokumenty tábora, které rodič nahrává k přihlášce.</summary>
/// <remarks>Routy zůstávají pod <c>api/Camps</c> beze změny (kontrakt, D-037); odděleno z <c>CampsController</c> (audit A10).</remarks>
[ApiController]
[Route("api/Camps")]
public class CampRequiredDocumentsController : ControllerBase
{
    private readonly ICampRequiredDocumentService _requiredDocumentService;
    private readonly ICurrentUserService _currentUserService;

    public CampRequiredDocumentsController(
        ICampRequiredDocumentService requiredDocumentService,
        ICurrentUserService currentUserService)
    {
        _requiredDocumentService = requiredDocumentService;
        _currentUserService = currentUserService;
    }

    [AllowTeam]
    [HttpPost("{campId}/required-documents")]
    [ApiKeyAllowed(ApiKeyAccess.Write, "Přidat požadovaný dokument")]
    [Authorize(Policy = PolicyNames.RequireOrganizer)]
    [ProducesResponseType(typeof(RequiredDocumentResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> CreateRequiredDocument(
        Guid campId,
        [FromBody] CreateRequiredDocumentRequest request,
        CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return BadRequest(ModelState);
        }

        var userId = _currentUserService.UserId;
        if (userId is null)
        {
            return Forbid();
        }

        var isAdmin = _currentUserService.IsAdmin;

        var (response, error, statusCode) = await _requiredDocumentService.CreateAsync(
            campId, userId.Value, isAdmin, request, cancellationToken);

        if (response is null)
        {
            return this.ServiceError(error, statusCode);
        }

        return StatusCode(statusCode, response);
    }

    [AllowTeam]
    [HttpGet("{campId}/required-documents")]
    [ApiKeyAllowed(ApiKeyAccess.Read, "Požadované dokumenty akce")]
    [Authorize]
    [ProducesResponseType(typeof(List<RequiredDocumentResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetRequiredDocuments(Guid campId, CancellationToken cancellationToken)
    {
        var userId = _currentUserService.UserId;
        if (userId is null)
        {
            return Forbid();
        }

        var (response, error, statusCode) = await _requiredDocumentService.GetByCampIdAsync(
            campId, userId.Value, _currentUserService.IsAdmin, cancellationToken);

        if (response is null)
        {
            return this.ServiceError(error, statusCode);
        }

        return Ok(response);
    }

    [AllowTeam]
    [HttpPut("{campId}/required-documents/{documentId}")]
    [ApiKeyAllowed(ApiKeyAccess.Write, "Upravit požadovaný dokument")]
    [Authorize(Policy = PolicyNames.RequireOrganizer)]
    [ProducesResponseType(typeof(RequiredDocumentResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> UpdateRequiredDocument(
        Guid campId,
        Guid documentId,
        [FromBody] UpdateRequiredDocumentRequest request,
        CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return BadRequest(ModelState);
        }

        var userId = _currentUserService.UserId;
        if (userId is null)
        {
            return Forbid();
        }

        var isAdmin = _currentUserService.IsAdmin;

        var (response, error, statusCode) = await _requiredDocumentService.UpdateAsync(
            campId, documentId, userId.Value, isAdmin, request, cancellationToken);

        if (response is null)
        {
            return this.ServiceError(error, statusCode);
        }

        return Ok(response);
    }

    [AllowTeam]
    [HttpDelete("{campId}/required-documents/{documentId}")]
    [ApiKeyAllowed(ApiKeyAccess.Write, "Smazat požadovaný dokument")]
    [Authorize(Policy = PolicyNames.RequireOrganizer)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> DeleteRequiredDocument(
        Guid campId,
        Guid documentId,
        CancellationToken cancellationToken)
    {
        var userId = _currentUserService.UserId;
        if (userId is null)
        {
            return Forbid();
        }

        var isAdmin = _currentUserService.IsAdmin;

        var (error, statusCode) = await _requiredDocumentService.DeleteAsync(
            campId, documentId, userId.Value, isAdmin, cancellationToken);

        if (error is not null)
        {
            return this.ServiceError(error, statusCode);
        }

        return NoContent();
    }

    /// <summary>How the event treats the documents of the parents: whether the parent is told by e-mail that a document arrived (D-139). The admin reads.</summary>
    [AllowTeam]
    [HttpGet("{campId}/document-settings")]
    [ApiKeyAllowed(ApiKeyAccess.Read, "Zda rodič dostane e-mail o přijatém dokumentu")]
    [Authorize(Policy = PolicyNames.RequireOrganizer)]
    [ProducesResponseType(typeof(CampDocumentSettingsResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetCampDocumentSettings(Guid campId, CancellationToken cancellationToken)
    {
        var userId = _currentUserService.UserId;
        if (userId is null)
        {
            return Forbid();
        }

        var (response, error, statusCode) = await _requiredDocumentService.GetSettingsAsync(
            campId, userId.Value, _currentUserService.IsAdmin, cancellationToken);

        return response is null ? this.ServiceError(error, statusCode) : Ok(response);
    }

    /// <summary>Switches the confirmation of a received document on or off for the event (D-139). The admin does not write (D-050).</summary>
    [AllowTeam]
    [HttpPut("{campId}/document-settings")]
    [ApiKeyAllowed(ApiKeyAccess.Write, "Nastavit e-mail o přijatém dokumentu")]
    [Authorize(Policy = PolicyNames.RequireOrganizer)]
    [ProducesResponseType(typeof(CampDocumentSettingsResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> UpdateCampDocumentSettings(
        Guid campId,
        [FromBody] UpdateCampDocumentSettingsRequest request,
        CancellationToken cancellationToken)
    {
        var userId = _currentUserService.UserId;
        if (userId is null)
        {
            return Forbid();
        }

        var (response, error, statusCode) = await _requiredDocumentService.UpdateSettingsAsync(
            campId, userId.Value, _currentUserService.IsAdmin, request, cancellationToken);

        return response is null ? this.ServiceError(error, statusCode) : Ok(response);
    }
}
