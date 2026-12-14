using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Tabormat.Application.Authorization;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Application.Security;
using Tabormat.Application.Settings;
using Tabormat.Domain.Entities;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Application.Services;

/// <inheritdoc cref="IOrganizerMailboxService"/>
public class OrganizerMailboxService : IOrganizerMailboxService
{
    public const string OrganizerNotFound = "Pořadatel nenalezen.";
    public const string UnavailableError =
        "Stahování pošty ze schránky teď na této instalaci Tabormatu nejde používat (chybí klíč k ukládání hesel).";
    public const string HostInvalidError = "Adresa serveru nemá platný tvar.";
    public const string UsernameInvalidError = "Uživatelské jméno nesmí obsahovat řídicí znaky.";
    public const string FolderInvalidError = "Název složky nesmí obsahovat řídicí znaky.";
    public const string PasswordRequiredError = "Zadejte heslo ke schránce.";
    public const string PasswordAgainError =
        "Při změně serveru, portu, zabezpečení nebo uživatele zadejte znovu i heslo. Uložené heslo se na jiný server neposílá.";
    public const string NothingToTestError = "Nejdřív uložte nastavení schránky.";
    public const string NothingToPollError = "Není co stahovat. Schránku nejdřív otestujte a zapněte stahování.";
    public const string PasswordUnreadableError = "Uložené heslo nejde přečíst. Zadejte ho znovu a uložte nastavení.";
    public const string ChangedMeanwhileError = "Nastavení se během testu změnilo. Otestujte ho znovu.";
    public const string InvalidValueError = "Nastavení obsahuje neplatnou hodnotu.";

    private readonly IOrganizerRepository _organizers;
    private readonly IOrganizerMailboxRepository _mailboxes;
    private readonly IMailboxTester _tester;
    private readonly ISecretProtector _secrets;
    private readonly IExternalMailHostPolicy _hostPolicy;
    private readonly IMailboxPollSignal _signal;
    private readonly MailboxPollingSettings _polling;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<OrganizerMailboxService> _logger;

