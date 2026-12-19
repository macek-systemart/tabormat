using Tabormat.Shared;
using Tabormat.Api.Demo;
using Tabormat.Application.Interfaces;
using Tabormat.Shared.DTOs;
using Tabormat.Application.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Tabormat.Api.Controllers;

/// <summary>Samoobslužný výmaz vlastního účtu rodiče (čl. 17 GDPR) a způsoby přihlášení k vlastnímu účtu (heslo, Google).</summary>
[ApiController]
[Route("api/account")]
public class AccountController : ControllerBase
{
    private readonly IAccountDeletionService _accountDeletionService;
    private readonly ICurrentUserService _currentUserService;
    private readonly IGoogleSignInService _google;
    private readonly IAuthService _authService;

    public AccountController(
        IAccountDeletionService accountDeletionService, ICurrentUserService currentUserService, IGoogleSignInService google, IAuthService authService)
    {
        _accountDeletionService = accountDeletionService;
        _currentUserService = currentUserService;
        _google = google;
        _authService = authService;
    }

    /// <summary>
    /// Smaže (anonymizuje) účet přihlášeného rodiče. Rozpracované přihlášky se smažou, odeslané přihlášky zůstávají
    /// pořadateli (správci údajů). Účet s odeslanou přihláškou na tábor, který ještě neskončil, smazat nelze (409).
    /// Účet s heslem potvrzuje heslem; účet bez hesla (založený přes Google) jen čerstvým přihlášením (403, když není).
    /// </summary>
    [HttpDelete]
    [DemoBlocked(DemoTexts.Accounts)]
    [Authorize]
    [EnableRateLimiting("password-check")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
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
        var (error, statusCode) = await _accountDeletionService.DeleteOwnAccountAsync(
            userId.Value, request.Password, _currentUserService.AuthenticatedAt, clientNetwork, cancellationToken);
        return statusCode == StatusCodes.Status204NoContent ? NoContent() : this.ServiceError(error, statusCode);
    }

    /// <summary>Jak se přihlášený uživatel přihlašuje: heslo, propojený Google, a zda je přihlášení čerstvé (posledních 15 minut).</summary>
    [HttpGet("sign-in-methods")]
    [Authorize]
    [ProducesResponseType(typeof(SignInMethodsResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> GetSignInMethods(CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
            return Unauthorized(new { Error = "Uživatel není přihlášen." });

        var methods = await _google.GetSignInMethodsAsync(userId, _currentUserService.AuthenticatedAt, cancellationToken);
        return methods is null ? Unauthorized(new { Error = "Uživatel není přihlášen." }) : Ok(methods);
    }

    /// <summary>
    /// První heslo účtu založeného přes Google (jen čerstvě přihlášený, 403 jinak). Odvolá ostatní relace a vrátí nový pár tokenů jako změna hesla;
    /// účet, který heslo má, ho mění formulářem změny hesla (409).
    /// </summary>
    [HttpPost("password")]
    [DemoBlocked(DemoTexts.Accounts)]
    [Authorize]
    [ProducesResponseType(typeof(ChangePasswordResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> SetPassword([FromBody] SetPasswordRequest request, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
            return BadRequest(ModelState);

        if (_currentUserService.UserId is not { } userId)
            return Unauthorized(new { Error = "Uživatel není přihlášen." });

        var (response, error, statusCode) = await _authService.SetPasswordAsync(userId, request, _currentUserService.AuthenticatedAt, cancellationToken);
        return response is null ? this.ServiceError(error, statusCode) : Ok(response);
    }

    /// <summary>Začne propojení účtu rodiče s Googlem (jen čerstvě přihlášený): adresa stránky Googlu a vazba na záložku.</summary>
    [HttpPost("external-logins/google")]
    [DemoBlocked(DemoTexts.Accounts)]
    [Authorize]
    [ProducesResponseType(typeof(GoogleSignInStartResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> StartGoogleLink(CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
            return Unauthorized(new { Error = "Uživatel není přihlášen." });

        var (response, error, statusCode) = await _google.StartLinkAsync(userId, _currentUserService.AuthenticatedAt, cancellationToken);
        return response is null ? this.ServiceError(error, statusCode) : Ok(response);
    }

    /// <summary>Dokončí propojení: lístek z návratu od Googlu a vazba záložky, která propojení začala; propojí jen účet, který ho začal.</summary>
    [HttpPost("external-logins/google/complete")]
    [DemoBlocked(DemoTexts.Accounts)]
    [Authorize]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> CompleteGoogleLink([FromBody] GoogleSignInCompleteRequest request, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
            return BadRequest(ModelState);

        if (_currentUserService.UserId is not { } userId)
            return Unauthorized(new { Error = "Uživatel není přihlášen." });

        var (error, statusCode) = await _google.CompleteLinkAsync(userId, request, cancellationToken);
        return statusCode == StatusCodes.Status204NoContent ? NoContent() : this.ServiceError(error, statusCode);
    }

    /// <summary>Odpojí Google; účet bez hesla ho odpojit nemůže (409), neměl by jak se přihlásit.</summary>
    [HttpDelete("external-logins/google")]
    [DemoBlocked(DemoTexts.Accounts)]
    [Authorize]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> UnlinkGoogle(CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
            return Unauthorized(new { Error = "Uživatel není přihlášen." });

        var (error, statusCode) = await _google.UnlinkAsync(userId, cancellationToken);
        return statusCode == StatusCodes.Status204NoContent ? NoContent() : this.ServiceError(error, statusCode);
    }
}
