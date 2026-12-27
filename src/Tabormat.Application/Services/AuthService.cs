using System.Buffers.Text;
using System.Security.Cryptography;
using Tabormat.Shared.DTOs;
using Tabormat.Application.Demo;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Application.Security;
using Tabormat.Application.Settings;
using Tabormat.Domain.Entities;
using Tabormat.Shared.Enums;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Tabormat.Application.Services;

public class AuthService : IAuthService
{
    private readonly IUserRepository _userRepository;
    private readonly ILoginThrottleRepository _loginThrottleRepository;
    private readonly IPasswordHasher _passwordHasher;
    private readonly IPasswordConfirmationService _passwordConfirmation;
    private readonly IJwtService _jwtService;
    private readonly IPasswordResetTokenRepository _passwordResetTokenRepository;
    private readonly IEmailQueueService _emailQueueService;
    private readonly IEmailTemplateRenderer _emailTemplateRenderer;
    private readonly IOrganizerRepository _organizerRepository;
    private readonly IOrganizerBillingRepository _organizerBillingRepository;
    private readonly ICampRepository _campRepository;
    private readonly IRefreshTokenRepository _refreshTokenRepository;
    private readonly IEmailVerificationService _emailVerification;
    private readonly IUnitOfWork _unitOfWork;
    private readonly AccountMailLimiter _accountMailLimiter;
    private readonly RefreshTokenSettings _refreshTokenSettings;
    private readonly string _frontendBaseUrl;
    private readonly InstanceSettings _instance;
    private readonly TimeProvider _timeProvider;
    private readonly IDemoMode _demo;
    private readonly IApiKeyService _apiKeys;
    private readonly ILogger<AuthService> _logger;

    public AuthService(
        IUserRepository userRepository,
        ILoginThrottleRepository loginThrottleRepository,
        IPasswordHasher passwordHasher,
        IPasswordConfirmationService passwordConfirmation,
        IJwtService jwtService,
        IPasswordResetTokenRepository passwordResetTokenRepository,
        IEmailQueueService emailQueueService,
        IEmailTemplateRenderer emailTemplateRenderer,
        IOrganizerRepository organizerRepository,
        IOrganizerBillingRepository organizerBillingRepository,
        ICampRepository campRepository,
        IRefreshTokenRepository refreshTokenRepository,
        IEmailVerificationService emailVerification,
        IUnitOfWork unitOfWork,
        AccountMailLimiter accountMailLimiter,
        IOptions<RefreshTokenSettings> refreshTokenSettings,
        IOptions<FrontendSettings> frontendSettings,
        IOptions<InstanceSettings> instanceSettings,
        TimeProvider timeProvider,
        IDemoMode demo,
        IApiKeyService apiKeys,
        ILogger<AuthService> logger)
    {
        _userRepository = userRepository;
        _loginThrottleRepository = loginThrottleRepository;
        _passwordHasher = passwordHasher;
        _passwordConfirmation = passwordConfirmation;
        _jwtService = jwtService;
        _passwordResetTokenRepository = passwordResetTokenRepository;
        _emailQueueService = emailQueueService;
        _emailTemplateRenderer = emailTemplateRenderer;
        _organizerRepository = organizerRepository;
        _organizerBillingRepository = organizerBillingRepository;
        _campRepository = campRepository;
        _refreshTokenRepository = refreshTokenRepository;
        _emailVerification = emailVerification;
        _unitOfWork = unitOfWork;
        _accountMailLimiter = accountMailLimiter;
        _refreshTokenSettings = refreshTokenSettings.Value;
        _frontendBaseUrl = frontendSettings.Value.BaseUrl.TrimEnd('/');
        _instance = instanceSettings.Value;
        _timeProvider = timeProvider;
        _demo = demo;
        _apiKeys = apiKeys;
        _logger = logger;
    }

    /// <summary>The answer of every accepted registration, for a new and an existing e-mail alike (D-059, B-010).</summary>
    /// <summary>The e-mail with the link to a new password.</summary>
    public const string PasswordResetTemplate = "password-reset";

    public const string RegistrationAcceptedMessage = "Na zadanou adresu jsme poslali e-mail s dalším postupem.";

    /// <summary>A registration before the first-run setup (400): the instance has no organization yet.</summary>
    public const string InstanceNotSetUpMessage = "Instance ještě není nastavená. Registrace se otevře, až majitel dokončí první nastavení.";

    /// <summary>The answer of „Poslat nový kód“, the same for every e-mail.</summary>
    public const string CodeResentMessage = "Pokud účet s touto adresou čeká na ověření, poslali jsme na ni nový kód. Předchozí kód přestal platit.";

    /// <summary>A wrong code or a wrong password of the verification: one message, no hint which (D-059).</summary>
    public const string WrongCodeMessage = "Kód nebo heslo nesouhlasí. Zkontrolujte je, nebo si pošlete nový kód.";
    public const string ExpiredCodeMessage = "Platnost kódu vypršela. Pošlete si nový kód.";
    public const string TooManyAttemptsMessage = "Kód jste zadali příliš mnohokrát špatně. Pošlete si nový kód.";

