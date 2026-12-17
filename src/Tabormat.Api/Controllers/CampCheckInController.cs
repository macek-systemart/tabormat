using Tabormat.Api.ApiKeys;
using Tabormat.Application.Authorization;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Shared.DTOs;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.Controllers;

/// <summary>
/// Nástupní kontrola akce (D-141): děti ze schválených přihlášek s platbou, dokumenty a papírovými originály, a jejich tištěný seznam (PDF bez rodných čísel, zdravotních údajů a pojišťovny).
/// Zápis originálů je u dokumentu přihlášky (<c>PUT api/applications/{id}/documents/{documentId}/original</c>).
/// </summary>
[ApiController]
[Route("api/Camps")]
public class CampCheckInController(
    ICampCheckInService checkIn,
    IPdfGeneratorService pdfGenerator,
    ICurrentUserService currentUser) : ControllerBase
{
    [HttpGet("{campId}/check-in")]
    [ApiKeyAllowed(ApiKeyAccess.Read, "Seznam k příjezdu na akci")]
    [Authorize(Policy = PolicyNames.RequireOrganizer)]
    [ProducesResponseType(typeof(CampCheckInResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetCheckIn(Guid campId, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId)
        {
            return Forbid();
        }

        var (response, error, statusCode) = await checkIn.GetCheckInAsync(campId, userId, currentUser.IsAdmin, cancellationToken);
        return response is null ? this.ServiceError(error, statusCode) : Ok(response);
    }

    /// <param name="campId">The event.</param>
    /// <param name="mode"><c>entry</c> (the list for the door, default) or <c>return</c> (the originals that were presented and are to be given back).</param>
    [HttpGet("{campId}/check-in/pdf")]
    [ApiKeyAllowed(ApiKeyAccess.Read, "Seznam k příjezdu v PDF")]
    [Authorize(Policy = PolicyNames.RequireOrganizer)]
    [ProducesResponseType(typeof(Stream), StatusCodes.Status200OK, "application/pdf")]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetCheckInPdf(Guid campId, [FromQuery] string? mode = null, CancellationToken cancellationToken = default)
    {
        if (currentUser.UserId is not { } userId)
        {
            return Forbid();
        }

        var pdfMode = (mode ?? "entry").Trim().ToLowerInvariant() switch
        {
            "entry" => CheckInPdfMode.Entry,
            "return" => CheckInPdfMode.Return,
            _ => (CheckInPdfMode?)null,
        };
        if (pdfMode is null)
        {
            return BadRequest(new { error = "Neplatný druh seznamu, použijte entry nebo return." });
        }

        var (data, error, statusCode) = await checkIn.GetCheckInPdfDataAsync(campId, userId, currentUser.IsAdmin, pdfMode.Value, cancellationToken);
        if (data is null)
        {
            return this.ServiceError(error, statusCode);
        }

        var fileName = pdfMode == CheckInPdfMode.Return ? "originaly-k-vraceni.pdf" : "nastupni-kontrola.pdf";
        return File(pdfGenerator.GenerateCheckInPdf(data), "application/pdf", fileName);
    }
}
