using System.Linq.Expressions;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Tabormat.Application.Authorization;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Application.Security;
using Tabormat.Application.Services;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Data;
using Tabormat.Shared.Enums;
using CampApplication = Tabormat.Domain.Entities.Application;

namespace Tabormat.Infrastructure.Services;

/// <summary>
/// Výmaz účtů rodičů (gdpr-email#13). Nic se nemaže kaskádou přes uživatele ani přes odeslané přihlášky — na ně vážou
/// faktury a platby (účetní doklady, 10 let). Osobní údaje se místo toho anonymizují na místě. Soubory se mažou
/// až po potvrzení transakce. Účet pořadatele aplikace nemaže: organizace je správce údajů a vymaže je sama, až aplikaci přestane používat.
/// </summary>
public class AccountDeletionService : IAccountDeletionService
{
    public const string OnlyParentAccountError = "Samoobslužně lze smazat jen účet rodiče.";

    public const string ActiveApplicationsError =
        "Účet nelze smazat, dokud máte odeslanou přihlášku na akci, která ještě neskončila. Přihlášku nejprve zrušte nebo kontaktujte pořadatele.";

    public const string ActiveApplicationsOfParentError =
        "Rodič má odeslanou přihlášku na akci, která ještě neskončila. Přihlášku nejprve zamítněte, nebo počkejte, až akce skončí.";

    /// <summary>The deletion of an account without a password, whose session is not a recent one.</summary>
    public const string SignInAgainToDeleteError = "Pro smazání účtu se přihlaste znovu.";

    /// <summary>The deletion of an account with a password, sent without it.</summary>
    public const string PasswordRequiredError = "Pro smazání účtu zadejte své heslo.";

    public const string ParentNotFoundError = "Rodič s tímto e-mailem u vaší organizace nemá odeslanou přihlášku.";

    public const string ParentOfAnotherOrganizerError =
        "Rodič má přihlášku i u jiného pořadatele, proto jeho účet nelze smazat. Smazat si ho může rodič sám po přihlášení.";


    private readonly TabormatDbContext _db;
    private readonly IPasswordHasher _passwordHasher;
    private readonly IPasswordConfirmationService _passwordConfirmation;
    private readonly IFileStorageService _fileStorage;
    private readonly ILogger<AccountDeletionService> _logger;
    private readonly TimeProvider _time;

    public AccountDeletionService(
        TabormatDbContext db,
        IPasswordHasher passwordHasher,
        IPasswordConfirmationService passwordConfirmation,
        IFileStorageService fileStorage,
        ILogger<AccountDeletionService> logger,
        TimeProvider time)
    {
        _db = db;
        _passwordHasher = passwordHasher;
        _passwordConfirmation = passwordConfirmation;
        _fileStorage = fileStorage;
        _logger = logger;
        _time = time;
    }

    public async Task<(string? Error, int StatusCode)> DeleteOwnAccountAsync(
        Guid userId, string? password, DateTime? authenticatedAt, string clientNetwork, CancellationToken cancellationToken = default)
    {
        var user = await _db.Users.FirstOrDefaultAsync(u => u.Id == userId, cancellationToken);
        if (user is null || user.DeletedAt is not null)
            return ("Účet nebyl nalezen.", 404);

        if (user.Role != UserRole.Parent)
            return (OnlyParentAccountError, 400);

        if (!user.HasPassword)
        {
            // An account made by Google has no password to confirm with: a recent sign-in stands for it, a session left open does not.
            if (!RecentSignIn.Is(authenticatedAt, _time.GetUtcNow().UtcDateTime))
                return (SignInAgainToDeleteError, 403);
        }
        else
        {
            if (string.IsNullOrEmpty(password))
                return (PasswordRequiredError, 400);

            // Reserved in the login counters before the transaction below opens (the reservation has its own) and while the
            // account still has its e-mail, which keys the counters (Anonymize replaces it).
            switch (await _passwordConfirmation.ConfirmAsync(user, password, clientNetwork, cancellationToken))
            {
                case PasswordConfirmationResult.Locked:
                    return (PasswordConfirmationService.LockedMessage, 429);
                case PasswordConfirmationResult.Wrong:
                    return ("Nesprávné heslo.", 400);
            }
        }

        return await EraseParentAsync(user, ActiveApplicationsError, onlyOfOrganizerId: null, eraseApplicationData: false, cancellationToken);
    }

