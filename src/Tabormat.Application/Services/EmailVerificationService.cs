using System.Globalization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Application.Settings;
using Tabormat.Domain.Entities;

namespace Tabormat.Application.Services;

/// <inheritdoc cref="IEmailVerificationService"/>
public class EmailVerificationService : IEmailVerificationService
{
    public const string CodeTemplate = "email-verification";
    public const string ExistingAccountTemplate = "registration-existing-account";
    public const string ContactCodeTemplate = "parent-contact-verification";

    private readonly IEmailVerificationCodeRepository _codes;
    private readonly IEmailQueueService _emailQueue;
    private readonly IEmailTemplateRenderer _renderer;
    private readonly IPasswordHasher _passwordHasher;
    private readonly EmailVerificationSettings _settings;
    private readonly string _frontendBaseUrl;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<EmailVerificationService> _logger;

    public EmailVerificationService(
        IEmailVerificationCodeRepository codes,
        IEmailQueueService emailQueue,
        IEmailTemplateRenderer renderer,
        IPasswordHasher passwordHasher,
        IOptions<EmailVerificationSettings> settings,
        IOptions<FrontendSettings> frontendSettings,
        TimeProvider timeProvider,
        ILogger<EmailVerificationService> logger)
    {
        _codes = codes;
        _emailQueue = emailQueue;
        _renderer = renderer;
        _passwordHasher = passwordHasher;
        _settings = settings.Value;
        _frontendBaseUrl = frontendSettings.Value.BaseUrl.TrimEnd('/');
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public Task<bool> TrySendCodeAsync(User user, CancellationToken cancellationToken = default) =>
        IssueAsync(user, null, cancellationToken);

    public Task<bool> TrySendContactCodeAsync(User user, string address, CancellationToken cancellationToken = default) =>
        IssueAsync(user, address, cancellationToken);

    // Different purposes even if exactly the same six digits happen to be issued. The pending address is never stored in the account.
    private static string Bind(string code, string? contact) => contact is null ? code : $"contact:{contact}:{code}";

    private async Task<bool> IssueAsync(User user, string? contact, CancellationToken cancellationToken)
    {
        var now = UtcNow();
        if (await _codes.CountCreatedSinceAsync(user.Id, now.AddHours(-1), cancellationToken) >= _settings.MaxCodesPerHour)
        {
            // The registration and „Poslat nový kód“ answer the same either way; the owner still has the last code.
            _logger.LogInformation("E-mail verification code for user {UserId} not sent: hourly limit reached", user.Id);
            return false;
        }

        await _codes.RevokeOpenAsync(user.Id, now, cancellationToken);
        var code = VerificationCodes.Generate();
        await _codes.AddAsync(new EmailVerificationCode
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            // Bound to this registration: the next registration of the pending account changes the stamp.
            CodeHash = VerificationCodes.Hash(user.Id, user.SecurityStamp, Bind(code, contact)),
            CreatedAt = now,
            ExpiresAt = now.AddMinutes(_settings.CodeLifetimeMinutes),
        }, cancellationToken);
        await _codes.SaveChangesAsync(cancellationToken);

        if (contact is not null)
        {
            // Fixed security message, not an organizer-editable template. No sign-in link, account name or child data.
            return await _emailQueue.PublishEmailAsync(new EmailMessage
            {
                TemplateCode = ContactCodeTemplate,
                To = contact,
                ToName = contact,
                Subject = "Ověřte kontaktní e-mail pro zprávy od pořadatele",
                Body = $"Kód pro nastavení kontaktního e-mailu je {code}. Platí {_settings.CodeLifetimeMinutes} minut. "
                    + "Zadejte ho pouze v nastavení vlastního účtu. Pokud jste o změnu nežádali, zprávu ignorujte a kód nikomu nesdělujte.",
                Priority = 1,
            }, cancellationToken);
        }

        // The code travels in the fragment: browsers never send it to the server, so it stays out of proxy access logs
        // (B-155); the page reads it and posts it.
        var verifyLink = $"{_frontendBaseUrl}/auth/verify-email#email={Uri.EscapeDataString(user.Email)}&code={code}";
        var validMinutes = _settings.CodeLifetimeMinutes.ToString(CultureInfo.InvariantCulture);
        await SendAsync(CodeTemplate, user.Email, new Dictionary<string, string>
        {
            ["code"] = code,
            ["verifyLink"] = verifyLink,
            ["email"] = user.Email,
            ["validMinutes"] = validMinutes,
        },
        "Ověřte svůj e-mail",
        $"Pro dokončení registrace účtu {user.Email} zadejte ověřovací kód {code}, nebo otevřete odkaz: {verifyLink} "
            + $"Kód platí {validMinutes} minut.",
        cancellationToken);
        return true;
    }

