using Tabormat.Shared;
using Tabormat.Api.Demo;
using Tabormat.Application.Interfaces;
using Tabormat.Shared.DTOs;
using Tabormat.Application.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Tabormat.Api.Controllers;

/// <summary>Samoobslužný výmaz vlastního účtu rodiče (čl. 17 GDPR).</summary>
[ApiController]
[Route("api/account")]
public class AccountController : ControllerBase
{
    private readonly IAccountDeletionService _accountDeletionService;
    private readonly ICurrentUserService _currentUserService;

    public AccountController(IAccountDeletionService accountDeletionService, ICurrentUserService currentUserService)
    {
        _accountDeletionService = accountDeletionService;
        _currentUserService = currentUserService;
    }

    /// <summary>
    /// Smaže (anonymizuje) účet přihlášeného rodiče. Rozpracované přihlášky se smažou, odeslané přihlášky zůstávají
    /// pořadateli (správci údajů). Účet s odeslanou přihláškou na tábor, který ještě neskončil, smazat nelze (409).
    /// </summary>
    [HttpDelete]
    [DemoBlocked(DemoTexts.Accounts)]
    [Authorize]
    [EnableRateLimiting("password-check")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> DeleteOwnAccount([FromBody] DeleteAccountRequest request, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
            return BadRequest(ModelState);

        var userId = _currentUserService.UserId;
        if (userId is null)
            return Unauthorized(new { Error = "Uživatel není přihlášen." });

        // Heslo se ověřuje přes počítadla přihlášení (LoginLockout): pokusy se počítají pro dvojici (e-mail, síť klienta).
        var clientNetwork = ClientNetwork.PartitionKey(HttpContext.Connection.RemoteIpAddress);
        var (error, statusCode) = await _accountDeletionService.DeleteOwnAccountAsync(userId.Value, request.Password, clientNetwork, cancellationToken);
        return statusCode == StatusCodes.Status204NoContent ? NoContent() : this.ServiceError(error, statusCode);
    }
}
