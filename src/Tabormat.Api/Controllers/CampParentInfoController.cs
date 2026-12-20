using Microsoft.AspNetCore.RateLimiting;
using Tabormat.Api.ApiKeys;
using Tabormat.Api.RateLimiting;
using Tabormat.Application.Authorization;
using Tabormat.Shared.DTOs;
using Tabormat.Application.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.Controllers;

/// <summary>
/// Informace pro rodiče u akce (D-123): co s sebou, kdy a kam přijet, kontakt během akce. Pořadatel je píše vlastním endpointem (ne přes celé PUT akce, které by přepsalo souběžné změny),
/// rodič s živou odeslanou přihláškou je čte.
/// </summary>
/// <remarks>Routa zůstává pod <c>api/Camps</c> jako ostatní části akce (kontrakt, D-037).</remarks>
[ApiController]
[Route("api/Camps")]
public class CampParentInfoController(ICampParentInfoService parentInfo, ICurrentUserService currentUser) : ControllerBase
{
    [AllowTeam]
    [HttpGet("{campId}/parent-info")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    [ApiKeyAllowed(ApiKeyAccess.Read, "Informace pro rodiče u akce")]
    [Authorize]
    [ProducesResponseType(typeof(CampParentInfoResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetParentInfo(Guid campId, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId)
        {
            return Forbid();
        }

        var (response, error, statusCode) = await parentInfo.GetAsync(campId, userId, currentUser.IsAdmin, cancellationToken);
        return response is null ? this.ServiceError(error, statusCode) : Ok(response);
    }

    [AllowTeam]
    [HttpPost("{campId}/parent-info/attachments")]
    [ApiKeyAllowed(ApiKeyAccess.Write, "Nahrát přílohu pokynů pro rodiče")]
    [Authorize(Policy = PolicyNames.RequireOrganizer)]
    [EnableRateLimiting(ApplicationFileRateLimits.Upload)]
    [ProducesResponseType(typeof(CampParentInfoAttachmentResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> UploadParentInfoAttachment(Guid campId, IFormFile file, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId)
        {
            return Forbid();
        }

        if (file is null)
        {
            return BadRequest(new { Error = "Vyberte soubor k nahrání." });
        }

        using var content = file.OpenReadStream();
        var (response, error, status) = await parentInfo.UploadAttachmentAsync(campId, userId, currentUser.IsAdmin, file.FileName, content, cancellationToken);
        return response is null ? this.ServiceError(error, status) : StatusCode(StatusCodes.Status201Created, response);
    }

    [AllowTeam]
    [HttpGet("{campId}/parent-info/attachments/{attachmentId:guid}")]
    [ApiKeyAllowed(ApiKeyAccess.Read, "Stáhnout přílohu pokynů pro rodiče")]
    [ApiKeySensitive]
    [Authorize]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    [ProducesResponseType(typeof(Stream), StatusCodes.Status200OK, "application/octet-stream")]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> DownloadParentInfoAttachment(Guid campId, Guid attachmentId, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId)
        {
            return Forbid();
        }

        var (content, name, type, error, status) = await parentInfo.DownloadAttachmentAsync(campId, attachmentId, userId, currentUser.IsAdmin, cancellationToken);
        if (content is null)
        {
            return this.ServiceError(error, status);
        }

        Response.Headers.XContentTypeOptions = "nosniff";
        return File(content, type!, name);
    }

    [AllowTeam]
    [HttpDelete("{campId}/parent-info/attachments/{attachmentId:guid}")]
    [ApiKeyAllowed(ApiKeyAccess.Write, "Odebrat přílohu pokynů pro rodiče")]
    [Authorize(Policy = PolicyNames.RequireOrganizer)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> DeleteParentInfoAttachment(Guid campId, Guid attachmentId, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId)
        {
            return Forbid();
        }

        var (error, status) = await parentInfo.DeleteAttachmentAsync(campId, attachmentId, userId, currentUser.IsAdmin, cancellationToken);
        return status == StatusCodes.Status204NoContent ? NoContent() : this.ServiceError(error, status);
    }

    [AllowTeam]
    [HttpPut("{campId}/parent-info")]
    [ApiKeyAllowed(ApiKeyAccess.Write, "Upravit informace pro rodiče u akce")]
    [Authorize(Policy = PolicyNames.RequireOrganizer)]
    [ProducesResponseType(typeof(CampParentInfoResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> UpdateParentInfo(Guid campId, [FromBody] UpdateCampParentInfoRequest request, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return BadRequest(ModelState);
        }

        if (currentUser.UserId is not { } userId)
        {
            return Forbid();
        }

        var (response, error, statusCode) = await parentInfo.UpdateAsync(campId, userId, currentUser.IsAdmin, request, cancellationToken);
        return response is null ? this.ServiceError(error, statusCode) : Ok(response);
    }
}
