using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Services;
using Tabormat.Application.Settings;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Backups;
using Tabormat.Infrastructure.Data;
using Tabormat.Infrastructure.OAuth;
using Tabormat.Shared.Enums;

namespace Tabormat.Infrastructure.Services;

/// <summary>
/// Retence provozních záznamů v hlavní DB (gdpr-email#13): tokeny pro reset hesla a refresh tokeny se mažou
/// <see cref="DataRetentionSettings.OperationalLogRetentionDays"/> dní po vypršení, e-maily z outboxu, které
/// dispatcher vzdal (DeadAt), stejnou dobu poté i s přílohami, a e-maily, které čekají na nastavení pošty (nebo na
/// SMTP server pořadatele) déle než tuto dobu od vzniku. Odeslané e-maily maže outbox hned. Počítadla neúspěšných přihlášení (LoginLockout) se mažou hned, jak jim
/// vyprší okno i zámek: nic už neblokují a obsahují síť klienta; výjimky sítí po resetu hesla hned, jak vyprší.
/// Žádosti o reset hesla se mažou, jakmile jsou vyřízené nebo prošlé
/// (<see cref="PasswordResetRequestProcessor.RequestLifetime"/>): nesou zadaný e-mail. Ověřovací kódy registrace (D-059)
/// se mažou den po vypršení: dál je potřebuje jen limit nových kódů za poslední hodinu.
/// Schránka pořadatele (D-098): zprávy příjmu, ze kterých e-mail nevznikl (duplicita, zahozená, neúspěšná), se mažou
/// <see cref="DataRetentionSettings.OperationalLogRetentionDays"/> dní po přijetí i se souborem, a syrové soubory zpráv (<c>mail/raw</c>),
/// na které nic neukazuje (smazání řádku se nedotáhlo k souboru), se mažou, jakmile jsou starší než den. E-mail schránky
/// (přiřazený i nepřiřazený) se časem nemaže nikdy: je to komunikace pořadatele (D-024) a maže ho jen pořadatel nebo spam.
/// Uložené zásady OÚ pořadatele a jejich revize retence nemaže.
/// Přihlášení AI klientů k MCP serveru (D-108): požadavky na souhlas a kódy, přístupové a obnovovací tokeny se mažou
/// <see cref="McpExpiredGrace"/> po vypršení (jen rezerva, na nic se nespoléhá), odvolané granty
/// <see cref="RevokedGrantRetention"/> po odvolání, granty bez živého tokenu (poslední obnovovací token vypršel, tj. nečinné
/// <see cref="Domain.Entities.McpGrant.IdleLifetime"/>) a granty smazaných účtů hned; klient bez grantu a bez otevřené žádosti o souhlas se maže
/// <see cref="UnconsentedClientLifetime"/> po vzniku, pokud ho nikdy nic nepoužilo (registrace je anonymní, tabulka se nesmí plnit), a
/// <see cref="UsedClientLifetime"/> po posledním použití, pokud už jednou připojen byl (klient si pamatuje své <c>client_id</c>).
/// Klíče REST API se mažou <see cref="EndedApiKeyRetention"/> po odvolání nebo vypršení a klíče smazaných účtů hned.
/// Audit instance (zálohy, aktualizace) se maže <see cref="InstanceAuditRetention"/> po zápisu; smazaný účet záznam nebere s sebou (záznam patří instanci).
/// Dumpy databáze před migracemi a před obnovou v <c>&lt;DataPath&gt;/backups</c> se mažou <see cref="BackupDumpRetention.MaxAge"/> po vzniku (i ten nejnovější).
/// Fakturační údaje pořadatele (<c>OrganizerBillingInfos</c>) tu nejsou: jsou to údaje organizace a faktury
/// nesou vlastní kopii údajů dodavatele, kterou tato retence nemaže (účetní doklady).
/// </summary>
public class DataRetentionService : IDataRetentionService
{
    /// <summary>
    /// A raw file younger than this is never an orphan: the download writes it before the row is committed, and the processor may be reading it.
    /// </summary>
    public static readonly TimeSpan OrphanRawFileGrace = TimeSpan.FromDays(1);