    public Task SendExistingAccountNoticeAsync(User user, CancellationToken cancellationToken = default)
    {
        var loginLink = $"{_frontendBaseUrl}/auth/login";
        var forgotPasswordLink = $"{_frontendBaseUrl}/auth/forgot-password";
        return SendAsync(ExistingAccountTemplate, user.Email, new Dictionary<string, string>
        {
            ["email"] = user.Email,
            ["loginLink"] = loginLink,
            ["forgotPasswordLink"] = forgotPasswordLink,
        },
        "Účet s tímto e-mailem už máte",
        $"Účet s adresou {user.Email} už máte, nový proto nevznikl. Přihlaste se: {loginLink} "
            + $"Heslo si nepamatujete? Nastavte si nové: {forgotPasswordLink}",
        cancellationToken);
    }

    public Task RevokeCodesAsync(User user, CancellationToken cancellationToken = default) =>
        _codes.RevokeOpenAsync(user.Id, UtcNow(), cancellationToken);

    public Task<VerificationCodeCheck> CheckCodeAsync(User user, string code, string password, CancellationToken cancellationToken = default) =>
        CheckAsync(user, code, password, null, cancellationToken);

    public Task<VerificationCodeCheck> CheckContactCodeAsync(User user, string address, string code, CancellationToken cancellationToken = default) =>
        CheckAsync(user, code, string.Empty, address, cancellationToken);

    private async Task<VerificationCodeCheck> CheckAsync(User user, string code, string password, string? contact, CancellationToken cancellationToken)
    {
        var now = UtcNow();
        var stored = await _codes.GetLatestOpenAsync(user.Id, cancellationToken);
        if (stored is null)
        {
            if (contact is null)
                _passwordHasher.VerifyAgainstDummyHash(password);
            return VerificationCodeCheck.Wrong;
        }

        if (stored.ExpiresAt <= now)
        {
            return VerificationCodeCheck.Expired;
        }

        // The attempt is taken before the comparison (and before the BCrypt), so concurrent guesses cannot exceed the limit.
        if (stored.Attempts >= _settings.MaxAttempts
            || !await _codes.TryReserveAttemptAsync(stored.Id, _settings.MaxAttempts, now, cancellationToken))
        {
            return VerificationCodeCheck.TooManyAttempts;
        }

        // For registration both always: the code proves the mailbox, the password that whoever verifies chose this registration (someone
        // who registered the owner's address cannot get the owner to activate it). One answer for either mismatch.
        var codeMatches = VerificationCodes.Matches(stored.CodeHash, user.Id, user.SecurityStamp, Bind(code, contact));
        var passwordMatches = contact is not null || _passwordHasher.VerifyPassword(password, user.PasswordHash);
        if (!codeMatches || !passwordMatches)
        {
            return stored.Attempts + 1 >= _settings.MaxAttempts
                ? VerificationCodeCheck.TooManyAttempts
                : VerificationCodeCheck.Wrong;
        }

        // Two requests with the right code: one verifies, the other finds the code used.
        return await _codes.TryMarkUsedAsync(stored.Id, now, cancellationToken)
            ? VerificationCodeCheck.Verified
            : VerificationCodeCheck.Wrong;
    }

    private async Task SendAsync(
        string templateCode,
        string to,
        Dictionary<string, string> variables,
        string fallbackSubject,
        string fallbackBody,
        CancellationToken cancellationToken)
    {
        // A missing template must not lose the e-mail: plain fallback text, as the password reset does.
        var (rendered, _, status) = await _renderer.RenderAsync(templateCode, Guid.Empty, variables, cancellationToken);
        await _emailQueue.PublishEmailAsync(new EmailMessage
        {
            TemplateCode = templateCode,
            To = to,
            ToName = to,
            Subject = status == 200 && rendered is not null ? rendered.Subject : fallbackSubject,
            Body = status == 200 && rendered is not null ? rendered.Body : fallbackBody,
            Priority = 1,
        }, cancellationToken);
    }

    private DateTime UtcNow() => _timeProvider.GetUtcNow().UtcDateTime;
}