    /// <summary>Login of an unverified account with the right password (403).</summary>
    /// <summary>A change of the password of an account made by Google, which has none to give.</summary>
    public const string NoPasswordYetMessage = "Účet zatím nemá heslo. Nastavte si ho v části Přihlašovací metody.";

    /// <summary>The first password of an account that has one already.</summary>
    public const string HasPasswordMessage = "Účet už heslo má. Změníte ho ve formuláři Změna hesla.";

    /// <summary>The first password with a session that is not a recent one.</summary>
    public const string SignInAgainToSetPasswordMessage = "Pro nastavení hesla se přihlaste znovu.";

    public const string EmailNotVerifiedMessage =
        "Váš e-mail zatím není ověřený. Zadejte kód, který jsme vám poslali, nebo si pošlete nový.";

    public async Task<(MessageResponse? Response, string? Error, int StatusCode)> RegisterAsync(
        RegisterRequest request,
        CancellationToken cancellationToken = default)
    {
        // Everything that can be refused from the request alone is refused before the account is looked up: an answer
        // that depended on the account would tell whether the e-mail is registered (B-010).
        if (request.Role == UserRole.Admin)
        {
            return (null, "Registrace jako Admin není povolena.", 400);
        }

        // One instance, one organization: the owner is created by the first-run setup, never by a registration (anybody could
        // otherwise take a public instance over). Only the tests open it (Instance:AllowMultipleOrganizers).
        if (request.Role == UserRole.Organizer && !_instance.AllowMultipleOrganizers)
        {
            return (null, "Registrace pořadatele je na této instanci uzavřená. Organizaci zakládá majitel instance při prvním spuštění.", 400);
        }

        // Before the first-run setup nobody registers: an account would take the owner's address from the setup, and the e-mails of such
        // registrations would wait in the outbox for the owner's server. The count does not depend on the e-mail (B-010).
        if (!_instance.AllowMultipleOrganizers && await _organizerRepository.CountAllAsync(cancellationToken) == 0)
        {
            return (null, InstanceNotSetUpMessage, 400);
        }

        if (!_passwordHasher.ValidatePasswordRequirements(request.Password))
        {
            return (null, "Heslo nesplňuje požadavky. Musí mít alespoň 8 znaků.", 400);
        }

        // The organizer's contact e-mail becomes the Reply-To of the camp e-mails: it must be one plain mailbox.
        if (request.Role == UserRole.Organizer && !string.IsNullOrWhiteSpace(request.ContactEmail)
            && !ContactEmailAddress.IsValid(request.ContactEmail.Trim()))
        {
            return (null, ContactEmailAddress.InvalidMessage, 400);
        }

        // E-mail is the account key and is compared case-insensitively (D-044): stored trimmed and lower-case.
        var email = AccountEmail.Normalize(request.Email);
        // One BCrypt on every path (new account, replaced registration, existing account): the answer takes as long
        // whichever it is.
        var passwordHash = _passwordHasher.HashPassword(request.Password);
        // The notice to an existing account takes a slot of the limit of the address once per registration, not once per retry of the transaction, and gives it
        // back when the registration fails.
        var noticeSlot = false;

        try
        {
            var accepted = await _unitOfWork.ExecuteInTransactionAsync(async innerCt =>
            {
                var policy = request.Role == UserRole.Parent ? await _organizerRepository.GetRegistrationPolicyAsync(innerCt) : null;
                if (!RegistrationNotice.Matches(policy, request.Confirmation))
                    return false;

                var existing = await _userRepository.GetByEmailAsync(email, innerCt);
                if (existing is null)
                {
                    var user = new User { Id = Guid.NewGuid(), Email = email, CreatedAt = UtcNow() };
                    RegistrationNotice.Record(user, policy, user.CreatedAt);
                    ApplyRegistration(user, request, passwordHash);
                    await _userRepository.AddAsync(user, innerCt);
                    await _userRepository.SaveChangesAsync(innerCt);
                    await CreateOrganizerProfileAsync(user, request, innerCt);
                    await _emailVerification.TrySendCodeAsync(user, innerCt);
                }
                else if (existing.EmailVerifiedAt is null && existing.DeletedAt is null)
                {
                    // Nobody has proven this mailbox yet: the newest registration replaces the previous one (password,
                    // role, profile) and gets a new code. Otherwise a password chosen by whoever registered someone
                    // else's address first would survive the owner's verification.
                    RegistrationNotice.Record(existing, policy, UtcNow());
                    await ReplaceRegistrationAsync(existing, request, passwordHash, innerCt);
                    await _emailVerification.TrySendCodeAsync(existing, innerCt);
                }
                else if (noticeSlot || (noticeSlot = _accountMailLimiter.TryAcquire(AccountMail.ExistingAccountNotice, email)))
                {
                    await _emailVerification.SendExistingAccountNoticeAsync(existing, innerCt);
                }
                else
                {
                    // The answer is the same 202: the limit says nothing about the account (B-193).
                    _logger.LogInformation("The notice of an existing account was not sent: the address had {Limit} in the last hour.", AccountMailLimiter.PerHour);
                }

                return true;
            }, cancellationToken);
            if (!accepted)
                return (null, RegistrationNotice.ConfirmationRequired, 400);
        }
        catch (DuplicateAccountEmailException)
        {
            // A concurrent registration of the same new e-mail won the unique index; it sends its own e-mail.
            _logger.LogInformation("Concurrent registration of one e-mail: the other request created the account.");
        }
        catch when (noticeSlot)
        {
            _accountMailLimiter.Release(AccountMail.ExistingAccountNotice, email);
            throw;
        }

        return (new MessageResponse { Message = RegistrationAcceptedMessage }, null, 202);
    }

