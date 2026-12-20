using Tabormat.Api.ApiKeys;
using Tabormat.Shared;
using Tabormat.Api.Demo;
using Tabormat.Shared.DTOs;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Security;
using Tabormat.Application.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
public class AuthController : ControllerBase
{
    private readonly IAuthService _authService;
    private readonly ICurrentUserService _currentUserService;
    private readonly IPasswordResetRequestStore _passwordResetRequestStore;
    private readonly AccountMailLimiter _accountMailLimiter;
    private readonly ILogger<AuthController> _logger;

    public AuthController(
        IAuthService authService,
        ICurrentUserService currentUserService,
        IPasswordResetRequestStore passwordResetRequestStore,
        AccountMailLimiter accountMailLimiter,
        ILogger<AuthController> logger)
    {
        _authService = authService;
        _currentUserService = currentUserService;
        _passwordResetRequestStore = passwordResetRequestStore;
        _accountMailLimiter = accountMailLimiter;
        _logger = logger;
    }

    public const string ForgotPasswordAcceptedMessage = "Pokud účet existuje, odeslali jsme odkaz na reset hesla.";

    /// <summary>
    /// Registration with e-mail verification (D-059): 202 with the same body for a new and an existing e-mail; the e-mail
    /// carries a code (new account) or the notice that the account exists. 400 only for what the request itself shows.
    /// </summary>
    [HttpPost("register")]
    [DemoBlocked(DemoTexts.Accounts)]
    [AllowAnonymous]
    [EnableRateLimiting("auth")]
    [ProducesResponseType(typeof(MessageResponse), StatusCodes.Status202Accepted)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Register([FromBody] RegisterRequest request, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return BadRequest(ModelState);
        }

        var (response, error, statusCode) = await _authService.RegisterAsync(request, cancellationToken);

        if (response is null)
        {
            return this.ServiceError(error, statusCode);
        }

        return StatusCode(statusCode, response);
    }