    /// <summary>
    /// An expired consent request, code or token is kept this long after it expires (D-108). Nothing depends on it: a token past its expiry is refused the same
    /// way whether its row is still there or not (the expiry is checked before the reuse of a spent token), so this is only a margin for a request that is
    /// still in flight and for clocks that differ between instances.
    /// </summary>
    public static readonly TimeSpan McpExpiredGrace = TimeSpan.FromDays(1);

    /// <summary>
    /// An entry of the audit of the tools that write (D-108, D-120) is kept this long. It is longer than the life of a grant on purpose: the user can see what a
    /// connection did after it was disconnected. The entries of a deleted account go at once.
    /// </summary>
    public static readonly TimeSpan McpAuditRetention = TimeSpan.FromDays(180);

    /// <summary>
    /// An entry of the audit of the instance (who downloaded a backup, who started an update) is kept this long: a year, so the owner can see who took the data of
    /// the instance over a whole season of camps. It belongs to the instance, so a deleted account leaves it (without its user).
    /// </summary>
    public static readonly TimeSpan InstanceAuditRetention = TimeSpan.FromDays(365);

    /// <summary>A revoked MCP grant is kept this long (the list of the user hides it at once), then deleted with its tokens (D-108).</summary>
    public static readonly TimeSpan RevokedGrantRetention = TimeSpan.FromDays(30);

    /// <summary>A key of the REST API is kept this long after it was revoked or expired (an expired one is in the list of its owner until then), then deleted.</summary>
    public static readonly TimeSpan EndedApiKeyRetention = TimeSpan.FromDays(30);

    /// <summary>
    /// An OAuth client that nobody has consented to (no grant, no consent request still open) and that no application has ever used (no code was exchanged,
    /// no token refreshed) is deleted this long after it was created. Registration is anonymous and costs an attacker nothing, so a client without a user behind
    /// it is not kept (D-108). An authorization request does not count as a use: it is just as anonymous.
    /// </summary>
    public static readonly TimeSpan UnconsentedClientLifetime = TimeSpan.FromHours(1);

    /// <summary>
    /// A client that was used once (a user did connect it) and has no grant now (it was disconnected, or it idled and was cleaned up) is kept this long after its
    /// last use. A native client keeps the <c>client_id</c> of its registration and presents it again on the next connection; deleting it after an hour would send
    /// that client to an "unknown application" page it cannot recover from by itself (D-112).
    /// </summary>
    public static readonly TimeSpan UsedClientLifetime = TimeSpan.FromDays(180);

    private const int PathBatchSize = 500;

    private readonly TabormatDbContext _db;
    private readonly IFileStorageService _files;
    private readonly DataRetentionSettings _settings;
    private readonly ILogger<DataRetentionService> _logger;
    private readonly TimeProvider _timeProvider;
    private readonly BackupDumpRetention _dumps;

    public DataRetentionService(
        TabormatDbContext db,
        IFileStorageService files,
        IOptions<DataRetentionSettings> settings,
        ILogger<DataRetentionService> logger,
        TimeProvider timeProvider,
        BackupDumpRetention dumps)
    {
        _db = db;
        _files = files;
        _dumps = dumps;
        _settings = settings.Value;
        _logger = logger;
        _timeProvider = timeProvider;
    }