    public async Task<(LoginResponse? Response, string? Error, int StatusCode)> VerifyEmailAsync(
        VerifyEmailRequest request,
        CancellationToken cancellationToken = default)
    {
        var code = VerificationCodes.Normalize(request.Code);
        var user = await _userRepository.GetByEmailAsync(request.Email, cancellationToken);

        // An unknown e-mail and an account that is already verified answer like a wrong code (after the same BCrypt):
        // the check does not tell which e-mails have an account.
        if (code is null || user is null || user.EmailVerifiedAt is not null || user.DeletedAt is not null)
        {
            _passwordHasher.VerifyAgainstDummyHash(request.Password);
            return (null, WrongCodeMessage, 400);
        }

        // The code proves the mailbox, the password that the pending registration is the verifier's own: whoever
        // registered someone else's address cannot get its owner to activate the account with his password.
        switch (await _emailVerification.CheckCodeAsync(user, code, request.Password, cancellationToken))
        {
            case VerificationCodeCheck.Expired:
                return (null, ExpiredCodeMessage, 400);
            case VerificationCodeCheck.TooManyAttempts:
                return (null, TooManyAttemptsMessage, 400);
            case VerificationCodeCheck.Wrong:
                return (null, WrongCodeMessage, 400);
        }

        var now = UtcNow();
        user.EmailVerifiedAt = now;
        user.UpdatedAt = now;

        // Signed in like after a login; the session's refresh token is saved with the verification.
        var response = await CreateSessionAsync(user, cancellationToken);
        if (response is null)
            return (null, "Přístup k organizaci již není aktivní.", 401);
        await _userRepository.SaveChangesAsync(cancellationToken);

        return (response, null, 200);
    }

    public async Task<(MessageResponse? Response, string? Error, int StatusCode)> ResendVerificationCodeAsync(
        ResendVerificationCodeRequest request,
        CancellationToken cancellationToken = default)
    {
        var user = await _userRepository.GetByEmailAsync(request.Email, cancellationToken);
        if (user is { EmailVerifiedAt: null, DeletedAt: null })
        {
            await _unitOfWork.ExecuteInTransactionAsync(
                innerCt => _emailVerification.TrySendCodeAsync(user, innerCt), cancellationToken);
        }

        return (new MessageResponse { Message = CodeResentMessage }, null, 202);
    }

    private void ApplyRegistration(User user, RegisterRequest request, string passwordHash)
    {
        var now = UtcNow();
        user.PasswordHash = passwordHash;
        user.Role = request.Role;
        user.SecurityStamp = Guid.NewGuid();
        user.UpdatedAt = now;
    }

    /// <summary>
    /// A new registration of an unverified account: its password, role, consents and organizer profile become the new
    /// request's. The previous profile goes (its billing details by cascade); an unverified account never signed in, so
    /// nothing else hangs on it.
    /// </summary>
    private async Task ReplaceRegistrationAsync(User user, RegisterRequest request, string passwordHash, CancellationToken cancellationToken)
    {
        // A new security stamp (ApplyRegistration) unbinds every code issued for the previous registration, and the
        // open ones are revoked as well: none of them verifies this registration, also when the hourly limit leaves it
        // without a new code.
        ApplyRegistration(user, request, passwordHash);
        user.CreatedAt = UtcNow();
        await _emailVerification.RevokeCodesAsync(user, cancellationToken);

        var previousProfile = await _organizerRepository.GetByUserIdAsync(user.Id, cancellationToken);
        if (previousProfile is not null)
        {
            _organizerRepository.Remove(previousProfile);
        }

        // Saved before the new profile is added: one organizer per user (unique index).
        await _userRepository.SaveChangesAsync(cancellationToken);
        await CreateOrganizerProfileAsync(user, request, cancellationToken);
    }

