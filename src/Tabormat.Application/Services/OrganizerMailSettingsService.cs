using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Tabormat.Application.Authorization;
using Tabormat.Application.Demo;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Application.Security;
using Tabormat.Application.Settings;
using Tabormat.Domain.Entities;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Application.Services;

/// <inheritdoc cref="IOrganizerMailSettingsService"/>
public class OrganizerMailSettingsService : IOrganizerMailSettingsService
{
    public const string OrganizerNotFound = "Pořadatel nenalezen.";
    public const string UnavailableError =
        "Vlastní SMTP server teď na této instalaci Tabormatu nejde používat (chybí klíč k ukládání hesel).";
    public const string HostRequiredError = "Vyplňte adresu serveru a port.";
    public const string FromRequiredError = "Vyplňte e-mailovou adresu odesílatele na vašem serveru.";
    public const string FromInvalidError = "E-mailová adresa odesílatele nemá platný tvar.";
    public const string FromNameInvalidError = "Jméno odesílatele nesmí obsahovat řídicí znaky.";
    public const string HostInvalidError = "Adresa serveru nemá platný tvar.";
    public const string PasswordRequiredError = "Zadejte heslo k vašemu serveru.";
    public const string PasswordAgainError =
        "Při změně serveru, portu, zabezpečení nebo uživatele zadejte znovu i heslo. Uložené heslo se na jiný server neposílá.";
    public const string NothingToTestError = "Nejdřív uložte server, port a adresu odesílatele.";
    public const string PasswordUnreadableError = "Uložené heslo nejde přečíst. Zadejte ho znovu a uložte nastavení.";
    public const string ChangedMeanwhileError = "Nastavení se během testu změnilo. Otestujte ho znovu.";
    public const string InvalidValueError = "Nastavení obsahuje neplatnou hodnotu.";
    public const string SavedMeanwhileError = "Nastavení se právě změnilo. Zkuste ho uložit znovu.";

    private readonly IOrganizerRepository _organizers;
    private readonly IOrganizerMailSettingsRepository _settings;
    private readonly IOwnSmtpTester _tester;
    private readonly ISecretProtector _secrets;
    private readonly IExternalMailHostPolicy _hostPolicy;
    private readonly SmtpSettings _instanceSmtp;
    private readonly IDemoMode _demo;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<OrganizerMailSettingsService> _logger;

