using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Application.Security;
using Tabormat.Application.Settings;
using Tabormat.Domain.Entities;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Application.Services;

/// <inheritdoc cref="ISetupService"/>
public class SetupService : ISetupService
{
    public const string ClosedMessage = "Instance je už nastavená. Přihlaste se.";
    public const string TokenMessage =
        "Setup token nesouhlasí. Najdete ho v proměnné Setup__Token, v logu API nebo v souboru setup-token v datové složce instance.";
    public const string SecretsMissingMessage = "Instance nemá klíč k ukládání hesel (MAIL_SECRETS_KEY), vlastní SMTP server nejde nastavit.";
    public const string EmailTakenMessage = "Účet s tímto e-mailem už existuje. Zvolte jiný e-mail.";
    public const string TooManyCodesMessage = "Kód jsme už poslali několikrát. Zkuste to za hodinu.";
    public const string NoCodeMessage = "Kód vypršel nebo jste si ho ještě nenechali poslat. Pošlete si nový.";
    public const string WrongCodeMessage = "Kód nesouhlasí. Zkontrolujte ho v e-mailu.";
    public const string TooManyAttemptsMessage = "Kód jste zadali špatně příliš mnohokrát. Pošlete si nový.";
    public const string OrganizationNameRequiredMessage = "Název organizace je povinný.";
    public const string OrganizationNameLengthMessage = "Název organizace musí mít 2 až 120 znaků.";
    public const string PasswordMessage = "Heslo nesplňuje požadavky. Musí mít alespoň 8 znaků.";
    public const string OwnerEmailInvalidMessage = "Neplatný formát e-mailu.";
    public const string InvalidValueMessage = "Nastavení obsahuje neplatnou hodnotu.";

    private readonly IOrganizerRepository _organizers;
    private readonly IOrganizerBillingRepository _billing;
    private readonly IOrganizerMailSettingsRepository _mailSettings;
    private readonly IUserRepository _users;
    private readonly IAuthService _auth;
    private readonly IPasswordHasher _passwordHasher;
    private readonly ISecretProtector _secrets;
    private readonly IExternalMailHostPolicy _hostPolicy;
    private readonly IOwnSmtpTester _tester;
    private readonly ISetupTokenService _token;
    private readonly SetupPendingStore _pending;
    private readonly IUnitOfWork _unitOfWork;
    private readonly InstanceSettings _instance;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<SetupService> _logger;