    public async Task<(string? Error, int StatusCode)> EraseParentAccountAsync(
        Guid organizerId, Guid callerUserId, bool callerIsAdmin, string parentEmail, bool eraseApplicationData = false, CancellationToken cancellationToken = default)
    {
        var organizer = await _db.Organizers.AsNoTracking().FirstOrDefaultAsync(o => o.Id == organizerId, cancellationToken);
        if (organizer is null)
            return ("Pořadatel nenalezen.", 404);

        var access = ResourceAccess.ForOrganizer(organizer, new Caller(callerUserId, callerIsAdmin), AccessIntent.Write);
        if (access.IsDenied)
            return (access.Error, access.StatusCode);

        // The parent is found by the e-mail of the account, and only among the parents who have a submitted application at this organizer: a draft is not
        // known to the organizer, and any other account is none of the organizer's business. The answer does not tell the two apart.
        var email = AccountEmail.Normalize(parentEmail);
        var parent = await _db.Users.FirstOrDefaultAsync(u =>
            u.Email == email &&
            u.Role == UserRole.Parent &&
            u.DeletedAt == null &&
            _db.Applications.Any(a => a.ParentId == u.Id && a.SubmittedAt != null && a.Camp.OrganizerId == organizerId), cancellationToken);
        if (parent is null)
            return (ParentNotFoundError, 404);

        var result = await EraseParentAsync(parent, ActiveApplicationsOfParentError, organizerId, eraseApplicationData, cancellationToken);
        if (result.StatusCode == 204)
            _logger.LogInformation("Parent account {UserId} erased at the request of organizer {OrganizerId} (application data erased: {ApplicationData}).",
                parent.Id, organizerId, eraseApplicationData);
        return result;
    }