    /// <summary>The organizer profile (and billing details, when any are filled in) of a registration as an organizer.</summary>
    private async Task CreateOrganizerProfileAsync(User user, RegisterRequest request, CancellationToken cancellationToken)
    {
        if (user.Role == UserRole.Organizer)
        {
            var organizer = new Organizer
            {
                Id = Guid.NewGuid(),
                UserId = user.Id,
                OrganizationName = !string.IsNullOrWhiteSpace(request.OrganizationName)
                    ? request.OrganizationName.Trim()
                    : "Nová organizace",
                ShortName = request.ShortName?.Trim(),
                Website = request.Website?.Trim(),
                ContactEmail = !string.IsNullOrWhiteSpace(request.ContactEmail)
                    ? request.ContactEmail.Trim()
                    : user.Email,
                ContactPhone = request.ContactPhone?.Trim(),
                IsVatPayer = request.IsVatPayer,
                CreatedAt = UtcNow(),
                UpdatedAt = UtcNow()
            };

            await _organizerRepository.AddAsync(organizer, cancellationToken);
            await _organizerRepository.SaveChangesAsync(cancellationToken);

            // Create billing info if any billing field is provided
            if (!string.IsNullOrWhiteSpace(request.BillingName) ||
                !string.IsNullOrWhiteSpace(request.ICO) ||
                !string.IsNullOrWhiteSpace(request.Street))
            {
                var billingInfo = new OrganizerBillingInfo
                {
                    Id = Guid.NewGuid(),
                    OrganizerId = organizer.Id,
                    BillingName = request.BillingName?.Trim() ?? string.Empty,
                    ICO = request.ICO?.Trim(),
                    DIC = request.DIC?.Trim(),
                    Street = request.Street?.Trim() ?? string.Empty,
                    City = request.City?.Trim() ?? string.Empty,
                    PostalCode = request.PostalCode?.Trim() ?? string.Empty,
                    Country = !string.IsNullOrWhiteSpace(request.Country)
                        ? request.Country.Trim()
                        : "CZ",
                    BankAccount = request.BankAccount?.Trim(),
                    BankAccountIBAN = request.BankAccountIBAN?.Trim()
                };

                await _organizerBillingRepository.AddAsync(billingInfo, cancellationToken);
                await _organizerBillingRepository.SaveChangesAsync(cancellationToken);
            }
        }
    }

    public async Task<(LoginResponse? Response, string? Error, int StatusCode)> LoginAsync(
        LoginRequest request,
        string clientNetwork,
        CancellationToken cancellationToken = default)
    {
        // Generic error message to avoid revealing whether email exists
        const string invalidCredentials = "Neplatný e-mail nebo heslo.";

        // Look up user by email
        var user = await _userRepository.GetByEmailAsync(request.Email, cancellationToken);

        // Ochrana proti zkoušení hesel (LoginLockout) podle zadaného e-mailu, ať účet existuje, nebo ne: pokus se před
        // ověřením hesla atomicky zarezervuje pro síť klienta (5 za 15 minut) i pro strop účtu (20 za 15 minut), takže
        // ani souběžné pokusy neověří víc hesel. Pokus bez rezervace i neexistující e-mail dostanou stejně drahé ověření
        // proti dummy hashi a stejnou odpověď jako špatné heslo, bez čekání: neprozradí zámek ani existenci účtu.
        // Ve veřejném demu se strop účtu nepočítá (LoginLockout.CounterKey): zveřejněný účet by jinak kdokoli zamkl všem.
        var accountKey = LoginLockout.CounterKey(request.Email, clientNetwork, _demo.IsEnabled);
        if (!await _loginThrottleRepository.TryReserveFailureAsync(accountKey, clientNetwork, UtcNow(), cancellationToken)
            || user is null)
        {
            _passwordHasher.VerifyAgainstDummyHash(request.Password);
            return (null, invalidCredentials, 401);
        }

        // Verify password
        if (!_passwordHasher.VerifyPassword(request.Password, user.PasswordHash))
        {
            return (null, invalidCredentials, 401);
        }

        await _loginThrottleRepository.RecordSuccessAsync(accountKey, clientNetwork, cancellationToken);

        // D-059: an account whose e-mail nobody has confirmed does not sign in. Only someone who knows the password learns
        // that the account exists; the answer offers the code (the page shows the code entry with „Poslat nový kód“).
        if (user.EmailVerifiedAt is null)
        {
            return (null, EmailNotVerifiedMessage, 403);
        }

        var response = await CreateSessionAsync(user, cancellationToken);
        if (response is null)
            return (null, invalidCredentials, 401);
        await _refreshTokenRepository.SaveChangesAsync(cancellationToken);

        return (response, null, 200);
    }