    public async Task<int> PurgeExpiredAsync(CancellationToken cancellationToken = default)
    {
        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var cutoff = now.AddDays(-Math.Max(1, _settings.OperationalLogRetentionDays));

        var resetTokens = await _db.PasswordResetTokens
            .Where(t => t.ExpiresAt < cutoff)
            .ExecuteDeleteAsync(cancellationToken);
        var refreshTokens = await _db.RefreshTokens
            .Where(t => t.ExpiresAt < cutoff)
            .ExecuteDeleteAsync(cancellationToken);
        var deadEmails = await _db.EmailOutboxMessages
            // Dead ones 90 days after they died; the ones that never got out (no mail set up, the organizer's server down for good) 90 days after they were made.
            .Where(m => m.DeadAt != null ? m.DeadAt < cutoff : m.CreatedAt < cutoff)
            .ExecuteDeleteAsync(cancellationToken);
        // Attachments no message needs any more (the dispatcher removes them too, this catches the rest).
        var attachmentSets = await _db.EmailOutboxAttachmentSets
            .Where(s => s.CreatedAt < cutoff && !_db.EmailOutboxMessages.Any(m => m.AttachmentSetId == s.Id))
            .ExecuteDeleteAsync(cancellationToken);
        var loginThrottles = await PurgeLoginThrottlesAsync(now, cancellationToken);
        var expiredBefore = now - PasswordResetRequestProcessor.RequestLifetime;
        var resetRequests = await _db.PasswordResetRequests
            .Where(r => r.ProcessedAt != null || r.RequestedAt <= expiredBefore)
            .ExecuteDeleteAsync(cancellationToken);
        var codesExpiredBefore = now.AddDays(-1);
        var verificationCodes = await _db.EmailVerificationCodes
            .Where(c => c.ExpiresAt < codesExpiredBefore)
            .ExecuteDeleteAsync(cancellationToken);
        var teamInvitations = await _db.TeamInvitations.Where(i => i.ExpiresAt < codesExpiredBefore).ExecuteDeleteAsync(cancellationToken);
        var (inboundMessages, rawFiles) = await PurgeInboundMailAsync(now, cutoff, cancellationToken);
        var googleSignInsBefore = now.AddDays(-1);
        var googleSignIns = await _db.ExternalSignInRequests
            .Where(r => r.ExpiresAt < googleSignInsBefore)
            .ExecuteDeleteAsync(cancellationToken);
        // A passkey ceremony is worth nothing once it expired (five minutes).
        var passkeyChallenges = await _db.PasskeyChallenges
            .Where(c => c.ExpiresAt < now)
            .ExecuteDeleteAsync(cancellationToken);

        var (mcpRequests, mcpTokens, mcpGrants, mcpClients) = await PurgeMcpAsync(now, cancellationToken);
        var mcpAuditEntries = await PurgeMcpAuditAsync(now, cancellationToken);
        var mcpProposals = await PurgeMcpProposalsAsync(now, cancellationToken);
        var apiKeysEndedBefore = now - EndedApiKeyRetention;
        var apiKeys = await _db.ApiKeys
            .Where(k => k.RevokedAt < apiKeysEndedBefore || k.ExpiresAt < apiKeysEndedBefore || k.User.DeletedAt != null)
            .ExecuteDeleteAsync(cancellationToken);
        var instanceAuditBefore = now - InstanceAuditRetention;
        var instanceAuditEntries = await _db.InstanceAuditEntries
            .Where(e => e.CreatedAt < instanceAuditBefore)
            .ExecuteDeleteAsync(cancellationToken);
        var oldDumps = _dumps.DeleteOlderThan(now - BackupDumpRetention.MaxAge);

        _logger.LogInformation("Data retention: removed {ResetTokens} password reset token(s), {RefreshTokens} refresh token(s), {DeadEmails} dead outbox e-mail(s) and {AttachmentSets} attachment set(s) older than {Cutoff:o}, {LoginThrottles} expired login throttle(s), {ResetRequests} processed or expired password reset request(s), {VerificationCodes} expired e-mail verification code(s), {InboundMessages} finished inbound message(s) that never became an e-mail, {RawFiles} raw message file(s) of the mailbox, and of the MCP sign-in {McpRequests} consent request(s), {McpTokens} token(s) and document link(s), {McpGrants} grant(s), {McpClients} unused client(s) and {McpAuditEntries} audit entry(ies) of the tools that write and {McpProposals} proposal(s) of AI assistants, {ApiKeys} ended key(s) of the REST API, {InstanceAuditEntries} entry(ies) of the audit of the instance, {GoogleSignIns} sign-in(s) with Google, {PasskeyChallenges} expired passkey ceremony(ies) and {OldDumps} dump(s) of the database before migrations or a restore.",
            resetTokens, refreshTokens, deadEmails, attachmentSets, cutoff, loginThrottles, resetRequests, verificationCodes, inboundMessages, rawFiles, mcpRequests, mcpTokens, mcpGrants, mcpClients, mcpAuditEntries, mcpProposals, apiKeys, instanceAuditEntries, googleSignIns, passkeyChallenges, oldDumps);
        return resetTokens + refreshTokens + deadEmails + attachmentSets + loginThrottles + resetRequests + verificationCodes + teamInvitations + inboundMessages + rawFiles
            + mcpRequests + mcpTokens + mcpGrants + mcpClients + mcpAuditEntries + mcpProposals + apiKeys + instanceAuditEntries + googleSignIns + passkeyChallenges + oldDumps;
    }