    public OrganizerMailSettingsService(
        IOrganizerRepository organizers,
        IOrganizerMailSettingsRepository settings,
        IOwnSmtpTester tester,
        ISecretProtector secrets,
        IExternalMailHostPolicy hostPolicy,
        IOptions<SmtpSettings> instanceSmtp,
        IDemoMode demo,
        TimeProvider timeProvider,
        ILogger<OrganizerMailSettingsService> logger)
    {
        _organizers = organizers;
        _settings = settings;
        _tester = tester;
        _secrets = secrets;
        _hostPolicy = hostPolicy;
        _instanceSmtp = instanceSmtp.Value;
        _demo = demo;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    private DateTime UtcNow => _timeProvider.GetUtcNow().UtcDateTime;

    public async Task<(MailSettingsResponse? Response, string? Error, int StatusCode)> GetAsync(
        Guid organizerId, Guid userId, bool isAdmin, CancellationToken cancellationToken = default)
    {
        var organizer = await _organizers.GetByIdAsync(organizerId, cancellationToken);
        if (organizer is null)
        {
            return (null, OrganizerNotFound, 404);
        }

        var access = ResourceAccess.ForOrganizer(organizer, new Caller(userId, isAdmin), AccessIntent.Read);
        if (access.IsDenied)
        {
            return (null, access.Error, access.StatusCode);
        }

        var settings = await _settings.GetReadOnlyByOrganizerIdAsync(organizerId, cancellationToken);
        return (await ToResponseAsync(organizer, settings, cancellationToken), null, 200);
    }

    public Task<(MailSettingsResponse? Response, string? Error, int StatusCode)> UpdateAsync(
        Guid organizerId, Guid userId, bool isAdmin, UpdateMailSettingsRequest request, CancellationToken cancellationToken = default) =>
        UpdateOnceAsync(organizerId, userId, isAdmin, request, afterConflict: false, cancellationToken);

    // One pass of the update. When the first save of an organizer finds the row that the claim of the notification about new mail created between
    // the read and the save (D-098: the claim inserts the row of an organizer who never saved anything), the whole update runs once more against
    // that row (afterConflict); a second conflict is answered, not retried.
    private async Task<(MailSettingsResponse? Response, string? Error, int StatusCode)> UpdateOnceAsync(
        Guid organizerId, Guid userId, bool isAdmin, UpdateMailSettingsRequest request, bool afterConflict, CancellationToken cancellationToken)
    {
        var organizer = await _organizers.GetByIdAsync(organizerId, cancellationToken);
        if (organizer is null)
        {
            return (null, OrganizerNotFound, 404);
        }

        var access = ResourceAccess.ForOrganizer(organizer, new Caller(userId, isAdmin), AccessIntent.Write);
        if (access.IsDenied)
        {
            return (null, access.Error, access.StatusCode);
        }

        if (!Enum.IsDefined(request.ReplyMode) || !Enum.IsDefined(request.Security)
            || (request.ChangeNotification is { } notification && !Enum.IsDefined(notification)))
        {
            return (null, InvalidValueError, 400);
        }

        // A filled host is the own SMTP server of the organizer, and then everything it needs has to be there. An empty one means no own server:
        // nothing else of it is kept (the sender address stays, it is also where the replies go with the own mailbox).
        var host = NullIfEmpty(request.Host)?.ToLowerInvariant();
        var ownServer = host is not null;
        var port = ownServer ? request.Port : null;
        var username = ownServer ? NullIfEmpty(request.Username) : null;
        var fromEmail = NullIfEmpty(request.OwnFromEmail);
        var fromName = NullIfEmpty(request.OwnFromName);
        var password = ownServer && !string.IsNullOrEmpty(request.Password) ? request.Password : null;

        if (host is not null && HasInvalidHostCharacters(host))
        {
            return (null, HostInvalidError, 400);
        }

        if (fromEmail is not null && !ContactRules.IsValidEmail(fromEmail))
        {
            return (null, FromInvalidError, 400);
        }

        if (fromName is not null && fromName.Any(char.IsControl))
        {
            return (null, FromNameInvalidError, 400);
        }

        var existing = await _settings.GetByOrganizerIdAsync(organizerId, cancellationToken);
        var connectionChanged = existing is null
            ? ownServer
            : !string.Equals(existing.Host, host, StringComparison.Ordinal)
              || existing.Port != port
              || existing.Security != request.Security
              || !string.Equals(existing.Username, username, StringComparison.Ordinal);

        // Without the key no password can be stored and a new or changed own server cannot be used; the rest of the settings (the replies, the
        // notices) still saves, with the server as it is.
        if (ownServer && !_secrets.IsConfigured && (connectionChanged || password is not null))
        {
            return (null, UnavailableError, 409);
        }

        if (ownServer)
        {
            if (port is null)
            {
                return (null, HostRequiredError, 400);
            }

            if (fromEmail is null)
            {
                return (null, FromRequiredError, 400);
            }

            try
            {
                await _hostPolicy.ValidateAsync(host!, port.Value, MailProtocol.Smtp, cancellationToken);
            }
            catch (MailHostNotAllowedException ex)
            {
                return (null, MailHostRejectionTexts.For(ex.Reason), 400);
            }
        }

        // The stored password is sent only to the server it was entered for: any change of the connection asks for it again (otherwise the
        // saved password plus a test would hand it to a server the caller just named).
        if (username is not null && password is null)
        {
            if (existing?.PasswordCipher is null)
            {
                return (null, PasswordRequiredError, 400);
            }

            if (connectionChanged)
            {
                return (null, PasswordAgainError, 400);
            }
        }

        var isNew = existing is null;
        var settings = existing ?? new OrganizerMailSettings { Id = Guid.NewGuid(), OrganizerId = organizerId };

        var fromChanged = !string.Equals(settings.OwnFromEmail, fromEmail, StringComparison.OrdinalIgnoreCase);
        var passwordChanged = password is not null;

        settings.Host = host;
        settings.Port = port;
        settings.Security = request.Security;
        settings.Username = username;
        settings.OwnFromEmail = fromEmail;
        settings.OwnFromName = fromName;
        settings.ReplyMode = request.ReplyMode;
        if (request.NotifyOnNewMail is { } notifyOnNewMail)
        {
            settings.NotifyOnNewMail = notifyOnNewMail;
        }

        if (request.ChangeNotification is { } changeNotification)
        {
            settings.ChangeNotification = changeNotification;
        }

        if (username is null)
        {
            // A server without a login keeps no password.
            settings.PasswordCipher = null;
        }
        else if (password is not null)
        {
            settings.PasswordCipher = _secrets.Encrypt(password);
        }

        // The details are not tested any more once any of them changes; the failure of the old ones is not the failure of the new ones.
        if (connectionChanged || fromChanged || passwordChanged)
        {
            settings.VerifiedAt = null;
            settings.LastFailureAt = null;
            settings.LastFailureCategory = null;
        }

        settings.UpdatedAt = UtcNow;

        if (isNew)
        {
            if (!await _settings.TryAddAsync(settings, cancellationToken))
            {
                return afterConflict
                    ? (null, SavedMeanwhileError, 409)
                    : await UpdateOnceAsync(organizerId, userId, isAdmin, request, afterConflict: true, cancellationToken);
            }
        }
        else
        {
            await _settings.SaveChangesAsync(cancellationToken);
        }

        _logger.LogInformation("Mail settings of organizer {OrganizerId} saved (own server {OwnServer}, replies {ReplyMode})",
            organizerId, ownServer, settings.ReplyMode);

        return (await ToResponseAsync(organizer, settings, cancellationToken), null, 200);
    }

    public async Task<(SmtpTestResponse? Response, string? Error, int StatusCode)> TestSmtpAsync(
        Guid organizerId, Guid userId, bool isAdmin, CancellationToken cancellationToken = default)
    {
        var organizer = await _organizers.GetByIdAsync(organizerId, cancellationToken);
        if (organizer is null)
        {
            return (null, OrganizerNotFound, 404);
        }

        var access = ResourceAccess.ForOrganizer(organizer, new Caller(userId, isAdmin), AccessIntent.Write);
        if (access.IsDenied)
        {
            return (null, access.Error, access.StatusCode);
        }

        if (!_secrets.IsConfigured)
        {
            return (null, UnavailableError, 409);
        }

        var settings = await _settings.GetReadOnlyByOrganizerIdAsync(organizerId, cancellationToken);
        if (settings is null || string.IsNullOrWhiteSpace(settings.Host) || settings.Port is null || string.IsNullOrWhiteSpace(settings.OwnFromEmail))
        {
            return (null, NothingToTestError, 409);
        }

        string? password = null;
        if (!string.IsNullOrEmpty(settings.Username))
        {
            try
            {
                password = settings.PasswordCipher is null ? null : _secrets.Decrypt(settings.PasswordCipher);
            }
            catch (SecretProtectionException ex)
            {
                // The key is gone or the text is damaged: only the organizer can fix it, by entering the password again.
                _logger.LogWarning("The stored password of organizer {OrganizerId} cannot be read ({Failure})", organizerId, ex.Failure);
                return (null, PasswordUnreadableError, 409);
            }

            if (password is null)
            {
                return (null, PasswordRequiredError, 409);
            }
        }

        var tested = new OwnSmtpConnection(
            settings.Host, settings.Port.Value, settings.Security, NullIfEmpty(settings.Username), settings.PasswordCipher, settings.OwnFromEmail);

        var result = await _tester.TestAsync(new OwnSmtpTestRequest
        {
            Host = tested.Host,
            Port = tested.Port,
            Security = tested.Security,
            Username = tested.Username,
            Password = password,
            FromEmail = tested.FromEmail,
            FromName = settings.OwnFromName ?? organizer.OrganizationName,
            Recipient = organizer.ContactEmail
        }, cancellationToken);

        var now = UtcNow;
        if (result.Success)
        {
            if (!await _settings.MarkVerifiedAsync(organizerId, tested, now, cancellationToken))
            {
                return (null, ChangedMeanwhileError, 409);
            }

            _logger.LogInformation("Own SMTP of organizer {OrganizerId} verified", organizerId);
            return (new SmtpTestResponse { Success = true, VerifiedAt = now }, null, 200);
        }

        var category = result.Category ?? EmailEventCategories.Unknown;
        await _settings.RecordTestFailureAsync(organizerId, tested, category, now, cancellationToken);
        _logger.LogInformation("Own SMTP test of organizer {OrganizerId} failed ({Category})", organizerId, category);
        return (new SmtpTestResponse { Success = false, Category = category }, null, 200);
    }

    private async Task<MailSettingsResponse> ToResponseAsync(Organizer organizer, OrganizerMailSettings? settings, CancellationToken cancellationToken)
    {
        // The same test as the dispatcher's route, so that the banner and the sending agree.
        var ownSmtpActive = settings is not null && _secrets.IsConfigured && OrganizerMailSettingsRules.ToTransport(settings, organizer.OrganizationName) is not null;
        // No own server in use and none on the instance: the e-mails of the organizer have no way out and wait (the outbox keeps them). The public demo
        // sends nothing and keeps every e-mail for its page of the sent mail, so nothing waits there.
        var notConfigured = !_demo.IsEnabled && !ownSmtpActive && !_instanceSmtp.IsConfigured;
        return new MailSettingsResponse
        {
            OwnSmtpAvailable = _secrets.IsConfigured,
            Host = settings?.Host,
            Port = settings?.Port,
            Security = settings?.Security ?? OwnSmtpSecurity.StartTls,
            Username = settings?.Username,
            HasPassword = settings?.PasswordCipher is not null,
            OwnFromEmail = settings?.OwnFromEmail,
            OwnFromName = settings?.OwnFromName,
            ReplyMode = settings?.ReplyMode ?? MailReplyMode.ContactEmail,
            OwnMailboxAddress = NullIfEmpty(settings?.OwnFromEmail) ?? organizer.ContactEmail,
            VerifiedAt = settings?.VerifiedAt,
            OwnSmtpActive = ownSmtpActive,
            MailNotConfigured = notConfigured,
            WaitingEmailCount = notConfigured ? await _settings.CountEmailsAwaitingSetupAsync(organizer.Id, cancellationToken) : 0,
            LastFailureAt = settings?.LastFailureAt,
            LastFailureCategory = settings?.LastFailureCategory,
            NotifyOnNewMail = settings?.NotifyOnNewMail ?? true,
            ChangeNotification = settings?.ChangeNotification ?? ChangeNotificationMode.Digest
        };
    }

    internal static string? NullIfEmpty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    // The characters the guard also refuses in a host name; the guard itself runs only where the server is used (DNS, the address rules).
    internal static bool HasInvalidHostCharacters(string host) =>
        host.Any(c => char.IsWhiteSpace(c) || char.IsControl(c) || c is '/' or '\\' or '@' or '?' or '#' or '%' or '"' or '\'');
}

/// <summary>The rules of when the own SMTP of an organizer is the one the e-mails go through, and what the connection to it is made of.</summary>
public static class OrganizerMailSettingsRules
{
    /// <summary>Saved and verified (a test of exactly these details passed). The platform's key for the passwords is the caller's business.</summary>
    public static bool UsesOwnSmtp(OrganizerMailSettings settings) =>
        settings.VerifiedAt is not null
        && !string.IsNullOrWhiteSpace(settings.Host)
        && settings.Port is not null
        && !string.IsNullOrWhiteSpace(settings.OwnFromEmail);

