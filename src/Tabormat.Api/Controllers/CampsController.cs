using Tabormat.Api.ApiKeys;
using Tabormat.Application.Authorization;
using Tabormat.Shared.DTOs;
using Tabormat.Application.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
public class CampsController : ControllerBase
{
    private readonly ICampService _campService;
    private readonly ICampPhotoService _campPhotoService;
    private readonly ICurrentUserService _currentUserService;
    private readonly IOrganizerPrivacyPolicyService _privacyPolicyService;

    public CampsController(
        ICampService campService,
        ICampPhotoService campPhotoService,
        ICurrentUserService currentUserService,
        IOrganizerPrivacyPolicyService privacyPolicyService)
    {
        _campService = campService;
        _campPhotoService = campPhotoService;
        _currentUserService = currentUserService;
        _privacyPolicyService = privacyPolicyService;
    }

    [HttpGet]
    [ApiKeyAllowed(ApiKeyAccess.Read, "Veřejný katalog akcí")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(PaginatedResponse<PublicCampListItemResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetPublicCamps(
        [FromQuery] string? search = null,
        [FromQuery] int? minAge = null,
        [FromQuery] int? maxAge = null,
        [FromQuery] DateTime? dateFrom = null,
        [FromQuery] DateTime? dateTo = null,
        [FromQuery] string? location = null,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 10,
        [FromQuery] string sortBy = "createdAt",
        CancellationToken cancellationToken = default)
    {
        var (response, error, statusCode) = await _campService.GetPublicCampsAsync(
            search, minAge, maxAge, dateFrom, dateTo, location, page, pageSize, sortBy, cancellationToken);

        return Ok(response);
    }

    [HttpGet("{campId}")]
    [ApiKeyAllowed(ApiKeyAccess.Read, "Detail akce")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(CampDetailResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetCampDetail(Guid campId, CancellationToken cancellationToken)
    {
        var userId = _currentUserService.UserId;
        var isAdmin = _currentUserService.IsAdmin;

        var (response, error, statusCode) = await _campService.GetCampDetailAsync(
            campId, userId, isAdmin, cancellationToken);

        if (response is null)
        {
            return this.ServiceError(error, statusCode);
        }

        return Ok(response);
    }

    [HttpPost]
    [ApiKeyAllowed(ApiKeyAccess.Write, "Založit akci")]
    [Authorize(Policy = PolicyNames.RequireOrganizer)]
    [ProducesResponseType(typeof(CreateCampResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> CreateCamp([FromBody] CreateCampRequest request, CancellationToken cancellationToken)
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

        var (response, error, statusCode) = await _campService.CreateCampAsync(userId.Value, _currentUserService.IsAdmin, request, cancellationToken);

        if (response is null)
        {
            return this.ServiceError(error, statusCode);
        }

        return StatusCode(statusCode, response);
    }

    [HttpPut("{campId}")]
    [ApiKeyAllowed(ApiKeyAccess.Write, "Upravit akci")]
    [Authorize(Policy = PolicyNames.RequireOrganizer)]
    [ProducesResponseType(typeof(UpdateCampResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> UpdateCamp(
        Guid campId,
        [FromBody] UpdateCampRequest request,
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

        var (response, error, statusCode) = await _campService.UpdateCampAsync(
            campId, userId.Value, isAdmin, request, cancellationToken);

        if (response is null)
        {
            return this.ServiceError(error, statusCode);
        }

        return Ok(response);
    }

    /// <summary>
    /// The conditions of opening the camp's registration and their state (B-027), read only: the camp detail and the
    /// camp form list what is missing; opening checks the same conditions again.
    /// </summary>
    [HttpGet("{campId}/registration-readiness")]
    [ApiKeyAllowed(ApiKeyAccess.Read, "Co chybí k otevření přihlašování")]
    [Authorize(Policy = PolicyNames.RequireOrganizer)]
    [ProducesResponseType(typeof(RegistrationReadinessResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetRegistrationReadiness(Guid campId, CancellationToken cancellationToken)
    {
        var userId = _currentUserService.UserId;
        if (userId is null)
        {
            return Forbid();
        }

        var (response, error, statusCode) = await _campService.GetRegistrationReadinessAsync(
            campId, userId.Value, _currentUserService.IsAdmin, cancellationToken);

        return response is null ? this.ServiceError(error, statusCode) : Ok(response);
    }

    [HttpPatch("{campId}/registration")]
    [ApiKeyAllowed(ApiKeyAccess.Write, "Otevřít nebo zavřít přihlašování")]
    [Authorize(Policy = PolicyNames.RequireOrganizer)]
    [ProducesResponseType(typeof(ToggleRegistrationResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> ToggleRegistration(
        Guid campId,
        [FromBody] ToggleRegistrationRequest request,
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

        var (response, error, statusCode) = await _campService.ToggleRegistrationAsync(
            campId, userId.Value, isAdmin, request, cancellationToken);

        if (response is null)
        {
            return this.ServiceError(error, statusCode);
        }

        return Ok(response);
    }

    [HttpPost("{campId}/photo")]
    [ApiKeyAllowed(ApiKeyAccess.Write, "Nahrát fotku akce")]
    [Authorize(Policy = PolicyNames.RequireOrganizer)]
    [ProducesResponseType(typeof(UploadCampPhotoResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> UploadPhoto(
        Guid campId,
        IFormFile file,
        CancellationToken cancellationToken)
    {
        if (file is null || file.Length == 0)
        {
            return BadRequest(new { Error = "Nebyl poskytnut žádný soubor." });
        }

        var userId = _currentUserService.UserId;
        if (userId is null)
        {
            return Forbid();
        }

        var isAdmin = _currentUserService.IsAdmin;

        using var stream = file.OpenReadStream();
        var (photoUrl, error, statusCode) = await _campPhotoService.UploadPhotoAsync(
            campId, userId.Value, isAdmin, file.FileName, stream, file.Length, cancellationToken);

        if (photoUrl is null)
        {
            return this.ServiceError(error, statusCode);
        }

        return Ok(new UploadCampPhotoResponse { PhotoUrl = photoUrl });
    }

    [HttpGet("{campId}/photo")]
    [ApiKeyAllowed(ApiKeyAccess.Read, "Fotka akce")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(Stream), StatusCodes.Status200OK, "image/jpeg", "image/png", "application/octet-stream")]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetPhoto(Guid campId, CancellationToken cancellationToken)
    {
        var (fileBytes, contentType, error, statusCode) = await _campPhotoService.GetPhotoAsync(campId, cancellationToken);

        if (fileBytes is null)
        {
            return this.ServiceError(error, statusCode);
        }

        return File(fileBytes, contentType!);
    }

    [HttpGet("{campId}/poster")]
    [ApiKeyAllowed(ApiKeyAccess.Read, "Plakát akce v PDF")]
    [Authorize(Policy = PolicyNames.RequireOrganizer)]
    [ProducesResponseType(typeof(Stream), StatusCodes.Status200OK, "application/pdf")]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> DownloadCampPoster(Guid campId, CancellationToken cancellationToken)
    {
        var userId = _currentUserService.UserId;
        if (userId is null)
        {
            return Forbid();
        }

        var isAdmin = _currentUserService.IsAdmin;

        var (pdfBytes, fileName, error, statusCode) = await _campService.GetCampPosterAsync(
            campId, userId.Value, isAdmin, cancellationToken);

        if (pdfBytes is null)
        {
            return this.ServiceError(error, statusCode);
        }

        return File(pdfBytes, "application/pdf", fileName);
    }

    [HttpDelete("{campId}")]
    [ApiKeyAllowed(ApiKeyAccess.Write, "Smazat akci")]
    [Authorize(Policy = PolicyNames.RequireOrganizer)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> DeleteCamp(Guid campId, CancellationToken cancellationToken)
    {
        var userId = _currentUserService.UserId;
        if (userId is null)
        {
            return Forbid();
        }

        var isAdmin = _currentUserService.IsAdmin;

        var (error, statusCode) = await _campService.DeleteCampAsync(
            campId, userId.Value, isAdmin, cancellationToken);

        if (error is not null)
        {
            return this.ServiceError(error, statusCode);
        }

        return NoContent();
    }

    [HttpGet("{campId}/privacy-policy")]
    [ApiKeyAllowed(ApiKeyAccess.Read, "Zásady zpracování údajů organizace, která akci pořádá")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(CampPrivacyInfoResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetCampPrivacyPolicy(Guid campId, CancellationToken cancellationToken)
    {
        var (response, error, statusCode) = await _privacyPolicyService.GetCampPrivacyInfoAsync(
            campId, cancellationToken);

        if (response is null)
        {
            return this.ServiceError(error, statusCode);
        }

        return Ok(response);
    }
}