    // The proposals of AI assistants (D-123): kept McpProposal.RetentionDays days from their making, waiting, used or thrown away alike; at once for a deleted account.
    private async Task<int> PurgeMcpProposalsAsync(DateTime now, CancellationToken cancellationToken) =>
        await _db.McpProposals
            .Where(p => p.CreatedAt < now.AddDays(-McpProposal.RetentionDays) || p.User.DeletedAt != null)
            .ExecuteDeleteAsync(cancellationToken);

    // The audit of the tools that write (D-120): past its retention, and at once for a deleted account (the entries are the account's own history).
    private async Task<int> PurgeMcpAuditAsync(DateTime now, CancellationToken cancellationToken)
    {
        var before = now - McpAuditRetention;
        return await _db.McpAuditEntries
            .Where(e => e.CreatedAt < before || e.User.DeletedAt != null)
            .ExecuteDeleteAsync(cancellationToken);
    }

    // The OAuth sign-in of the MCP server (D-108). Requests and tokens first, then the grants (their tokens go with them), then the clients nobody holds.
    private async Task<(int Requests, int Tokens, int Grants, int Clients)> PurgeMcpAsync(DateTime now, CancellationToken cancellationToken)
    {
        var expiredBefore = now - McpExpiredGrace;
        var requests = await _db.OAuthAuthorizationRequests
            .Where(r => r.ExpiresAt < expiredBefore)
            .ExecuteDeleteAsync(cancellationToken);
        var tokens = await _db.McpTokens
            .Where(t => t.ExpiresAt < expiredBefore)
            .ExecuteDeleteAsync(cancellationToken);

        // The links to generated documents live ten minutes (D-113); they are counted with the tokens, expired credentials of the same sign-in.
        tokens += await _db.McpDocumentLinks
            .Where(l => l.ExpiresAt < expiredBefore)
            .ExecuteDeleteAsync(cancellationToken);

        // A grant that is not revoked and has no token left is dead: its last refresh token expired (30 days without use) and was removed above.
        var revokedBefore = now - RevokedGrantRetention;
        var grants = await _db.McpGrants
            .Where(g => (g.RevokedAt != null && g.RevokedAt < revokedBefore)
                        || (g.RevokedAt == null && !g.Tokens.Any())
                        || g.User.DeletedAt != null)
            .ExecuteDeleteAsync(cancellationToken);

        var neverUsedBefore = now - UnconsentedClientLifetime;
        var usedBefore = now - UsedClientLifetime;
        var clients = await OAuthClientQueries.WithoutConsent(_db, now)
            .Where(c => (c.LastUsedAt == null && c.CreatedAt < neverUsedBefore) || (c.LastUsedAt != null && c.LastUsedAt < usedBefore))
            .ExecuteDeleteAsync(cancellationToken);
        return (requests, tokens, grants, clients);
    }

