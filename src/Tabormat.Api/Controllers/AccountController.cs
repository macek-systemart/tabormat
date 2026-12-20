using Tabormat.Shared;
using Tabormat.Api.Demo;
using Tabormat.Api.RateLimiting;
using Tabormat.Application.Authorization;
using Tabormat.Application.Demo;
using Tabormat.Application.Interfaces;
using Tabormat.Shared.DTOs;
using Tabormat.Application.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Tabormat.Api.Controllers;

/// <summary>Samoobslužný výmaz vlastního účtu rodiče (čl. 17 GDPR) a způsoby přihlášení k vlastnímu účtu (heslo, Google, přístupové klíče).</summary>
[ApiController]
[Route("api/account")]
public class AccountController : ControllerBase
{
    private readonly IAccountDeletionService _accountDeletionService;
    private readonly ICurrentUserService _currentUserService;
    private readonly IGoogleSignInService _google;
    private readonly IAuthService _authService;
    private readonly IPasskeyService _passkeys;
    private readonly IDemoMode _demo;
    private readonly IParentProfileService _profile;

    public AccountController(
        IAccountDeletionService accountDeletionService, ICurrentUserService currentUserService, IGoogleSignInService google, IAuthService authService,
        IPasskeyService passkeys, IDemoMode demo, IParentProfileService profile)
    {
        _accountDeletionService = accountDeletionService;
        _currentUserService = currentUserService;
        _google = google;
        _authService = authService;
        _passkeys = passkeys;
        _demo = demo;
        _profile = profile;
    }

