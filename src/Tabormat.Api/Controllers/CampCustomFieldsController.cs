using Tabormat.Api.ApiKeys;
using Tabormat.Application.Authorization;
using Tabormat.Shared.DTOs;
using Tabormat.Application.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.Controllers;

/// <summary>Vlastní pole přihlášky definovaná pořadatelem tábora.</summary>
/// <remarks>Routy zůstávají pod <c>api/Camps</c> beze změny (kontrakt, D-037); odděleno z <c>CampsController</c> (audit A10).</remarks>
[ApiController]
[Route("api/Camps")]
public class CampCustomFieldsController : ControllerBase
{
    /// <summary>The refusal of a key of the REST API without the sensitive data that asks to take the mark off a question.</summary>
    public const string SensitiveMarkError = "Klíč API bez citlivých údajů nemůže zrušit označení citlivé otázky.";

    private readonly ICustomFieldService _customFieldService;
    private readonly ICurrentUserService _currentUserService;

    public CampCustomFieldsController(
        ICustomFieldService customFieldService,
        ICurrentUserService currentUserService)
    {
        _customFieldService = customFieldService;
        _currentUserService = currentUserService;
    }

    [AllowTeam]
    [HttpPost("{campId}/custom-fields")]
    [ApiKeyAllowed(ApiKeyAccess.Write, "Přidat vlastní otázku do přihlášky")]
    [Authorize(Policy = PolicyNames.RequireOrganizer)]
    [ProducesResponseType(typeof(CustomFieldResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> CreateCustomField(
        Guid campId,
        [FromBody] CreateCustomFieldRequest request,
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

        var (response, error, statusCode) = await _customFieldService.CreateAsync(
            campId, userId.Value, isAdmin, request, cancellationToken);

        if (response is null)
        {
            return this.ServiceError(error, statusCode);
        }

        return StatusCode(statusCode, response);
    }

    [AllowTeam]
    [HttpGet("{campId}/custom-fields")]
    [ApiKeyAllowed(ApiKeyAccess.Read, "Vlastní otázky akce")]
    [Authorize]
    [ProducesResponseType(typeof(List<CustomFieldResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetCustomFields(Guid campId, CancellationToken cancellationToken)
    {
        var userId = _currentUserService.UserId;
        if (userId is null)
        {
            return Forbid();
        }

        var (response, error, statusCode) = await _customFieldService.GetByCampIdAsync(
            campId, userId.Value, _currentUserService.IsAdmin, cancellationToken);

        if (response is null)
        {
            return this.ServiceError(error, statusCode);
        }

        return Ok(response);
    }

    [AllowTeam]
    [HttpGet("{campId}/custom-fields/{fieldId}")]
    [ApiKeyAllowed(ApiKeyAccess.Read, "Detail vlastní otázky")]
    [Authorize]
    [ProducesResponseType(typeof(CustomFieldResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetCustomField(Guid campId, Guid fieldId, CancellationToken cancellationToken)
    {
        var userId = _currentUserService.UserId;
        if (userId is null)
        {
            return Forbid();
        }

        var (response, error, statusCode) = await _customFieldService.GetByIdAsync(
            campId, fieldId, userId.Value, _currentUserService.IsAdmin, cancellationToken);

        if (response is null)
        {
            return this.ServiceError(error, statusCode);
        }

        return Ok(response);
    }

    [AllowTeam]
    [HttpPut("{campId}/custom-fields/{fieldId}")]
    [ApiKeyAllowed(ApiKeyAccess.Write, "Upravit vlastní otázku")]
    [Authorize(Policy = PolicyNames.RequireOrganizer)]
    [ProducesResponseType(typeof(CustomFieldResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> UpdateCustomField(
        Guid campId,
        Guid fieldId,
        [FromBody] UpdateCustomFieldRequest request,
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

        // A key without the sensitive data must not open it: taking the mark off a question would give it the answers. The service keeps the mark under the save as well.
        var hidesSensitive = ApiKeyAuth.HidesSensitiveData(User);
        if (hidesSensitive && request.IsSensitive == false
            && (await _customFieldService.GetByIdAsync(campId, fieldId, userId.Value, isAdmin, cancellationToken)).Response is { IsSensitive: true })
        {
            return this.ServiceError(SensitiveMarkError, StatusCodes.Status403Forbidden);
        }

        var (response, error, statusCode) = await _customFieldService.UpdateAsync(
            campId, fieldId, userId.Value, isAdmin, request, onlyTurnSensitivityOn: hidesSensitive, cancellationToken: cancellationToken);

        if (response is null)
        {
            return this.ServiceError(error, statusCode);
        }

        return Ok(response);
    }

    [AllowTeam]
    [HttpDelete("{campId}/custom-fields/{fieldId}")]
    [ApiKeyAllowed(ApiKeyAccess.Write, "Smazat vlastní otázku")]
    [Authorize(Policy = PolicyNames.RequireOrganizer)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> DeleteCustomField(
        Guid campId,
        Guid fieldId,
        CancellationToken cancellationToken)
    {
        var userId = _currentUserService.UserId;
        if (userId is null)
        {
            return Forbid();
        }

        var isAdmin = _currentUserService.IsAdmin;

        var (error, statusCode) = await _customFieldService.DeleteAsync(
            campId, fieldId, userId.Value, isAdmin, cancellationToken);

        if (error is not null)
        {
            return this.ServiceError(error, statusCode);
        }

        return NoContent();
    }
}