    // The mailbox of the organizers (D-098). The e-mails themselves are never touched here.
    private async Task<(int Messages, int RawFiles)> PurgeInboundMailAsync(DateTime now, DateTime cutoff, CancellationToken cancellationToken)
    {
        // A message that was a duplicate, was dropped or failed for good has no e-mail: nothing shows it to anybody, it only keeps the envelope
        // of the sender (address, IP). The row goes first, the file after, so a failure leaves a file the second step below finds, never a row
        // without its file.
        InboundMessageStatus[] finished = [InboundMessageStatus.Duplicate, InboundMessageStatus.Dropped, InboundMessageStatus.Failed];
        var expired = await _db.InboundMessages.AsNoTracking()
            .Where(m => finished.Contains(m.Status) && m.ReceivedAt < cutoff && !_db.InboundEmails.Any(e => e.InboundMessageId == m.Id))
            .Select(m => new { m.Id, m.RawPath })
            .ToListAsync(cancellationToken);
        var messages = 0;
        foreach (var batch in expired.Chunk(PathBatchSize))
        {
            var ids = batch.Select(m => m.Id).ToList();
            messages += await _db.InboundMessages.Where(m => ids.Contains(m.Id)).ExecuteDeleteAsync(cancellationToken);
        }

        var rawFiles = await DeleteUnreferencedRawFilesAsync(expired.Select(m => m.RawPath), cancellationToken);

        // A raw file no row points to: the delete of an e-mail could not remove it, or the download died between the file and the row.
        IReadOnlyList<StoredFileInfo> stored;
        try
        {
            stored = await _files.ListRawInboundMailAsync(cancellationToken);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning("The raw message files could not be listed ({ExceptionType}); the orphans are left for the next run.", ex.GetType().Name);
            return (messages, rawFiles);
        }

        var oldEnough = stored.Where(f => f.LastWriteUtc < now - OrphanRawFileGrace).Select(f => f.RelativePath);
        rawFiles += await DeleteUnreferencedRawFilesAsync(oldEnough, cancellationToken);
        return (messages, rawFiles);
    }

    // Deletes the files among <paramref name="paths"/> that no queue row and no e-mail of the mailbox points to; returns how many it removed.
    private async Task<int> DeleteUnreferencedRawFilesAsync(IEnumerable<string> paths, CancellationToken cancellationToken)
    {
        var deleted = 0;
        foreach (var batch in paths.Where(p => !string.IsNullOrWhiteSpace(p)).Distinct(StringComparer.Ordinal).Chunk(PathBatchSize))
        {
            var inUse = (await _db.InboundMessages.Where(m => batch.Contains(m.RawPath)).Select(m => m.RawPath).ToListAsync(cancellationToken))
                .Concat(await _db.InboundEmails.Where(e => batch.Contains(e.RawPath)).Select(e => e.RawPath).ToListAsync(cancellationToken))
                .ToHashSet(StringComparer.Ordinal);
            foreach (var path in batch.Where(p => !inUse.Contains(p)))
            {
                try
                {
                    if (await _files.DeleteFileAsync(path, cancellationToken))
                    {
                        deleted++;
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Not fatal: the next run finds the file again.
                    _logger.LogWarning("A raw message file could not be deleted ({ExceptionType}).", ex.GetType().Name);
                }
            }
        }

        return deleted;
    }

    private async Task<int> PurgeLoginThrottlesAsync(DateTime now, CancellationToken cancellationToken)
    {
        // An expired window counts from 1 again on the next attempt, so such a row no longer limits anything.
        var windowExpiredBefore = now - LoginLockout.FailureWindow;
        var networks = await _db.LoginThrottles
            .Where(t => t.WindowStart <= windowExpiredBefore && (t.LockedUntil == null || t.LockedUntil <= now))
            .ExecuteDeleteAsync(cancellationToken);
        var accounts = await _db.LoginAccountThrottles
            .Where(a => a.WindowStart <= windowExpiredBefore)
            .ExecuteDeleteAsync(cancellationToken);
        var resetGrants = await _db.LoginResetGrants
            .Where(g => g.ExpiresAt <= now)
            .ExecuteDeleteAsync(cancellationToken);
        return networks + accounts + resetGrants;
    }
}