    /// <summary>
    /// The erasure of a parent's account, shared by the parent's own deletion and the organizer's (the caller has already decided who may do it): the drafts go,
    /// the credentials go, the account is anonymized. A submitted application at an event that has not ended stops it (409 with the caller's wording).
    /// <paramref name="onlyOfOrganizerId"/> is set by an organizer's erasure: the account is one for every organizer, so an application (a draft too) at any
    /// other organizer stops it (409), checked under the lock below. <paramref name="eraseApplicationData"/> (only with an organizer's erasure, so every
    /// application of the parent is at that organizer) also erases what the submitted applications hold about the child and the family
    /// (<see cref="EraseApplicationDataAsync"/>); the applications, their invoices and payments stay.
    /// </summary>
    private async Task<(string? Error, int StatusCode)> EraseParentAsync(
        User user, string activeApplicationsError, Guid? onlyOfOrganizerId, bool eraseApplicationData, CancellationToken cancellationToken)
    {
        var userId = user.Id;
        // Drafts were never handed over to an organizer - they are the parent's own data and go away completely.
        // Everything else is the organizer's (controller's) record and stays with the organizer: the organizer also
        // sees unsubmitted applications and can approve, reject or return them, so only Status tells a draft apart.
        List<Guid> draftIds;
        List<string> files;
        await using (var transaction = await _db.Database.BeginTransactionAsync(cancellationToken))
        {
            // A profile save or contact verification must either precede this erasure or see an already deleted account.
            await _db.Database.SqlQuery<Guid>($"SELECT \"Id\" AS \"Value\" FROM \"Users\" WHERE \"Id\" = {userId} FOR UPDATE").ToListAsync(cancellationToken);
            // Lock the parent's applications for the rest of the transaction: a submit in another tab, an organizer's
            // status change or a new invoice waits until the account is gone (and then fails), or - if it came
            // first - is committed before the checks below read the applications.
            await _db.Database
                .SqlQuery<Guid>($"SELECT \"Id\" AS \"Value\" FROM \"Applications\" WHERE \"ParentId\" = {userId} FOR UPDATE")
                .ToListAsync(cancellationToken);

            if (onlyOfOrganizerId is { } organizerId &&
                await _db.Applications.AnyAsync(a => a.ParentId == userId && a.Camp.OrganizerId != organizerId, cancellationToken))
                return (ParentOfAnotherOrganizerError, 409);

            draftIds = await _db.Applications
                .Where(IsDraftOf(userId))
                .Select(a => a.Id)
                .ToListAsync(cancellationToken);
            files = await CollectApplicationFilesAsync(draftIds, cancellationToken);

            var today = DateTime.UtcNow.Date;
            var hasActiveApplication = await _db.Applications.AnyAsync(a =>
                a.ParentId == userId &&
                ((a.Status == ApplicationStatus.New && a.SubmittedAt != null) ||
                 a.Status == ApplicationStatus.PendingCompletion ||
                 a.Status == ApplicationStatus.Approved ||
                 a.Status == ApplicationStatus.Waitlisted) &&
                a.Camp.EndDate >= today, cancellationToken);
            if (hasActiveApplication)
                return (activeApplicationsError, 409);

            // Belt and braces: the DELETE repeats the draft condition and must remove exactly the selected drafts.
            var deleted = await _db.Applications
                .Where(a => draftIds.Contains(a.Id))
                .Where(IsDraftOf(userId))
                .ExecuteDeleteAsync(cancellationToken);
            if (deleted != draftIds.Count)
                return (activeApplicationsError, 409);

            if (eraseApplicationData && onlyOfOrganizerId is not null)
            {
                var submittedIds = await _db.Applications.Where(a => a.ParentId == userId).Select(a => a.Id).ToListAsync(cancellationToken);
                files.AddRange(await CollectApplicationFilesAsync(submittedIds, cancellationToken));
                await EraseApplicationDataAsync(submittedIds, cancellationToken);
            }

            await _db.ChildProfiles.Where(p => p.ParentId == userId).ExecuteDeleteAsync(cancellationToken);
            await _db.ParentProfiles.Where(p => p.UserId == userId).ExecuteDeleteAsync(cancellationToken);
            await _db.EmailVerificationCodes.Where(c => c.UserId == userId).ExecuteDeleteAsync(cancellationToken);
            await RevokeCredentialsAsync(userId, cancellationToken);
            Anonymize(user);
            await _db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }

        await DeleteFilesAsync(files, cancellationToken);
        _logger.LogInformation("Parent account {UserId} deleted: {DraftCount} draft application(s) removed.", userId, draftIds.Count);
        return (null, 204);
    }

