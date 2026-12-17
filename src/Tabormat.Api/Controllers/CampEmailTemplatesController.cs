using Tabormat.Api.ApiKeys;
using Tabormat.Application.Authorization;
using Tabormat.Shared.DTOs;
using Tabormat.Application.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.Controllers;

/// <summary>E-mailové šablony tábora (přepis systémové šablony pro jeden tábor) a jejich náhled.</summary>
/// <remarks>Routy zůstávají pod <c>api/Camps</c> beze změny (kontrakt, D-037); odděleno z <c>CampsController</c> (audit A10).</remarks>
[ApiController]
[Route("api/Camps")]
public class CampEmailTemplatesController : ControllerBase
{
    private readonly ICampEmailTemplateService _campEmailTemplateService;
    private readonly ICurrentUserService _currentUserService;

    public CampEmailTemplatesController(
        ICampEmailTemplateService campEmailTemplateService,
        ICurrentUserService currentUserService)
    {
        _campEmailTemplateService = campEmailTemplateService;
        _currentUserService = currentUserService;
    }

    [HttpGet("{campId}/email-templates")]
    [ApiKeyAllowed(ApiKeyAccess.Read, "Šablony e-mailů akce")]
    [Authorize(Policy = PolicyNames.RequireOrganizer)]
    [ProducesResponseType(typeof(List<CampEmailTemplateListResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetEmailTemplates(Guid campId, CancellationToken cancellationToken)
    {
        var userId = _currentUserService.UserId;
        if (userId is null)
        {
            return Forbid();
        }

        var isAdmin = _currentUserService.IsAdmin;

        var (response, error, statusCode) = await _campEmailTemplateService.GetAllAsync(
            campId, userId.Value, isAdmin, cancellationToken);

        if (response is null)
        {
            return this.ServiceError(error, statusCode);
        }

        return Ok(response);
    }

    [HttpGet("{campId}/email-templates/{templateCode}")]
    [ApiKeyAllowed(ApiKeyAccess.Read, "Detail šablony e-mailu")]
    [Authorize(Policy = PolicyNames.RequireOrganizer)]
    [ProducesResponseType(typeof(CampEmailTemplateDetailResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetEmailTemplate(Guid campId, string templateCode, CancellationToken cancellationToken)
    {
        var userId = _currentUserService.UserId;
        if (userId is null)
        {
            return Forbid();
        }

        var isAdmin = _currentUserService.IsAdmin;

        var (response, error, statusCode) = await _campEmailTemplateService.GetByCodeAsync(
            campId, templateCode, userId.Value, isAdmin, cancellationToken);

        if (response is null)
        {
            return this.ServiceError(error, statusCode);
        }

        return Ok(response);
    }

    [HttpPut("{campId}/email-templates/{templateCode}")]
    [ApiKeyAllowed(ApiKeyAccess.Write, "Upravit šablonu e-mailu akce")]
    [Authorize(Policy = PolicyNames.RequireOrganizer)]
    [ProducesResponseType(typeof(CampEmailTemplateDetailResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> UpsertEmailTemplate(
        Guid campId,
        string templateCode,
        [FromBody] UpsertCampEmailTemplateRequest request,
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

        var (response, error, statusCode) = await _campEmailTemplateService.UpsertAsync(
            campId, templateCode, userId.Value, isAdmin, request, cancellationToken);

        if (response is null)
        {
            return this.ServiceError(error, statusCode);
        }

        return Ok(response);
    }

    [HttpDelete("{campId}/email-templates/{templateCode}")]
    [ApiKeyAllowed(ApiKeyAccess.Write, "Vrátit šablonu e-mailu na výchozí znění")]
    [Authorize(Policy = PolicyNames.RequireOrganizer)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> DeleteEmailTemplate(
        Guid campId,
        string templateCode,
        CancellationToken cancellationToken)
    {
        var userId = _currentUserService.UserId;
        if (userId is null)
        {
            return Forbid();
        }

        var isAdmin = _currentUserService.IsAdmin;

        var (error, statusCode) = await _campEmailTemplateService.DeleteAsync(
            campId, templateCode, userId.Value, isAdmin, cancellationToken);

        if (error is not null)
        {
            return this.ServiceError(error, statusCode);
        }

        return NoContent();
    }

    [HttpGet("{campId}/email-templates/{templateCode}/preview")]
    [ApiKeyAllowed(ApiKeyAccess.Read, "Náhled šablony e-mailu")]
    [Authorize(Policy = PolicyNames.RequireOrganizer)]
    [ProducesResponseType(typeof(RenderedEmailResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> PreviewEmailTemplate(
        Guid campId,
        string templateCode,
        [FromQuery] Guid? applicationId,
        CancellationToken cancellationToken)
    {
        var userId = _currentUserService.UserId;
        if (userId is null)
        {
            return Forbid();
        }

        var isAdmin = _currentUserService.IsAdmin;

        var (response, error, statusCode) = await _campEmailTemplateService.GetPreviewAsync(
            campId, templateCode, applicationId, userId.Value, isAdmin, cancellationToken);

        if (response is null)
        {
            return this.ServiceError(error, statusCode);
        }

        return Ok(response);
    }
}