    public async Task ForgotPasswordAsync(
        ForgotPasswordRequest request,
        CancellationToken cancellationToken = default)
    {
        var user = await _userRepository.GetByEmailAsync(request.Email, cancellationToken);
        if (user is null)
        {
            return;
        }

        // Older still-valid links stay valid: otherwise anyone who knows the address could keep cancelling the link the
        // owner has just received by sending new requests. A successful reset invalidates all of them (ResetPasswordAsync).

        // Generate a new secure token. Base64Url ([A-Za-z0-9_-], bez paddingu), takže se v odkazu nic nepřekóduje. Token jde
        // do fragmentu odkazu (#token=…), který prohlížeč serveru neposílá: nezůstane v access logu ani v hlavičce Referer
        // (B-155); stránka ho přečte, z adresy smaže a ověří POSTem v těle.
        var rawToken = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
        // Token má 256 bitů entropie, takže stačí SHA-256 (jako u refresh tokenů) a reset ho najde jedním dotazem.
        var hashedToken = ComputeSha256Hash(rawToken);

        var resetToken = new PasswordResetToken
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            Token = hashedToken,
            ExpiresAt = UtcNow().AddHours(24),
            CreatedAt = UtcNow()
        };

        await _passwordResetTokenRepository.AddAsync(resetToken, cancellationToken);
        await _passwordResetTokenRepository.SaveChangesAsync(cancellationToken);

        // Render email template (graceful degradation - fall back to hardcoded content if template rendering fails)
        var resetLink = $"{_frontendBaseUrl}/auth/reset-password#token={rawToken}";
        var fallbackSubject = "Žádost o reset hesla";
        var fallbackBody = $"Požádali jste o reset hesla. Pro nastavení nového hesla použijte tento odkaz: {resetLink}";

        var variables = new Dictionary<string, string>
        {
            ["resetLink"] = resetLink,
            ["email"] = user.Email
        };

        var (rendered, _, renderStatusCode) = await _emailTemplateRenderer.RenderAsync(
            PasswordResetTemplate, Guid.Empty, variables, cancellationToken);

        var emailMessage = new EmailMessage
        {
            TemplateCode = PasswordResetTemplate,
            To = user.Email,
            ToName = user.Email,
            Subject = renderStatusCode == 200 && rendered != null ? rendered.Subject : fallbackSubject,
            Body = renderStatusCode == 200 && rendered != null ? rendered.Body : fallbackBody,
            Priority = 1
        };