    /// <summary>
    /// What submitted applications hold about the child and the family, erased in place (the transaction is the caller's): the child and the main guardian are
    /// anonymized, the second guardian, the answers, the documents, the files, the e-mail log, the history of the changes, the requests for a correction and
    /// the transport and handover (with the adults who may collect the child) are deleted, the parent's note and the texts of a decision are emptied. The
    /// applications, their invoices and payments (accounting documents) stay; the files on the disk go after the commit.
    /// </summary>
    private async Task EraseApplicationDataAsync(List<Guid> applicationIds, CancellationToken cancellationToken)
    {
        if (applicationIds.Count == 0)
            return;

        var now = DateTime.UtcNow;
        await _db.ChildInfos.Where(c => applicationIds.Contains(c.ApplicationId)).ExecuteUpdateAsync(s => s
            .SetProperty(c => c.FirstName, AnonymizedAccount.PlaceholderName)
            .SetProperty(c => c.LastName, string.Empty)
            .SetProperty(c => c.DateOfBirth, (DateTime?)null)
            .SetProperty(c => c.Gender, (Gender?)null)
            .SetProperty(c => c.BirthNumber, (string?)null)
            .SetProperty(c => c.HealthInsuranceCompanyId, (Guid?)null)
            .SetProperty(c => c.HealthInsuranceCompanyOther, (string?)null)
            .SetProperty(c => c.HealthRestrictions, (string?)null)
            .SetProperty(c => c.UpdatedAt, now), cancellationToken);
        await _db.PrimaryGuardians.Where(g => applicationIds.Contains(g.ApplicationId)).ExecuteUpdateAsync(s => s
            .SetProperty(g => g.FirstName, AnonymizedAccount.PlaceholderName)
            .SetProperty(g => g.LastName, string.Empty)
            .SetProperty(g => g.Email, string.Empty)
            .SetProperty(g => g.Phone, string.Empty)
            .SetProperty(g => g.Address, (string?)null)
            .SetProperty(g => g.UpdatedAt, now), cancellationToken);
        await _db.SecondaryGuardians.Where(g => applicationIds.Contains(g.ApplicationId)).ExecuteDeleteAsync(cancellationToken);
        await _db.CustomFieldValues.Where(v => applicationIds.Contains(v.ApplicationId)).ExecuteDeleteAsync(cancellationToken);
        await _db.ApplicationDocuments.Where(d => applicationIds.Contains(d.ApplicationId)).ExecuteDeleteAsync(cancellationToken);
        await _db.ApplicationFiles.Where(f => applicationIds.Contains(f.ApplicationId)).ExecuteDeleteAsync(cancellationToken);
        // Messages, private drafts, read positions and attachment metadata cascade with the thread.
        await _db.ApplicationConversations.Where(t => applicationIds.Contains(t.ApplicationId)).ExecuteDeleteAsync(cancellationToken);
        await _db.ApplicationEmailLogs.Where(l => applicationIds.Contains(l.ApplicationId)).ExecuteDeleteAsync(cancellationToken);
        // The history names the request it came from, so it goes first.
        await _db.ApplicationChangeLogs.Where(l => applicationIds.Contains(l.ApplicationId)).ExecuteDeleteAsync(cancellationToken);
        await _db.ApplicationChangeRequests.Where(r => applicationIds.Contains(r.ApplicationId)).ExecuteDeleteAsync(cancellationToken);
        // The adults who may collect the child go with the logistics (cascade).
        await _db.ApplicationLogistics.Where(l => applicationIds.Contains(l.ApplicationId)).ExecuteDeleteAsync(cancellationToken);
        await _db.ApplicationConsents.Where(c => applicationIds.Contains(c.ApplicationId)).ExecuteUpdateAsync(s => s
            .SetProperty(c => c.ParentNote, (string?)null)
            .SetProperty(c => c.UpdatedAt, now), cancellationToken);
        await _db.Applications.Where(a => applicationIds.Contains(a.Id)).ExecuteUpdateAsync(s => s
            .SetProperty(a => a.RejectionReason, (string?)null)
            .SetProperty(a => a.CompletionMessage, (string?)null)
            .SetProperty(a => a.UpdatedAt, now), cancellationToken);
    }

    /// <summary>Rozpracovaná přihláška rodiče: neodeslaná, pořadatel s ní nic neudělal a nemá fakturu.</summary>
    private Expression<Func<CampApplication, bool>> IsDraftOf(Guid parentId) => a =>
        a.ParentId == parentId &&
        a.Status == ApplicationStatus.New &&
        a.SubmittedAt == null &&
        !_db.Invoices.Any(i => i.ApplicationId == a.Id);

