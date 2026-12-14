using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Tabormat.Api.Demo;
using Tabormat.Application.Authorization;
using Tabormat.Application.Interfaces;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;

namespace Tabormat.Api.Controllers;

/// <summary>Výmaz účtu rodiče pořadatelem na žádost rodiče (čl. 17 GDPR): rodič napíše pořadateli e-mail, pořadatel ho vymaže ve svém nastavení.</summary>
[ApiController]
[Route("api/organizers/{organizerId:guid}/parent-erasure")]
[Authorize(Policy = PolicyNames.RequireOrganizer)]
public class OrganizerParentErasureController : ControllerBase
{
    private readonly IAccountDeletionService _accountDeletionService;
    private readonly ICurrentUserService _currentUserService;

    public OrganizerParentErasureController(IAccountDeletionService accountDeletionService, ICurrentUserService currentUserService)
    {
        _accountDeletionService = accountDeletionService;
        _currentUserService = currentUserService;
    }

    /// <summary>
    /// Nevratně anonymizuje účet rodiče s daným e-mailem: rozpracované přihlášky se smažou, odeslané zůstávají pořadateli (správci údajů);
    /// s <c>EraseApplicationData</c> se z nich vymažou i údaje o dítěti a rodině (přihlášky, faktury a platby zůstávají).
    /// Rodič musí mít u pořadatele odeslanou přihlášku, jinak je odpověď 404 (stejná jako pro neexistující účet). Rodič s odeslanou přihláškou na
    /// akci, která ještě neskončila, vymazat nejde (409). Administrátor za pořadatele nejedná (403).
    /// </summary>
    [HttpPost]
    [DemoBlocked(DemoTexts.ParentErasure)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> EraseParentAccount(Guid organizerId, [FromBody] EraseParentAccountRequest request, CancellationToken cancellationToken)
    {
        var userId = _currentUserService.UserId;
        if (userId is null)
            return Forbid();

        var (error, statusCode) = await _accountDeletionService.EraseParentAccountAsync(
            organizerId, userId.Value, _currentUserService.IsAdmin, request.ParentEmail, request.EraseApplicationData, cancellationToken);
        return statusCode == StatusCodes.Status204NoContent ? NoContent() : this.ServiceError(error, statusCode);
    }
}