        await _emailQueueService.PublishEmailAsync(emailMessage, cancellationToken);
    }

    public async Task<bool> IsPasswordResetTokenValidAsync(string? token, CancellationToken cancellationToken = default) =>
        await FindResettableAccountAsync(token, cancellationToken) is not null;

    /// <summary>
    /// The active (unused, unexpired) reset token and its account, or null for any token a reset would refuse – one rule
    /// for the reset and for the check of the link when the page opens (B-030), which says only valid / invalid.
    /// </summary>
    private async Task<(PasswordResetToken Token, User User)?> FindResettableAccountAsync(
        string? rawToken, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(rawToken))
        {
            return null;
        }

        // Přímé dohledání podle SHA-256 hashe. Dřív se token BCryptem ověřoval proti všem aktivním tokenům všech
        // uživatelů, takže cena anonymního požadavku rostla s počtem čekajících resetů (CPU DoS).
        var matchingToken = await _passwordResetTokenRepository.GetActiveByTokenHashAsync(
            ComputeSha256Hash(rawToken), cancellationToken);
        if (matchingToken is null)
        {
            return null;
        }

        var user = await _userRepository.GetByIdAsync(matchingToken.UserId, cancellationToken);
        return user is null ? null : (matchingToken, user);
    }

    public async Task<(ResetPasswordResponse? Response, string? Error, int StatusCode)> ResetPasswordAsync(
        ResetPasswordRequest request,
        string clientNetwork,
        CancellationToken cancellationToken = default)
    {
        const string invalidTokenError = "Neplatný nebo expirovaný token pro reset hesla.";
        var resettable = await FindResettableAccountAsync(request.Token, cancellationToken);
        if (resettable is null)
        {
            return (null, invalidTokenError, 400);
        }

        // Validate new password
        if (!_passwordHasher.ValidatePasswordRequirements(request.NewPassword))
        {
            return (null, "Heslo nesplňuje požadavky. Musí mít alespoň 8 znaků.", 400);
        }

        // Update user's password
        var (matchingToken, user) = resettable.Value;

        user.PasswordHash = _passwordHasher.HashPassword(request.NewPassword);
        user.HasPassword = true;
        user.SecurityStamp = Guid.NewGuid();
        user.UpdatedAt = UtcNow();
        // Whoever holds the mailbox holds the account: a Google account linked to it (by somebody who had it before, or with an address Google only
        // vouched for) and the passkeys added to it do not outlive the new password. The owner links his own Google and adds his passkeys again.
        await _userRepository.RemoveExternalLoginsAsync(user.Id, cancellationToken);
        await _userRepository.RemovePasskeysAsync(user.Id, cancellationToken);
        // The link came to the account's mailbox, so its owner has just proven the e-mail (D-059). This also hands an
        // address registered by someone else back to its owner with the owner's own password.
        user.EmailVerifiedAt ??= UtcNow();

        // The used link and every other active link of the account (a new request does not invalidate older ones)
        // stop working with the new password, saved together with it.
        var usedAt = UtcNow();
        matchingToken.UsedAt = usedAt;
        foreach (var activeToken in await _passwordResetTokenRepository.GetActiveTokensByUserIdAsync(user.Id, cancellationToken))
        {
            activeToken.UsedAt = usedAt;
        }

        await RevokeAllRefreshTokensAsync(user.Id, cancellationToken);
        var workingApiKeys = await _apiKeys.CountWorkingAsync(user.Id, cancellationToken);

        await _userRepository.SaveChangesAsync(cancellationToken);
        await _passwordResetTokenRepository.SaveChangesAsync(cancellationToken);

        // Nové heslo z e-mailového odkazu odemkne všechny sítě zamčené po neúspěšných pokusech o přihlášení a vynuluje
        // strop účtu. Pokračující distribuovaný útok by strop hned znovu naplnil, proto je síť, ze které reset proběhl,
        // na čas ze stropu vyjmutá: vlastník e-mailu se z ní přihlásí i během útoku.
        var accountKey = LoginLockout.AccountKey(user.Email);
        await _loginThrottleRepository.ClearAsync(accountKey, cancellationToken);
        await _loginThrottleRepository.GrantAfterResetAsync(accountKey, clientNetwork, UtcNow(), cancellationToken);

        return (new ResetPasswordResponse { Message = "Heslo bylo úspěšně resetováno.", WorkingApiKeys = workingApiKeys }, null, 200);
    }

    public async Task<(CurrentUserResponse? Response, string? Error, int StatusCode)> GetCurrentUserAsync(
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        var user = await _userRepository.GetByIdAsync(userId, cancellationToken);
        if (user is null)
        {
            return (null, "Uživatel nenalezen.", 404);
        }

        var response = new CurrentUserResponse
        {
            UserId = user.Id,
            Email = user.Email,
            Role = user.Role
        };

        var (organizer, member) = await GetOrganizationAsync(user, cancellationToken);
        if (user.Role == UserRole.Organizer && organizer is null)
            return (null, "Přístup k organizaci již není aktivní.", 401);

        response.OrganizerId = organizer?.Id;
        response.OrganizerName = organizer?.OrganizationName;
        response.TeamRole = member?.Role;
        response.TeamMemberName = member?.FullName;
        response.EventTypes = await GetEventTypesAsync(user.Role, organizer?.Id, cancellationToken);

        return (response, null, 200);
    }

    public async Task<(LoginResponse? Response, string? Error, int StatusCode)> RefreshTokenAsync(
        RefreshTokenRequest request,
        CancellationToken cancellationToken = default)
    {
        const string invalidToken = "Neplatný nebo expirovaný refresh token.";

        var tokenHash = ComputeSha256Hash(request.RefreshToken);
        var storedToken = await _refreshTokenRepository.GetByTokenHashAsync(tokenHash, cancellationToken);

        if (storedToken is null)
        {
            return (null, invalidToken, 401);
        }

        // An already revoked token is presented again: its legitimate holder got a replacement when it was rotated,
        // so whoever presents it now is a thief (or the owner after a theft). The whole session is cut off.
        if (storedToken.RevokedAt is not null)
        {
            await RevokeFamilyAfterReuseAsync(storedToken, cancellationToken);
            return (null, invalidToken, 401);
        }

        if (storedToken.ExpiresAt <= UtcNow())
        {
            return (null, invalidToken, 401);
        }

        var user = storedToken.User;
        if (user is null || user.DeletedAt is not null || storedToken.UserSecurityStamp is { } stamp && stamp != user.SecurityStamp)
        {
            return (null, invalidToken, 401);
        }

        // Rotation: the old token is revoked by a conditional UPDATE (only while it is still active) in the same
        // transaction that stores its replacement. Of concurrent requests with the same token exactly one wins; the
        // others wait for its commit, lose and are treated as reuse, so the winner's new token is revoked as well.
        LoginResponse? response = null;
        var rotated = await _refreshTokenRepository.TryExecuteInTransactionAsync(async innerCt =>
        {
            if (!await _refreshTokenRepository.TryRevokeAsync(storedToken.Id, UtcNow(), innerCt))
            {
                return false;
            }

            response = await CreateSessionAsync(user, innerCt, storedToken);
            if (response is null)
                return false;
            await _refreshTokenRepository.SaveChangesAsync(innerCt);
            return true;
        }, cancellationToken);

        if (!rotated)
        {
            await RevokeFamilyAfterReuseAsync(storedToken, cancellationToken);
            return (null, invalidToken, 401);
        }

        return (response, null, 200);
    }

    private async Task RevokeFamilyAfterReuseAsync(RefreshToken token, CancellationToken cancellationToken)
    {
        var revoked = await _refreshTokenRepository.RevokeFamilyAsync(token.FamilyId, UtcNow(), cancellationToken);
        _logger.LogWarning(
            "Refresh token reuse detected: a revoked refresh token of user {UserId} (session {SessionId}) was presented again; {RevokedCount} active token(s) of the session revoked.",
            token.UserId, token.FamilyId, revoked);
    }

    public async Task<(string? Error, int StatusCode)> RevokeTokenAsync(
        RevokeTokenRequest request,
        CancellationToken cancellationToken = default)
    {
        var tokenHash = ComputeSha256Hash(request.RefreshToken);
        var storedToken = await _refreshTokenRepository.GetByTokenHashAsync(tokenHash, cancellationToken);

        if (storedToken is null)
        {
            return ("Neplatný refresh token.", 400);
        }

        if (storedToken.RevokedAt is not null)
        {
            return ("Token byl již odvolán.", 400);
        }

        storedToken.RevokedAt = UtcNow();
        await _refreshTokenRepository.SaveChangesAsync(cancellationToken);

        return (null, 200);
    }

    public async Task<(ChangePasswordResponse? Response, string? Error, int StatusCode)> ChangePasswordAsync(
        Guid userId,
        ChangePasswordRequest request,
        string clientNetwork,
        CancellationToken cancellationToken = default)
    {
        var user = await _userRepository.GetByIdAsync(userId, cancellationToken);
        if (user is null)
        {
            return (null, "Uživatel nenalezen.", 404);
        }

        // An account made by Google has no password to give: it sets its first one (SetPasswordAsync); nothing is counted against the lockout.
        if (!user.HasPassword)
        {
            return (null, NoPasswordYetMessage, 400);
        }

        // Stejná počítadla jako přihlášení (LoginLockout): kdo získá access token, nemůže heslo zkoušet bez limitu.
        switch (await _passwordConfirmation.ConfirmAsync(user, request.CurrentPassword, clientNetwork, cancellationToken))
        {
            case PasswordConfirmationResult.Locked:
                return (null, PasswordConfirmationService.LockedMessage, 429);
            case PasswordConfirmationResult.Wrong:
                return (null, "Aktuální heslo je nesprávné.", 400);
        }

        if (!_passwordHasher.ValidatePasswordRequirements(request.NewPassword))
        {
            return (null, "Heslo nesplňuje požadavky. Musí mít alespoň 8 znaků.", 400);
        }

        user.PasswordHash = _passwordHasher.HashPassword(request.NewPassword);
        user.SecurityStamp = Guid.NewGuid();
        user.UpdatedAt = UtcNow();

        // Server nepozná, který refresh token patří volajícímu: odvolá všechny (ukradená session změnu hesla
        // nepřežije) a volajícímu vydá nový pár, takže jeho session pokračuje. Vše se uloží jedním SaveChanges.
        await RevokeAllRefreshTokensAsync(user.Id, cancellationToken);
        var response = await CreateSessionAsync<ChangePasswordResponse>(user, cancellationToken);
        if (response is null)
            return (null, "Přístup k organizaci již není aktivní.", 401);
        response.WorkingApiKeys = await _apiKeys.CountWorkingAsync(user.Id, cancellationToken);

        await _userRepository.SaveChangesAsync(cancellationToken);

        return (response, null, 200);
    }

    public async Task<(ChangePasswordResponse? Response, string? Error, int StatusCode)> SetPasswordAsync(
        Guid userId,
        SetPasswordRequest request,
        DateTime? authenticatedAt,
        CancellationToken cancellationToken = default)
    {
        var user = await _userRepository.GetByIdAsync(userId, cancellationToken);
        if (user is null || user.DeletedAt is not null)
        {
            return (null, "Uživatel nenalezen.", 404);
        }

        if (user.HasPassword)
        {
            return (null, HasPasswordMessage, 409);
        }

        // No password to confirm the step with: a session left open (or stolen) must not choose the password of the account.
        if (!RecentSignIn.Is(authenticatedAt, UtcNow()))
        {
            return (null, SignInAgainToSetPasswordMessage, 403);
        }

        if (!_passwordHasher.ValidatePasswordRequirements(request.NewPassword))
        {
            return (null, "Heslo nesplňuje požadavky. Musí mít alespoň 8 znaků.", 400);
        }

        user.PasswordHash = _passwordHasher.HashPassword(request.NewPassword);
        user.HasPassword = true;
        user.SecurityStamp = Guid.NewGuid();
        user.UpdatedAt = UtcNow();

        // Like a change of the password: every other session ends, the caller's continues with a new pair.
        await RevokeAllRefreshTokensAsync(user.Id, cancellationToken);
        var response = await CreateSessionAsync<ChangePasswordResponse>(user, cancellationToken);
        if (response is null)
            return (null, "Přístup k organizaci již není aktivní.", 401);
        response.WorkingApiKeys = await _apiKeys.CountWorkingAsync(user.Id, cancellationToken);
        await _userRepository.SaveChangesAsync(cancellationToken);

        return (response, null, 200);
    }

    private async Task<(Organizer? Organizer, OrganizerMember? Member)> GetOrganizationAsync(User user, CancellationToken cancellationToken)
    {
        if (user.Role != UserRole.Organizer)
            return (null, null);

        var owner = await _organizerRepository.GetByUserIdAsync(user.Id, cancellationToken);
        if (owner is not null)
            return (owner, null);

        var member = await _organizerRepository.GetActiveMemberAsync(user.Id, cancellationToken);
        if (member is not { IsActive: true, Role: TeamRole.Leader or TeamRole.Viewer } || member.UserId != user.Id)
            return (null, null);

        return (await _organizerRepository.GetByIdAsync(member.OrganizerId, cancellationToken), member);
    }

    public async Task<LoginResponse> StartSessionAsync(User user, CancellationToken cancellationToken = default) =>
        await CreateSessionAsync(user, cancellationToken) ?? throw new InvalidOperationException("Missing organizer access.");

    private Task<LoginResponse?> CreateSessionAsync(User user, CancellationToken cancellationToken, RefreshToken? rotatedFrom = null) =>
        CreateSessionAsync<LoginResponse>(user, cancellationToken, rotatedFrom);

    /// <summary>
    /// Vydá uživateli nový access token (JWT) a refresh token. Refresh token se jen přidá do kontextu, uloží ho
    /// volající (spolu s ostatními změnami requestu). Bez <paramref name="rotatedFrom"/> začíná nová relace s absolutním
    /// stropem <see cref="RefreshTokenSettings.MaxSessionDays"/>; rotace pokračuje v relaci svého předchůdce a platnost
    /// nového tokenu ten strop nepřekročí.
    /// </summary>
    private async Task<TResponse?> CreateSessionAsync<TResponse>(User user, CancellationToken cancellationToken, RefreshToken? rotatedFrom = null)
        where TResponse : LoginResponse, new()
    {
        var (organizer, member) = await GetOrganizationAsync(user, cancellationToken);
        if (user.Role == UserRole.Organizer && organizer is null)
            return null;

        var organizerId = organizer?.Id;
        var fullName = member?.FullName ?? organizer?.OrganizationName;

        // Generate JWT token (includes organizerId and fullName claims if present). A session that starts here follows from a password the user has just
        // entered (a login, the verification of an e-mail, a change of the password) or from a sign-in with Google, so its token says when (auth_time); the renewal of a session by its
        // refresh token does not, and its token says nothing: after a refresh the authentication is an old one, which the consent to an AI application
        // (D-119) answers by asking for the password again.
        var now = UtcNow();
        var token = _jwtService.GenerateToken(user, organizerId, fullName, rotatedFrom is null ? now : null, member?.Role);

        var sessionExpiresAt = rotatedFrom?.SessionExpiresAt ?? now.AddDays(_refreshTokenSettings.MaxSessionDays);
        var tokenExpiresAt = now.AddDays(_refreshTokenSettings.ExpirationDays);

        var rawRefreshToken = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        await _refreshTokenRepository.AddAsync(new RefreshToken
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            UserSecurityStamp = user.SecurityStamp,
            TokenHash = ComputeSha256Hash(rawRefreshToken),
            ExpiresAt = tokenExpiresAt < sessionExpiresAt ? tokenExpiresAt : sessionExpiresAt,
            CreatedAt = now,
            FamilyId = rotatedFrom?.FamilyId ?? Guid.NewGuid(),
            SessionExpiresAt = sessionExpiresAt
        }, cancellationToken);

        return new TResponse
        {
            Token = token,
            RefreshToken = rawRefreshToken,
            UserId = user.Id,
            Email = user.Email,
            Role = user.Role,
            OrganizerId = organizerId,
            FullName = fullName,
            TeamRole = member?.Role,
            EventTypes = await GetEventTypesAsync(user.Role, organizerId, cancellationToken)
        };
    }

    /// <summary>
    /// Types of the events of the user's context (D-092): the admin sees the whole platform, an organizer his own events,
    /// a parent gets null (his context is the public catalog and his applications, see the platform info).
    /// </summary>
    private async Task<List<EventType>?> GetEventTypesAsync(UserRole role, Guid? organizerId, CancellationToken cancellationToken)
    {
        if (role == UserRole.Admin)
        {
            return await _campRepository.GetEventTypesAsync(null, cancellationToken);
        }

        return organizerId is { } id ? await _campRepository.GetEventTypesAsync(id, cancellationToken) : null;
    }

    /// <summary>
    /// Po změně nebo resetu hesla odvolá všechny aktivní refresh tokeny uživatele, aby ukradená session nepřežila
    /// změnu hesla. Uloží se spolu s novým heslem (sdílený DbContext requestu).
    /// </summary>
    private async Task RevokeAllRefreshTokensAsync(Guid userId, CancellationToken cancellationToken)
    {
        var now = UtcNow();
        foreach (var refreshToken in await _refreshTokenRepository.GetActiveTokensByUserIdAsync(userId, cancellationToken))
        {
            refreshToken.RevokedAt = now;
        }
    }

    private DateTime UtcNow() => _timeProvider.GetUtcNow().UtcDateTime;

    private static string ComputeSha256Hash(string rawInput)
    {
        var bytes = SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(rawInput));
        return Convert.ToBase64String(bytes);
    }
}