    /// <summary>
    /// The own SMTP server of the organizer as the sender connects to it (D-095), or null when it cannot be used: it is not saved and verified, or a login is
    /// set without a stored password (a verified row has both, a damaged one is not used). The platform's key for the passwords is the caller's business.
    /// </summary>
    public static EmailTransport? ToTransport(OrganizerMailSettings settings, string? organizationName)
    {
        if (!UsesOwnSmtp(settings))
        {
            return null;
        }

        var hasLogin = !string.IsNullOrEmpty(settings.Username);
        if (hasLogin && string.IsNullOrEmpty(settings.PasswordCipher))
        {
            return null;
        }

        var fromName = string.IsNullOrWhiteSpace(settings.OwnFromName) ? organizationName : settings.OwnFromName;
        return new EmailTransport
        {
            Host = settings.Host!,
            Port = settings.Port!.Value,
            Security = settings.Security == OwnSmtpSecurity.SslOnConnect ? EmailTransportSecurity.SslOnConnect : EmailTransportSecurity.StartTls,
            Username = hasLogin ? settings.Username! : string.Empty,
            PasswordCipher = hasLogin ? settings.PasswordCipher! : string.Empty,
            FromEmail = settings.OwnFromEmail!.Trim(),
            FromName = OrganizerMailIdentityService.CutOff(fromName)
        };
    }
}

/// <summary>The Czech words for why the guard refused a mail server the organizer named (what to change, never where the name resolves).</summary>
public static class MailHostRejectionTexts
{
    public static string For(MailHostRejection reason) => For(reason, MailProtocol.Smtp);