    public SetupService(
        IOrganizerRepository organizers,
        IOrganizerBillingRepository billing,
        IOrganizerMailSettingsRepository mailSettings,
        IUserRepository users,
        IAuthService auth,
        IPasswordHasher passwordHasher,
        ISecretProtector secrets,
        IExternalMailHostPolicy hostPolicy,
        IOwnSmtpTester tester,
        ISetupTokenService token,
        SetupPendingStore pending,
        IUnitOfWork unitOfWork,
        IOptions<InstanceSettings> instance,
        TimeProvider timeProvider,
        ILogger<SetupService> logger)
    {
        _organizers = organizers;
        _billing = billing;
        _mailSettings = mailSettings;
        _users = users;
        _auth = auth;
        _passwordHasher = passwordHasher;
        _secrets = secrets;
        _hostPolicy = hostPolicy;
        _tester = tester;
        _token = token;
        _pending = pending;
        _unitOfWork = unitOfWork;
        _instance = instance.Value;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    private DateTime UtcNow => _timeProvider.GetUtcNow().UtcDateTime;

    public async Task<SetupStatusResponse> GetStatusAsync(CancellationToken cancellationToken = default) =>
        new() { Available = await IsOpenAsync(cancellationToken) };

    // Open while the instance has no organizer; the test switch keeps it open for the tests (it is refused outside the local environments).
    private async Task<bool> IsOpenAsync(CancellationToken cancellationToken) =>
        _instance.AllowMultipleOrganizers || await _organizers.CountAllAsync(cancellationToken) == 0;

    public async Task<(SetupSendCodeResponse? Response, string? Error, int StatusCode)> SendCodeAsync(
        SetupSendCodeRequest request, CancellationToken cancellationToken = default)
    {
        // The order matters: a closed setup answers the same to everybody, and nothing is looked at, stored or sent before the token is right.
        if (!await IsOpenAsync(cancellationToken))
        {
            return (null, ClosedMessage, 404);
        }

        if (!_token.Matches(request.SetupToken))
        {
            return (null, TokenMessage, 403);
        }

        var organizationName = OrganizerMailSettingsService.NullIfEmpty(request.OrganizationName);
        if (organizationName is null)
        {
            return (null, OrganizationNameRequiredMessage, 400);
        }

        // After the trim: " A " passes the length of the request and is one character (the same bounds as the profile and the column).
        if (organizationName.Length is < 2 or > 120)
        {
            return (null, OrganizationNameLengthMessage, 400);
        }

        var ico = BillingDetailsValidator.Normalize(request.ICO);
        var billingError = BillingDetailsValidator.Validate(ico, null, "CZ", isVatPayer: false);
        if (billingError is not null)
        {
            return (null, billingError, 400);
        }

        var email = AccountEmail.Normalize(request.OwnerEmail);
        if (!ContactRules.IsValidEmail(email))
        {
            return (null, OwnerEmailInvalidMessage, 400);
        }

        if (!_passwordHasher.ValidatePasswordRequirements(request.Password))
        {
            return (null, PasswordMessage, 400);
        }

        var host = OrganizerMailSettingsService.NullIfEmpty(request.SmtpHost)?.ToLowerInvariant();
        var username = OrganizerMailSettingsService.NullIfEmpty(request.SmtpUsername);
        var password = string.IsNullOrEmpty(request.SmtpPassword) ? null : request.SmtpPassword;
        var fromEmail = OrganizerMailSettingsService.NullIfEmpty(request.FromEmail);
        var fromName = OrganizerMailSettingsService.NullIfEmpty(request.FromName);

        if (host is null || request.SmtpPort is < 1 or > 65535)
        {
            return (null, OrganizerMailSettingsService.HostRequiredError, 400);
        }

        if (OrganizerMailSettingsService.HasInvalidHostCharacters(host))
        {
            return (null, OrganizerMailSettingsService.HostInvalidError, 400);
        }

        if (!Enum.IsDefined(request.SmtpSecurity))
        {
            return (null, InvalidValueMessage, 400);
        }

        if (fromEmail is null)
        {
            return (null, OrganizerMailSettingsService.FromRequiredError, 400);
        }

        if (!ContactRules.IsValidEmail(fromEmail))
        {
            return (null, OrganizerMailSettingsService.FromInvalidError, 400);
        }

        if (fromName is not null && fromName.Any(char.IsControl))
        {
            return (null, OrganizerMailSettingsService.FromNameInvalidError, 400);
        }

        if (username is not null && password is null)
        {
            return (null, OrganizerMailSettingsService.PasswordRequiredError, 400);
        }

        if (!_secrets.IsConfigured)
        {
            return (null, SecretsMissingMessage, 409);
        }

        if (await _users.ExistsByEmailAsync(email, cancellationToken))
        {
            return (null, EmailTakenMessage, 409);
        }

        try
        {
            await _hostPolicy.ValidateAsync(host, request.SmtpPort, MailProtocol.Smtp, cancellationToken);
        }
        catch (MailHostNotAllowedException ex)
        {
            return (null, MailHostRejectionTexts.For(ex.Reason), 400);
        }

        var now = UtcNow;
        if (!_pending.TryRegisterSend(email, now))
        {
            return (null, TooManyCodesMessage, 429);
        }

        var code = VerificationCodes.Generate();
        var tested = await _tester.TestAsync(new OwnSmtpTestRequest
        {
            Host = host,
            Port = request.SmtpPort,
            Security = request.SmtpSecurity,
            Username = username,
            Password = username is null ? null : password,
            FromEmail = fromEmail,
            FromName = fromName ?? organizationName,
            Recipient = email,
            VerificationCode = code
        }, cancellationToken);

        if (!tested.Success)
        {
            var category = tested.Category ?? EmailEventCategories.Unknown;
            _logger.LogInformation("The SMTP server of the first-run setup did not deliver the code ({Category})", category);
            return (new SetupSendCodeResponse { Success = false, Category = category }, null, 200);
        }

        var expiresAt = now + SetupPendingStore.CodeLifetime;
        _pending.Put(email, new SetupPending
        {
            Email = email,
            PasswordHash = _passwordHasher.HashPassword(request.Password),
            OrganizationName = organizationName,
            Ico = ico,
            Street = OrganizerMailSettingsService.NullIfEmpty(request.Street),
            City = OrganizerMailSettingsService.NullIfEmpty(request.City),
            PostalCode = OrganizerMailSettingsService.NullIfEmpty(request.PostalCode),
            SmtpHost = host,
            SmtpPort = request.SmtpPort,
            SmtpSecurity = request.SmtpSecurity,
            SmtpUsername = username,
            SmtpPasswordCipher = username is null || password is null ? null : _secrets.Encrypt(password),
            FromEmail = fromEmail,
            FromName = fromName,
            CodeHash = _token.Sign(CodeBinding(email, code)) ?? throw new InvalidOperationException("The setup token is gone."),
            ExpiresAt = expiresAt
        });

        _logger.LogInformation("The code of the first-run setup was sent through the new SMTP server");
        return (new SetupSendCodeResponse { Success = true, ExpiresAt = expiresAt }, null, 200);
    }

    public async Task<(LoginResponse? Response, string? Error, int StatusCode)> CompleteAsync(
        SetupCompleteRequest request, CancellationToken cancellationToken = default)
    {
        // A closed setup answers at once, without the lock (every request once the instance is set up).
        if (!await IsOpenAsync(cancellationToken))
        {
            return (null, ClosedMessage, 404);
        }

        var email = AccountEmail.Normalize(request.OwnerEmail);
        var code = VerificationCodes.Normalize(request.Code);
        try
        {
            var created = await _unitOfWork.ExecuteInTransactionAsync(async innerCt =>
            {
                // Setups that finish at once go one after the other, and the open setup, the token and the code are checked under the lock: the winner voids
                // the codes and retires the token only after its organizer is committed, so the loser finds the setup closed (404), never a token (403) or a
                // code (400) that the winner made void after the loser's first check.
                await _organizers.LockForSetupAsync(innerCt);
                if (!await IsOpenAsync(innerCt))
                {
                    return (Response: (LoginResponse?)null, Error: ClosedMessage, StatusCode: 404);
                }

                if (!_token.Matches(request.SetupToken))
                {
                    return (Response: (LoginResponse?)null, Error: TokenMessage, StatusCode: 403);
                }

                if (code is null)
                {
                    return (Response: (LoginResponse?)null, Error: WrongCodeMessage, StatusCode: 400);
                }

                // The code is bound to the token and the e-mail (a keyed hash), counted as a try before it is compared, and works once.
                var (check, pending) = _pending.TakeIfCodeMatches(email, _token.Sign(CodeBinding(email, code)), UtcNow);
                switch (check)
                {
                    case SetupCodeCheck.NoCode:
                        return (Response: (LoginResponse?)null, Error: NoCodeMessage, StatusCode: 400);
                    case SetupCodeCheck.Wrong:
                        return (Response: (LoginResponse?)null, Error: WrongCodeMessage, StatusCode: 400);
                    case SetupCodeCheck.TooManyAttempts:
                        return (Response: (LoginResponse?)null, Error: TooManyAttemptsMessage, StatusCode: 400);
                }

                var response = await CreateInstanceAsync(pending!, innerCt);
                return (Response: (LoginResponse?)response, Error: (string?)null, StatusCode: 200);
            }, cancellationToken);

            if (created.Response is null)
            {
                return (null, created.Error, created.StatusCode);
            }

            // The instance is set up: the codes of any other wizard are void and, unless the tests keep the setup open, the token goes with it.
            if (!_instance.AllowMultipleOrganizers)
            {
                _pending.Clear();
                _token.Retire();
            }

            _logger.LogInformation("The first-run setup is complete: organizer {OrganizerId} created", created.Response.OrganizerId);
            return (created.Response, null, 200);
        }
        catch (DuplicateAccountEmailException)
        {
            return (null, EmailTakenMessage, 409);
        }
    }

    private async Task<LoginResponse> CreateInstanceAsync(SetupPending pending, CancellationToken cancellationToken)
    {
        if (await _users.ExistsByEmailAsync(pending.Email, cancellationToken))
        {
            throw new DuplicateAccountEmailException(new InvalidOperationException("The e-mail of the owner has an account."));
        }

        var now = UtcNow;

        // The code proved the mailbox, so the owner starts verified.
        var user = new User
        {
            Id = Guid.NewGuid(),
            Email = pending.Email,
            PasswordHash = pending.PasswordHash,
            SecurityStamp = Guid.NewGuid(),
            Role = UserRole.Organizer,
            EmailVerifiedAt = now,
            CreatedAt = now,
            UpdatedAt = now
        };
        await _users.AddAsync(user, cancellationToken);
        await _users.SaveChangesAsync(cancellationToken);

        var organizer = new Organizer
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            OrganizationName = pending.OrganizationName,
            ContactEmail = pending.Email,
            CreatedAt = now,
            UpdatedAt = now
        };
        await _organizers.AddAsync(organizer, cancellationToken);
        await _organizers.SaveChangesAsync(cancellationToken);

        if (pending.Ico is not null || pending.Street is not null || pending.City is not null || pending.PostalCode is not null)
        {
            await _billing.AddAsync(new OrganizerBillingInfo
            {
                Id = Guid.NewGuid(),
                OrganizerId = organizer.Id,
                BillingName = pending.OrganizationName,
                ICO = pending.Ico,
                Street = pending.Street ?? string.Empty,
                City = pending.City ?? string.Empty,
                PostalCode = pending.PostalCode ?? string.Empty,
                Country = "CZ"
            }, cancellationToken);
            await _billing.SaveChangesAsync(cancellationToken);
        }

        // The own SMTP is verified: the code came through it.
        var added = await _mailSettings.TryAddAsync(new OrganizerMailSettings
        {
            Id = Guid.NewGuid(),
            OrganizerId = organizer.Id,
            Host = pending.SmtpHost,
            Port = pending.SmtpPort,
            Security = pending.SmtpSecurity,
            Username = pending.SmtpUsername,
            PasswordCipher = pending.SmtpPasswordCipher,
            OwnFromEmail = pending.FromEmail,
            OwnFromName = pending.FromName,
            VerifiedAt = now,
            UpdatedAt = now
        }, cancellationToken);
        if (!added)
        {
            throw new InvalidOperationException("The mail settings of a new organizer already exist.");
        }

        var response = await _auth.StartSessionAsync(user, cancellationToken);
        await _users.SaveChangesAsync(cancellationToken);
        return response;
    }

    private static string CodeBinding(string email, string code) => $"setup-code:{email}:{code}";
}
