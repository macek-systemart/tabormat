using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Tabormat.Api.ApiKeys;
using Tabormat.Application.Authorization;
using Tabormat.Application.Interfaces;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.Controllers;

/// <summary>
/// The consent texts of the organizer that a parent confirms in an application (the processing of personal data, the privacy policy, the self-departure of a
/// child). Only the texts used by a registration are required.
/// </summary>
[ApiController]
[Route("api/organizers/{organizerId:guid}/consent-texts")]
public class OrganizerConsentTextsController : ControllerBase
{
    private readonly IOrganizerConsentTextsService _consentTextsService;
    private readonly ICurrentUserService _currentUserService;

    public OrganizerConsentTextsController(IOrganizerConsentTextsService consentTextsService, ICurrentUserService currentUserService)
    {
        _consentTextsService = consentTextsService;
        _currentUserService = currentUserService;
    }

    /// <summary>The saved texts and their versions; empty texts with version 0 while the organizer has saved none. The admin reads.</summary>
    [HttpGet]
    [ApiKeyAllowed(ApiKeyAccess.Read, "Texty souhlasů organizace")]
    [Authorize]
    [ProducesResponseType(typeof(OrganizerConsentTextsResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetOrganizerConsentTexts(Guid organizerId, CancellationToken cancellationToken)
    {
        var userId = _currentUserService.UserId;
        if (userId is null)
            return Forbid();

        var (response, error, statusCode) = await _consentTextsService.GetAsync(organizerId, userId.Value, _currentUserService.IsAdmin, cancellationToken);
        return response is null ? this.ServiceError(error, statusCode) : Ok(response);
    }

    [HttpGet("~/api/organizers/{organizerId:guid}/consent-library")]
    [Authorize(Policy = PolicyNames.RequireOrganizer)]
    [AllowTeam]
    [ProducesResponseType(typeof(List<ConsentRevisionResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> ListConsentRevisions(Guid organizerId, CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId) return Forbid();
        var (response, error, status) = await _consentTextsService.ListRevisionsAsync(organizerId, userId, _currentUserService.IsAdmin, cancellationToken);
        return response is null ? this.ServiceError(error, status) : Ok(response);
    }

    [HttpPost("~/api/organizers/{organizerId:guid}/consent-library")]
    [Authorize(Policy = PolicyNames.RequireOrganizer)]
    [ProducesResponseType(typeof(ConsentRevisionResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> CreateConsentRevision(Guid organizerId, [FromBody] CreateConsentRevisionRequest body, CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId) return Forbid();
        var (response, error, status) = await _consentTextsService.CreateRevisionAsync(organizerId, userId, _currentUserService.IsAdmin, body, cancellationToken);
        return response is null ? this.ServiceError(error, status) : Ok(response);
    }

    /// <summary>
    /// Saves non-blank texts (10–4 000 characters each). Only a text whose wording changed gets a new version: the consents given to its old wording must be
    /// confirmed again in drafts, while a sent application keeps the wording it agreed to. The admin does not act for the organizer (403).
    /// </summary>
    [HttpPut]
    [ApiKeyAllowed(ApiKeyAccess.Write, "Upravit texty souhlasů organizace")]
    [Authorize(Policy = PolicyNames.RequireOrganizer)]
    [ProducesResponseType(typeof(OrganizerConsentTextsResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> UpdateOrganizerConsentTexts(
        Guid organizerId, [FromBody] UpdateOrganizerConsentTextsRequest request, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
            return BadRequest(ModelState);

        var userId = _currentUserService.UserId;
        if (userId is null)
            return Forbid();

        var (response, error, statusCode) = await _consentTextsService.UpdateAsync(
            organizerId, userId.Value, _currentUserService.IsAdmin, request, cancellationToken);
        return response is null ? this.ServiceError(error, statusCode) : Ok(response);
    }
}