    /// <summary>The same for the server of <paramref name="protocol"/>: the allowed ports it names are the ones of that protocol.</summary>
    public static string For(MailHostRejection reason, MailProtocol protocol) => reason switch
    {
        MailHostRejection.InvalidHost => "Adresa serveru není platné jméno ani IP adresa.",
        MailHostRejection.InternalHostName => "Takový server nelze použít, jméno míří do interní sítě. Zadejte veřejné jméno serveru své schránky.",
        MailHostRejection.PortNotAllowed => protocol switch
        {
            MailProtocol.Imap => "Tento port nelze použít. Povolené porty pro IMAP jsou 993 a 143.",
            MailProtocol.Pop3 => "Tento port nelze použít. Povolené porty pro POP3 jsou 995 a 110.",
            _ => "Tento port nelze použít. Povolené porty pro odesílání jsou 25, 465, 587 a 2525."
        },
        MailHostRejection.NotResolvable => "Jméno serveru se nepodařilo najít. Zkontrolujte, že je napsané správně.",
        MailHostRejection.AddressNotAllowed => "Server míří na neveřejnou adresu, kterou Tabormat z bezpečnostních důvodů nepoužívá.",
        MailHostRejection.Demo => "V ukázce se Tabormat k cizím serverům nepřipojuje.",
        _ => "Tento server nelze použít."
    };
}