    /// <summary>
    /// The code from the registration e-mail with the password of the registration (D-059): both right verify the e-mail
    /// and sign in (the same answer as a login). A wrong code or password (one message), an expired or used-up code is 400
    /// with a Czech message; an unknown e-mail answers like a wrong code.
    /// </summary>
    [HttpPost("verify-email")]
    [DemoBlocked(DemoTexts.Accounts)]
    [AllowAnonymous]
    [EnableRateLimiting("auth")]
    [ProducesResponseType(typeof(LoginResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> VerifyEmail([FromBody] VerifyEmailRequest request, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return BadRequest(ModelState);
        }

        var (response, error, statusCode) = await _authService.VerifyEmailAsync(request, cancellationToken);

        if (response is null)
        {
            return this.ServiceError(error, statusCode);
        }

        return Ok(response);
    }

    /// <summary>„Poslat nový kód“ (D-059): 202 with the same body for every e-mail.</summary>
    [HttpPost("resend-code")]
    [DemoBlocked(DemoTexts.Accounts)]
    [AllowAnonymous]
    [EnableRateLimiting("auth")]
    [ProducesResponseType(typeof(MessageResponse), StatusCodes.Status202Accepted)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> ResendVerificationCode([FromBody] ResendVerificationCodeRequest request, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return BadRequest(ModelState);
        }

        var (response, error, statusCode) = await _authService.ResendVerificationCodeAsync(request, cancellationToken);

        if (response is null)
        {
            return this.ServiceError(error, statusCode);
        }

        return StatusCode(statusCode, response);
    }

    [HttpPost("login")]
    [AllowAnonymous]
    [EnableRateLimiting("auth")]
    [ProducesResponseType(typeof(LoginResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Login([FromBody] LoginRequest request, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return BadRequest(ModelState);
        }

        // Ochrana přihlášení počítá pokusy pro dvojici (e-mail, síť klienta), viz LoginLockout. IP je za reverzní proxy z X-Forwarded-For.
        var clientNetwork = ClientNetwork.PartitionKey(HttpContext.Connection.RemoteIpAddress);
        var (response, error, statusCode) = await _authService.LoginAsync(request, clientNetwork, cancellationToken);

        if (response is null)
        {
            // 403 = the right password of an account whose e-mail is not verified yet (D-059); every other refusal 401.
            return statusCode == StatusCodes.Status403Forbidden
                ? StatusCode(StatusCodes.Status403Forbidden, new { Error = error })
                : Unauthorized(new { Error = error });
        }

        return Ok(response);
    }

    [HttpPost("forgot-password")]
    [DemoBlocked(DemoTexts.Accounts)]
    [AllowAnonymous]
    [EnableRateLimiting("auth")]
    [ProducesResponseType(typeof(MessageResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> ForgotPassword([FromBody] ForgotPasswordRequest request, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return BadRequest(ModelState);
        }

        // Žádost se jen trvale uloží a zpracuje na pozadí (PasswordResetRequestBackgroundService): odpověď je vždy
        // stejná a stejně rychlá, ať účet existuje, nebo ne (ochrana proti enumeraci účtů). Neuloženou žádost
        // nepotvrzujeme, uživatel ji musí zkusit znovu.
        // Na jednu adresu jdou nejvýš tři žádosti za hodinu (B-193), počítané při přijetí, ať účet existuje, nebo ne, a ne při
        // zpracování, které se po chybě opakuje. Žádost nad limit se neuloží a dostane tutéž odpověď.
        if (!_accountMailLimiter.TryAcquire(AccountMail.PasswordReset, request.Email))
        {
            _logger.LogInformation("Žádost o reset hesla se neuložila: adresa jich měla za poslední hodinu {Limit}.", AccountMailLimiter.PerHour);
            return Ok(new MessageResponse { Message = ForgotPasswordAcceptedMessage });
        }

        try
        {
            await _passwordResetRequestStore.AddAsync(request.Email, cancellationToken);
        }
        catch (Exception ex)
        {
            _accountMailLimiter.Release(AccountMail.PasswordReset, request.Email);
            if (ex is OperationCanceledException)
            {
                throw;
            }

            _logger.LogError(ex, "Žádost o reset hesla se nepodařilo uložit.");
            return StatusCode(StatusCodes.Status503ServiceUnavailable,
                new { Error = "Žádost o reset hesla se nepodařilo přijmout. Zkuste to prosím za chvíli znovu." });
        }

        return Ok(new MessageResponse { Message = ForgotPasswordAcceptedMessage });
    }

    [HttpPost("reset-password")]
    [DemoBlocked(DemoTexts.Accounts)]
    [AllowAnonymous]
    [EnableRateLimiting("auth")]
    [ProducesResponseType(typeof(ResetPasswordResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> ResetPassword([FromBody] ResetPasswordRequest request, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return BadRequest(ModelState);
        }

        // Síť, ze které reset proběhl, je na čas vyjmutá ze stropu neúspěšných přihlášení účtu (LoginLockout).
        var clientNetwork = ClientNetwork.PartitionKey(HttpContext.Connection.RemoteIpAddress);
        var (response, error, _) = await _authService.ResetPasswordAsync(request, clientNetwork, cancellationToken);

        return response is null ? BadRequest(new { Error = error }) : Ok(response);
    }

    /// <summary>
    /// Checks the e-mailed reset link when the reset page opens (B-030): 200 with <c>isValid</c> for every token, so the
    /// answer does not tell an unknown, used or expired token apart. It only reads; the reset itself checks again. The token
    /// comes in the body, never in the address (B-155).
    /// </summary>
    [HttpPost("reset-password/validate")]
    [AllowAnonymous]
    [EnableRateLimiting("auth")]
    [ProducesResponseType(typeof(PasswordResetTokenStatusResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> ValidateResetPasswordToken([FromBody] ValidateResetPasswordTokenRequest request, CancellationToken cancellationToken)
    {
        var isValid = await _authService.IsPasswordResetTokenValidAsync(request.Token, cancellationToken);
        return Ok(new PasswordResetTokenStatusResponse { IsValid = isValid });
    }

    [AllowTeam(IncludeViewers = true)]
    [HttpGet("me")]
    [ApiKeyAllowed(ApiKeyAccess.Read, "Účet, kterému klíč patří, a ID jeho organizace")]
    [Authorize]
    [ProducesResponseType(typeof(CurrentUserResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetCurrentUser(CancellationToken cancellationToken)
    {
        var userId = _currentUserService.UserId;
        if (userId is null)
        {
            return Unauthorized(new { Error = "Uživatel není přihlášen." });
        }

        var (response, error, statusCode) = await _authService.GetCurrentUserAsync(userId.Value, cancellationToken);

        if (response is null)
        {
            return NotFound(new { Error = error });
        }

        return Ok(response);
    }

    [HttpPost("refresh")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(LoginResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> RefreshToken([FromBody] RefreshTokenRequest request, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return BadRequest(ModelState);
        }

        var (response, error, statusCode) = await _authService.RefreshTokenAsync(request, cancellationToken);

        if (response is null)
        {
            return Unauthorized(new { Error = error });
        }

        return Ok(response);
    }

    [AllowTeam(IncludeViewers = true)]
    [HttpPost("change-password")]
    [DemoBlocked(DemoTexts.Accounts)]
    [Authorize]
    [EnableRateLimiting("password-check")]
    [ProducesResponseType(typeof(ChangePasswordResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> ChangePassword([FromBody] ChangePasswordRequest request, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return BadRequest(ModelState);
        }

        var userId = _currentUserService.UserId;
        if (userId is null)
        {
            return Unauthorized(new { Error = "Uživatel není přihlášen." });
        }

        // Odpověď nese nový pár tokenů: změna hesla odvolala všechny refresh tokeny včetně aktuální session. Ověření
        // aktuálního hesla počítá pokusy pro dvojici (e-mail, síť klienta) stejně jako přihlášení, viz LoginLockout.
        var clientNetwork = ClientNetwork.PartitionKey(HttpContext.Connection.RemoteIpAddress);
        var (response, error, statusCode) = await _authService.ChangePasswordAsync(userId.Value, request, clientNetwork, cancellationToken);

        if (response is null)
        {
            return statusCode == StatusCodes.Status429TooManyRequests
                ? StatusCode(StatusCodes.Status429TooManyRequests, new { Error = error })
                : BadRequest(new { Error = error });
        }

        return Ok(response);
    }

    [AllowTeam(IncludeViewers = true)]
    [HttpPost("revoke")]
    [Authorize]
    [ProducesResponseType(typeof(MessageResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> RevokeToken([FromBody] RevokeTokenRequest request, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return BadRequest(ModelState);
        }

        var (error, statusCode) = await _authService.RevokeTokenAsync(request, cancellationToken);

        if (error is not null)
        {
            return BadRequest(new { Error = error });
        }

        return Ok(new MessageResponse { Message = "Token byl úspěšně zneplatněn." });
    }
}