    public OrganizerMailboxService(
        IOrganizerRepository organizers,
        IOrganizerMailboxRepository mailboxes,
        IMailboxTester tester,
        ISecretProtector secrets,
        IExternalMailHostPolicy hostPolicy,
        IMailboxPollSignal signal,
        IOptions<MailboxPollingSettings> polling,
        TimeProvider timeProvider,
        ILogger<OrganizerMailboxService> logger)
    {
        _organizers = organizers;
        _mailboxes = mailboxes;
        _tester = tester;
        _secrets = secrets;
        _hostPolicy = hostPolicy;
        _signal = signal;
        _polling = polling.Value;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    private DateTime UtcNow => _timeProvider.GetUtcNow().UtcDateTime;

    // Every call is a write for the check: the owner passes, the admin never does (AdminCannotAct), also for a read. The mailbox is the organizer's
    // own, and the admin sees only the summary of the state of the mail (E3), not the data that reach it.
    private async Task<(Organizer? Organizer, string? Error, int StatusCode)> AuthorizeAsync(
        Guid organizerId, Guid userId, bool isAdmin, CancellationToken cancellationToken)
    {
        var organizer = await _organizers.GetByIdAsync(organizerId, cancellationToken);
        if (organizer is null)
        {
            return (null, OrganizerNotFound, 404);
        }

        var access = ResourceAccess.ForOrganizer(organizer, new Caller(userId, isAdmin), AccessIntent.Write);
        return access.IsDenied ? (null, access.Error, access.StatusCode) : (organizer, null, 200);
    }

    public async Task<(MailboxResponse? Response, string? Error, int StatusCode)> GetAsync(
        Guid organizerId, Guid userId, bool isAdmin, CancellationToken cancellationToken = default)
    {
        var (organizer, error, statusCode) = await AuthorizeAsync(organizerId, userId, isAdmin, cancellationToken);
        if (organizer is null)
        {
            return (null, error, statusCode);
        }

        var mailbox = await _mailboxes.GetReadOnlyByOrganizerIdAsync(organizerId, cancellationToken);
        return (ToResponse(mailbox), null, 200);
    }

    public async Task<(MailboxResponse? Response, string? Error, int StatusCode)> UpdateAsync(
        Guid organizerId, Guid userId, bool isAdmin, UpdateMailboxRequest request, CancellationToken cancellationToken = default)
    {
        var (organizer, error, statusCode) = await AuthorizeAsync(organizerId, userId, isAdmin, cancellationToken);
        if (organizer is null)
        {
            return (null, error, statusCode);
        }

        if (!Enum.IsDefined(request.Protocol) || !Enum.IsDefined(request.Security))
        {
            return (null, InvalidValueError, 400);
        }

        var host = request.Host?.Trim().ToLowerInvariant() ?? string.Empty;
        var username = request.Username?.Trim() ?? string.Empty;
        var password = string.IsNullOrEmpty(request.Password) ? null : request.Password;
        var folder = FolderFor(request.Protocol, request.Folder);

        if (host.Length == 0 || HasInvalidHostCharacters(host))
        {
            return (null, HostInvalidError, 400);
        }

        if (username.Length == 0 || username.Any(char.IsControl))
        {
            return (null, UsernameInvalidError, 400);
        }

        if (folder is null)
        {
            return (null, FolderInvalidError, 400);
        }

        if (request.Port is < 1 or > 65535)
        {
            return (null, InvalidValueError, 400);
        }

        // Without the key no password can be stored and no mailbox downloaded.
        if (!_secrets.IsConfigured)
        {
            return (null, UnavailableError, 409);
        }

        try
        {
            await _hostPolicy.ValidateAsync(host, request.Port, ProtocolOf(request.Protocol), cancellationToken);
        }
        catch (MailHostNotAllowedException ex)
        {
            return (null, MailHostRejectionTexts.For(ex.Reason, ProtocolOf(request.Protocol)), 400);
        }

        var existing = await _mailboxes.GetByOrganizerIdAsync(organizerId, cancellationToken);
        var connectionChanged = existing is null
            || existing.Protocol != request.Protocol
            || !string.Equals(existing.Host, host, StringComparison.Ordinal)
            || existing.Port != request.Port
            || existing.Security != request.Security
            || !string.Equals(existing.Username, username, StringComparison.Ordinal);

        // The stored password is sent only to the server it was entered for: any change of the connection asks for it again (otherwise the saved
        // password plus a test would hand it to a server the caller just named).
        if (password is null)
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

        var now = UtcNow;
        var isNew = existing is null;
        var mailbox = existing ?? new OrganizerMailbox { Id = Guid.NewGuid(), OrganizerId = organizerId, CreatedAt = now };

        // Another mailbox (another type, user or folder, for POP3 also another server, whose UIDLs mean nothing elsewhere): nothing of the old starting
        // point holds, and the new one starts when the mailbox is tested. A server, port or security that is repaired is the same mailbox reached another
        // way (a wrong port, a server that moved to TLS), so the mail that came while it did not work is still wanted: the starting point and the cursor
        // stay, and for IMAP the UIDVALIDITY of the folder tells the rounds when it is another server after all.
        var startsOver = isNew
                         || existing!.Protocol != request.Protocol
                         || !string.Equals(existing.Username, username, StringComparison.Ordinal)
                         || !string.Equals(existing.Folder, folder, StringComparison.Ordinal)
                         || (request.Protocol == MailboxProtocol.Pop3 && !string.Equals(existing.Host, host, StringComparison.Ordinal));
        var enabling = request.Enabled && !mailbox.Enabled;
        // A mailbox the platform switched off after failures goes on from where it was (the mail that came meanwhile is wanted), a mailbox the organizer
        // switched off starts over from the moment it is enabled again.
        var resumesAfterFailures = enabling && !startsOver && mailbox.DisabledReason is not null && mailbox.BaselineAt is not null;
        startsOver |= enabling && !resumesAfterFailures;

        mailbox.Protocol = request.Protocol;
        mailbox.Host = host;
        mailbox.Port = request.Port;
        mailbox.Security = request.Security;
        mailbox.Username = username;
        mailbox.Folder = folder;
        if (password is not null)
        {
            mailbox.PasswordCipher = _secrets.Encrypt(password);
        }

        if (startsOver)
        {
            mailbox.BaselineAt = null;
            mailbox.UidValidity = null;
            mailbox.LastUid = null;
            mailbox.UidValidityResetAt = null;
            mailbox.LastSuccessAt = null;
            mailbox.SkippedTooLargeCount = 0;
            mailbox.NextPollAt = null;
            mailbox.LeaseUntil = null;
        }

        if (startsOver || resumesAfterFailures || password is not null)
        {
            // Whatever the settings were tested with is not what is saved now; the failures of the old ones are not the failures of the new ones.
            mailbox.VerifiedAt = null;
            mailbox.LastErrorCategory = null;
            mailbox.ConsecutiveFailures = 0;
            mailbox.DisabledReason = null;
            // The organizer starts it again, or names another server: a folder that is renumbered for that reason gets its restart (the one a day is for the
            // rounds on their own).
            mailbox.UidValidityResetAt = resumesAfterFailures || connectionChanged ? null : mailbox.UidValidityResetAt;
            // A round that is running with the old details must not write its outcome over the new ones (every write of a round is fenced by this lease).
            mailbox.LeaseUntil = null;
        }

        if (enabling)
        {
            mailbox.EnabledAt = resumesAfterFailures ? mailbox.EnabledAt ?? now : now;
        }

        mailbox.Enabled = request.Enabled;
        if (!request.Enabled)
        {
            mailbox.DisabledReason = null;
            mailbox.NextPollAt = null;
            // Switched off while a round runs: the rest of that round stores nothing.
            mailbox.LeaseUntil = null;
        }

        mailbox.UpdatedAt = now;

        // The save is against the concurrency token of the row: a round that claimed or wrote the mailbox since it was read here (it holds a lease this save
        // would not take from it) makes the save a conflict (409), and the organizer saves again. The UIDLs of a mailbox that starts over are forgotten in
        // the same transaction as the save, not before it.
        if (isNew)
        {
            await _mailboxes.AddAsync(mailbox, cancellationToken);
            await _mailboxes.SaveChangesAsync(cancellationToken);
        }
        else if (startsOver)
        {
            await _mailboxes.SaveChangesClearingSeenUidsAsync(mailbox.Id, cancellationToken);
        }
        else
        {
            await _mailboxes.SaveChangesAsync(cancellationToken);
        }

        _logger.LogInformation(
            "Mailbox of organizer {OrganizerId} saved (protocol {Protocol}, enabled {Enabled}, starts over {StartsOver})",
            organizerId, mailbox.Protocol, mailbox.Enabled, startsOver);

        return (ToResponse(mailbox), null, 200);
    }

    public async Task<(string? Error, int StatusCode)> DeleteAsync(
        Guid organizerId, Guid userId, bool isAdmin, CancellationToken cancellationToken = default)
    {
        var (organizer, error, statusCode) = await AuthorizeAsync(organizerId, userId, isAdmin, cancellationToken);
        if (organizer is null)
        {
            return (error, statusCode);
        }

        if (await _mailboxes.DeleteByOrganizerIdAsync(organizerId, cancellationToken))
        {
            _logger.LogInformation("Mailbox of organizer {OrganizerId} deleted", organizerId);
        }

        // Nothing to delete is the state the organizer asked for.
        return (null, 204);
    }

    public async Task<(MailboxTestResponse? Response, string? Error, int StatusCode)> TestAsync(
        Guid organizerId, Guid userId, bool isAdmin, CancellationToken cancellationToken = default)
    {
        var (organizer, error, statusCode) = await AuthorizeAsync(organizerId, userId, isAdmin, cancellationToken);
        if (organizer is null)
        {
            return (null, error, statusCode);
        }

        if (!_secrets.IsConfigured)
        {
            return (null, UnavailableError, 409);
        }

        var mailbox = await _mailboxes.GetReadOnlyByOrganizerIdAsync(organizerId, cancellationToken);
        if (mailbox is null || mailbox.PasswordCipher is null)
        {
            return (null, NothingToTestError, 409);
        }

        string password;
        try
        {
            password = _secrets.Decrypt(mailbox.PasswordCipher);
        }
        catch (SecretProtectionException ex)
        {
            // The key is gone or the text is damaged: only the organizer can fix it, by entering the password again.
            _logger.LogWarning("The stored mailbox password of organizer {OrganizerId} cannot be read ({Failure})", organizerId, ex.Failure);
            return (null, PasswordUnreadableError, 409);
        }

        var tested = new MailboxTestedDetails(
            mailbox.Protocol, mailbox.Host, mailbox.Port, mailbox.Security, mailbox.Username, mailbox.Folder, mailbox.PasswordCipher);

        // A mailbox that is enabled and has no starting point gets one from this very test, so the mail that comes after it is downloaded.
        var includeBaseline = mailbox.Enabled && mailbox.BaselineAt is null;
        var result = await _tester.TestAsync(
            new MailboxConnection(mailbox.Protocol, mailbox.Host, mailbox.Port, mailbox.Security, mailbox.Username, password, mailbox.Folder),
            includeBaseline,
            cancellationToken);

        if (result.Success)
        {
            var now = UtcNow;
            if (!await _mailboxes.MarkVerifiedAsync(organizerId, tested, now, includeBaseline ? result.Baseline : null, cancellationToken))
            {
                return (null, ChangedMeanwhileError, 409);
            }

            _signal.Notify();
            _logger.LogInformation("Mailbox of organizer {OrganizerId} verified ({Count} messages in it)", organizerId, result.MessageCount);
            return (new MailboxTestResponse { Success = true, MessageCount = result.MessageCount, VerifiedAt = now }, null, 200);
        }

        var category = result.Category ?? MailboxFailureCategories.Unknown;
        await _mailboxes.RecordTestFailureAsync(organizerId, tested, category, cancellationToken);
        _logger.LogInformation("Mailbox test of organizer {OrganizerId} failed ({Category})", organizerId, category);
        return (new MailboxTestResponse { Success = false, Category = category }, null, 200);
    }

    public async Task<(MailboxResponse? Response, string? Error, int StatusCode)> PollNowAsync(
        Guid organizerId, Guid userId, bool isAdmin, CancellationToken cancellationToken = default)
    {
        var (organizer, error, statusCode) = await AuthorizeAsync(organizerId, userId, isAdmin, cancellationToken);
        if (organizer is null)
        {
            return (null, error, statusCode);
        }

        if (!await _mailboxes.RequestPollAsync(organizerId, UtcNow, cancellationToken))
        {
            return (null, NothingToPollError, 409);
        }

        _signal.Notify();
        var mailbox = await _mailboxes.GetReadOnlyByOrganizerIdAsync(organizerId, cancellationToken);
        return (ToResponse(mailbox), null, 200);
    }

    /// <summary>The IMAP folder, or null for a name that is not one; POP3 has only the mailbox itself.</summary>
    private static string? FolderFor(MailboxProtocol protocol, string? folder)
    {
        if (protocol == MailboxProtocol.Pop3)
        {
            return OrganizerMailbox.DefaultFolder;
        }

        var name = string.IsNullOrWhiteSpace(folder) ? OrganizerMailbox.DefaultFolder : folder.Trim();
        if (name.Any(char.IsControl))
        {
            return null;
        }

        return name.Equals(OrganizerMailbox.DefaultFolder, StringComparison.OrdinalIgnoreCase) ? OrganizerMailbox.DefaultFolder : name;
    }

    private static MailProtocol ProtocolOf(MailboxProtocol protocol) => protocol == MailboxProtocol.Pop3 ? MailProtocol.Pop3 : MailProtocol.Imap;

    private MailboxResponse ToResponse(OrganizerMailbox? mailbox) => mailbox is null
        ? new MailboxResponse { Available = _secrets.IsConfigured, MaxMessageSizeMb = _polling.MaxMessageSizeMB }
        : new MailboxResponse
        {
            Available = _secrets.IsConfigured,
            Exists = true,
            Protocol = mailbox.Protocol,
            Host = mailbox.Host,
            Port = mailbox.Port,
            Security = mailbox.Security,
            Username = mailbox.Username,
            HasPassword = mailbox.PasswordCipher is not null,
            Folder = mailbox.Folder,
            Enabled = mailbox.Enabled,
            VerifiedAt = mailbox.VerifiedAt,
            EnabledAt = mailbox.EnabledAt,
            Active = mailbox.Enabled && mailbox.VerifiedAt is not null && mailbox.BaselineAt is not null,
            LastPolledAt = mailbox.LastPolledAt,
            LastSuccessAt = mailbox.LastSuccessAt,
            LastErrorCategory = mailbox.LastErrorCategory,
            ConsecutiveFailures = mailbox.ConsecutiveFailures,
            DisabledReason = mailbox.DisabledReason,
            SkippedTooLargeCount = mailbox.SkippedTooLargeCount,
            MaxMessageSizeMb = _polling.MaxMessageSizeMB
        };

    // The characters the guard also refuses in a host name; the guard itself runs where the server is used (DNS, the address rules).
    private static bool HasInvalidHostCharacters(string host) =>
        host.Any(c => char.IsWhiteSpace(c) || char.IsControl(c) || c is '/' or '\\' or '@' or '?' or '#' or '%' or '"' or '\'');
}