    /// <summary>Vlastní profil rodiče a ověřené doručování běžných zpráv.</summary>
    [HttpGet("profile")]
    [Authorize(Policy = PolicyNames.RequireParent)]
    [ProducesResponseType(typeof(ParentProfileResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> GetParentProfile(CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
            return Unauthorized(new { Error = "Uživatel není přihlášen." });
        var (profile, error, status) = await _profile.GetAsync(userId, cancellationToken);
        return profile is null ? this.ServiceError(error, status) : Ok(profile);
    }

    /// <summary>Uloží volitelné údaje pro nové přihlášky. Nemění doručování ani stávající přihlášky.</summary>
    [HttpPut("profile")]
    [DemoBlocked(DemoTexts.Accounts)]
    [Authorize(Policy = PolicyNames.RequireParent)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public Task<IActionResult> UpdateParentProfile([FromBody] ParentProfileRequest request, CancellationToken cancellationToken) =>
        ChangeProfileAsync(id => _profile.UpdateAsync(id, request, cancellationToken));

    /// <summary>Pošle ověřovací kód na jinou adresu. Nemění doručování.</summary>
    [HttpPost("contact-email/code")]
    [DemoBlocked(DemoTexts.Accounts)]
    [Authorize(Policy = PolicyNames.RequireParent)]
    [EnableRateLimiting("auth")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public Task<IActionResult> SendParentContactCode([FromBody] ParentContactCodeRequest request, CancellationToken cancellationToken) =>
        ChangeProfileAsync(id => _profile.SendCodeAsync(id, _currentUserService.AuthenticatedAt, request.Email, cancellationToken));

    /// <summary>Ověří novou adresu kódem nebo upraví volbu kopií u již ověřené adresy.</summary>
    [HttpPut("contact-email")]
    [DemoBlocked(DemoTexts.Accounts)]
    [Authorize(Policy = PolicyNames.RequireParent)]
    [EnableRateLimiting("auth")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public Task<IActionResult> SetParentContactEmail([FromBody] ParentContactRequest request, CancellationToken cancellationToken) =>
        ChangeProfileAsync(id => _profile.SetContactAsync(id, _currentUserService.AuthenticatedAt, request, cancellationToken));

    /// <summary>Obnoví doručování jen na přihlašovací adresu a zneplatní rozeslané kódy.</summary>
    [HttpDelete("contact-email")]
    [DemoBlocked(DemoTexts.Accounts)]
    [Authorize(Policy = PolicyNames.RequireParent)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public Task<IActionResult> RemoveParentContactEmail(CancellationToken cancellationToken) =>
        ChangeProfileAsync(id => _profile.RemoveContactAsync(id, _currentUserService.AuthenticatedAt, cancellationToken));

    private async Task<IActionResult> ChangeProfileAsync(Func<Guid, Task<(string? Error, int StatusCode)>> change)
    {
        if (!ModelState.IsValid)
            return BadRequest(ModelState);
        if (_currentUserService.UserId is not { } userId)
            return Unauthorized(new { Error = "Uživatel není přihlášen." });
        var (error, status) = await change(userId);
        return status == StatusCodes.Status204NoContent ? NoContent() : this.ServiceError(error, status);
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

    /// <summary>Jak se přihlášený uživatel přihlašuje: heslo, propojený Google, přístupové klíče, a zda je přihlášení čerstvé (posledních 15 minut).</summary>
    [HttpGet("sign-in-methods")]
    [Authorize]
    [ProducesResponseType(typeof(SignInMethodsResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> GetSignInMethods(CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
            return Unauthorized(new { Error = "Uživatel není přihlášen." });

        var methods = await _google.GetSignInMethodsAsync(userId, _currentUserService.AuthenticatedAt, cancellationToken);
        if (methods is null)
            return Unauthorized(new { Error = "Uživatel není přihlášen." });

        methods.Passkeys = await _passkeys.ListAsync(userId, cancellationToken);
        methods.PasskeysAvailable = _currentUserService.Role == nameof(Shared.Enums.UserRole.Parent) && !_demo.IsEnabled;
        return Ok(methods);
    }

    /// <summary>
    /// Začne přidání přístupového klíče přihlášenému rodiči (jen čerstvě přihlášený, 403 jinak; pořadatel 403): volby pro
    /// <c>navigator.credentials.create</c> a id žádosti, se kterým se vrací odpověď klíče.
    /// </summary>
    [HttpPost("passkeys/options")]
    [DemoBlocked(DemoTexts.Accounts)]
    [Authorize]
    [EnableRateLimiting(PasskeyRateLimits.Register)]
    [ProducesResponseType(typeof(PasskeyOptionsResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> StartPasskeyRegistration(CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
            return Unauthorized(new { Error = "Uživatel není přihlášen." });

        var (response, error, statusCode) = await _passkeys.StartRegistrationAsync(userId, _currentUserService.AuthenticatedAt, cancellationToken);
        return response is null ? this.ServiceError(error, statusCode) : Ok(response);
    }

    /// <summary>Dokončí přidání přístupového klíče: odpověď klíče na volby žádosti, kterou začal tento rodič (400 pro neplatnou nebo prošlou, 409 pro klíč už přidaný).</summary>
    [HttpPost("passkeys")]
    [DemoBlocked(DemoTexts.Accounts)]
    [Authorize]
    [ProducesResponseType(typeof(PasskeyResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> RegisterPasskey([FromBody] PasskeyRegisterRequest request, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
            return BadRequest(ModelState);

        if (_currentUserService.UserId is not { } userId)
            return Unauthorized(new { Error = "Uživatel není přihlášen." });

        var (response, error, statusCode) = await _passkeys.RegisterAsync(userId, request, cancellationToken);
        return response is null ? this.ServiceError(error, statusCode) : Ok(response);
    }

    /// <summary>Smaže vlastní přístupový klíč (cizí nebo neexistující 404).</summary>
    [HttpDelete("passkeys/{id:guid}")]
    [DemoBlocked(DemoTexts.Accounts)]
    [Authorize]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> DeletePasskey(Guid id, CancellationToken cancellationToken)
    {
        if (_currentUserService.UserId is not { } userId)
            return Unauthorized(new { Error = "Uživatel není přihlášen." });

        var (error, statusCode) = await _passkeys.DeleteAsync(userId, id, cancellationToken);
        return statusCode == StatusCodes.Status204NoContent ? NoContent() : this.ServiceError(error, statusCode);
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
    [EnableRateLimiting(GoogleLinkRateLimits.Start)]
    [ProducesResponseType(typeof(GoogleSignInStartResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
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
