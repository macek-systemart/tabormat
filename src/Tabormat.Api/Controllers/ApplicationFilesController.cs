using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using System.ComponentModel.DataAnnotations;
using Tabormat.Api.ApiKeys;
using Tabormat.Api.RateLimiting;
using Tabormat.Application.Authorization;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Services;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.Controllers;

/// <summary>
/// The "Další soubory" of an application (D-098): files the organizer saved from an e-mail of his mailbox or added by hand, and files the parent added to his
/// own submitted application (D-103). Its parent, the organizer of its camp and the admin read them (as the documents of the application); the organizer adds
/// and deletes any of them, the parent adds his own and deletes only those, the admin is refused every write (D-050).
/// </summary>
[ApiController]
[Route("api/applications/{applicationId:guid}/files")]
public class ApplicationFilesController : ControllerBase
{
    private readonly IApplicationFileService _files;
    private readonly ICurrentUserService _currentUserService;

    public ApplicationFilesController(IApplicationFileService files, ICurrentUserService currentUserService)
    {
        _files = files;
        _currentUserService = currentUserService;
    }

    /// <summary>The files of the application, the oldest first. The note of a file is only for the organizer.</summary>
    [AllowTeam]
    [HttpGet]
    [ApiKeyAllowed(ApiKeyAccess.Read, "Soubory přihlášky")]
    [Authorize]
    [ProducesResponseType(typeof(List<ApplicationFileResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetApplicationFiles(Guid applicationId, CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
            return Forbid();

        var (response, error, statusCode) = await _files.GetFilesAsync(
            applicationId, userId, _currentUserService.Role ?? string.Empty, _currentUserService.IsAdmin, cancellationToken);

        return response is null ? this.ServiceError(error, statusCode) : Ok(response);
    }

    /// <summary>Downloads the file: always an attachment, with the type of the server-side whitelist.</summary>
    [AllowTeam]
    [HttpGet("{fileId:guid}/file")]
    [ApiKeyAllowed(ApiKeyAccess.Read, "Obsah souboru přihlášky")]
    [ApiKeySensitive]
    [Authorize]
    [ProducesResponseType(typeof(Stream), StatusCodes.Status200OK, "application/octet-stream")]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetApplicationFile(Guid applicationId, Guid fileId, CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
            return Forbid();

        var (bytes, fileName, contentType, error, statusCode) = await _files.GetFileAsync(
            applicationId, fileId, userId, _currentUserService.Role ?? string.Empty, _currentUserService.IsAdmin, cancellationToken);

        if (bytes is null)
            return this.ServiceError(error, statusCode);

        Response.Headers.XContentTypeOptions = "nosniff";
        return File(bytes, contentType ?? "application/octet-stream", fileName);
    }

    /// <summary>Deletes the file, row and file on the disk; the organizer of the camp only.</summary>
    [AllowTeam]
    [HttpDelete("{fileId:guid}")]
    [ApiKeyAllowed(ApiKeyAccess.Write, "Smazat soubor přihlášky")]
    [Authorize(Policy = PolicyNames.RequireOrganizer)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> DeleteApplicationFile(Guid applicationId, Guid fileId, CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
            return Forbid();

        var (error, statusCode) = await _files.DeleteFileAsync(applicationId, fileId, userId, _currentUserService.IsAdmin, cancellationToken);
        return statusCode == StatusCodes.Status204NoContent ? NoContent() : this.ServiceError(error, statusCode);
    }

    /// <summary>
    /// The organizer adds a file to an application of his camp by hand (B-291): the same type, size and content checks as for a file saved from the mailbox,
    /// and an optional note only he sees. 201 with the file; the admin is refused.
    /// </summary>
    [AllowTeam]
    [HttpPost]
    [ApiKeyAllowed(ApiKeyAccess.Write, "Nahrát soubor k přihlášce")]
    [Authorize(Policy = PolicyNames.RequireOrganizer)]
    [EnableRateLimiting(ApplicationFileRateLimits.Upload)]
    [ProducesResponseType(typeof(ApplicationFileResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> UploadApplicationFile(
        Guid applicationId,
        IFormFile file,
        [FromForm, StringLength(ApplicationFileService.NoteMaxLength)] string? note,
        CancellationToken cancellationToken)
    {
        if (file is null || file.Length == 0)
            return BadRequest(new { Error = "Nebyl poskytnut žádný soubor." });

        if (_currentUserService.UserId is not { } userId)
            return Forbid();

        using var stream = file.OpenReadStream();
        var (response, error, statusCode) = await _files.AddByOrganizerAsync(
            applicationId, userId, _currentUserService.IsAdmin, file.FileName, stream, note, cancellationToken);

        return response is null ? this.ServiceError(error, statusCode) : StatusCode(StatusCodes.Status201Created, response);
    }

    /// <summary>
    /// The parent adds a file to his own submitted application (B-290): the same type, size and content checks, at most 20 files of his per application,
    /// no note, no notice to the organizer. 201 with the file; the admin is refused.
    /// </summary>
    [HttpPost("by-parent")]
    [Authorize(Policy = PolicyNames.RequireParent)]
    [EnableRateLimiting(ApplicationFileRateLimits.Upload)]
    [ProducesResponseType(typeof(ApplicationFileResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> UploadParentApplicationFile(Guid applicationId, IFormFile file, CancellationToken cancellationToken)
    {
        if (file is null || file.Length == 0)
            return BadRequest(new { Error = "Nebyl poskytnut žádný soubor." });

        if (_currentUserService.UserId is not { } userId)
            return Forbid();

        using var stream = file.OpenReadStream();
        var (response, error, statusCode) = await _files.AddByParentAsync(
            applicationId, userId, _currentUserService.IsAdmin, file.FileName, stream, cancellationToken);

        return response is null ? this.ServiceError(error, statusCode) : StatusCode(StatusCodes.Status201Created, response);
    }

    /// <summary>Deletes a file the parent added to his own application (row and file on the disk); a file of the organizer is refused (403).</summary>
    [HttpDelete("{fileId:guid}/by-parent")]
    [Authorize(Policy = PolicyNames.RequireParent)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> DeleteParentApplicationFile(Guid applicationId, Guid fileId, CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
            return Forbid();

        var (error, statusCode) = await _files.DeleteByParentAsync(applicationId, fileId, userId, _currentUserService.IsAdmin, cancellationToken);
        return statusCode == StatusCodes.Status204NoContent ? NoContent() : this.ServiceError(error, statusCode);
    }
}