    private void Anonymize(User user)
    {
        var now = DateTime.UtcNow;
        user.Email = AnonymizedAccount.EmailFor(user.Id);
        RegistrationNotice.Record(user, null, now);
        // Nobody knows this password; the account can never be signed in to again.
        user.PasswordHash = _passwordHasher.HashPassword(Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)));
        user.DeletedAt = now;
        user.UpdatedAt = now;
    }

    private async Task RevokeCredentialsAsync(Guid userId, CancellationToken cancellationToken)
    {
        await _db.RefreshTokens.Where(t => t.UserId == userId).ExecuteDeleteAsync(cancellationToken);
        await _db.PasswordResetTokens.Where(t => t.UserId == userId).ExecuteDeleteAsync(cancellationToken);
        // The AI applications the user connected (D-108): the grants go, their tokens with them (cascade); nothing of the account may outlive it.
        await _db.McpGrants.Where(g => g.UserId == userId).ExecuteDeleteAsync(cancellationToken);
        // The keys of the REST API act as the account: none outlives it.
        await _db.ApiKeys.Where(k => k.UserId == userId).ExecuteDeleteAsync(cancellationToken);
        // What those applications did (the audit of D-120) is the user's own record, and the account is only anonymized, so no foreign key takes it along.
        await _db.McpAuditEntries.Where(e => e.UserId == userId).ExecuteDeleteAsync(cancellationToken);
        // The proposals of the AI applications (D-123) are just as much the account's own: nothing of them outlives it.
        await _db.McpProposals.Where(p => p.UserId == userId).ExecuteDeleteAsync(cancellationToken);
        // The linked Google account would sign in to nothing, and its subject is a datum of the person; the sign-ins with Google that are under way end.
        await _db.ExternalLogins.Where(l => l.UserId == userId).ExecuteDeleteAsync(cancellationToken);
        await _db.ExternalSignInRequests.Where(r => r.LinkUserId == userId || r.ResultUserId == userId).ExecuteDeleteAsync(cancellationToken);
        // The passkeys would sign in to nothing; the registrations under way end with them.
        await _db.PasskeyCredentials.Where(c => c.UserId == userId).ExecuteDeleteAsync(cancellationToken);
        await _db.PasskeyChallenges.Where(c => c.UserId == userId).ExecuteDeleteAsync(cancellationToken);
    }

    private async Task<List<string>> CollectApplicationFilesAsync(List<Guid> applicationIds, CancellationToken cancellationToken)
    {
        var documents = await _db.ApplicationDocuments
            .Where(d => applicationIds.Contains(d.ApplicationId))
            .Select(d => d.StoragePath)
            .ToListAsync(cancellationToken);
        var customFieldFiles = await _db.CustomFieldValues
            .Where(v => applicationIds.Contains(v.ApplicationId) && v.FileValue != null)
            .Select(v => v.FileValue!)
            .ToListAsync(cancellationToken);
        var applicationFiles = await _db.ApplicationFiles
            .Where(f => applicationIds.Contains(f.ApplicationId))
            .Select(f => f.StoragePath)
            .ToListAsync(cancellationToken);
        var conversationFiles = await _db.ConversationAttachments
            .Where(f => applicationIds.Contains(f.Message.ApplicationId))
            .Select(f => f.StoragePath)
            .ToListAsync(cancellationToken);
        return documents.Concat(customFieldFiles).Concat(applicationFiles).Concat(conversationFiles).Where(p => !string.IsNullOrWhiteSpace(p)).ToList();
    }

    private async Task DeleteFilesAsync(IEnumerable<string> files, CancellationToken cancellationToken)
    {
        foreach (var file in files)
        {
            try
            {
                await _fileStorage.DeleteFileAsync(file, cancellationToken);
            }
            catch (Exception ex)
            {
                // The database is already anonymized; an orphaned file is reported, not fatal.
                _logger.LogWarning(ex, "Failed to delete a file of an erased account.");
            }
        }
    }
}
