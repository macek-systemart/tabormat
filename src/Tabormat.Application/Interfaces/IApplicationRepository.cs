using Tabormat.Application.Models;
using Tabormat.Shared.Enums;

using CampApplication = Tabormat.Domain.Entities.Application;

namespace Tabormat.Application.Interfaces;

public sealed record ParentMailPreference(string ContactEmail, bool CopyToAccount);

public interface IApplicationRepository
{
    /// <summary>Verified overrides for ordinary organizer messages only. Never used to group or identify parents.</summary>
    Task<Dictionary<Guid, ParentMailPreference>> GetParentMailPreferencesAsync(List<Guid> parentIds, CancellationToken cancellationToken);

    Task<CampApplication?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);
    Task<CampApplication?> GetByIdWithCampAsync(Guid id, CancellationToken cancellationToken = default);
    Task<CampApplication?> GetByIdWithCampAndOrganizerAsync(Guid id, CancellationToken cancellationToken = default);
    /// <summary>Locks applications in a stable order until the current transaction ends.</summary>
    Task LockForInvoiceChangesAsync(IReadOnlyCollection<Guid> ids, Guid? campId = null, CancellationToken cancellationToken = default);
    /// <summary>Reads the current status without reusing a tracked application.</summary>
    Task<ApplicationStatus?> GetCurrentStatusAsync(Guid id, CancellationToken cancellationToken = default);
    /// <summary>Počet rozpracovaných (neodeslaných, nezrušených) přihlášek rodiče na tábor.</summary>
    Task<int> CountOpenDraftsAsync(Guid campId, Guid parentId, CancellationToken cancellationToken = default);
    /// <summary>Whether the parent has any application for the camp, a draft included (who may read the definitions of the camp's fields and documents, A11).</summary>
    Task<bool> ExistsForParentAsync(Guid campId, Guid parentId, CancellationToken cancellationToken = default);
    /// <summary>
    /// Whether the parent has a submitted application for the camp that is alive: <c>New</c>, <c>PendingCompletion</c> or <c>Approved</c> (an allow-list, so a rejected, a cancelled and any
    /// status of a later stage is not one; who may read the information for parents of the event, D-123).
    /// </summary>
    Task<bool> ExistsLiveSubmittedForParentAsync(Guid campId, Guid parentId, CancellationToken cancellationToken = default);
    // Dotazy pro pořadatele/admina (seznamy, exporty, hromadné akce, počty) vrací jen odeslané přihlášky
    // (SubmittedAt != null); neodeslané drafty vidí jen rodič (GetByParentIdAsync, GetById*).
    Task<(List<CampApplication> Items, int TotalCount)> GetByCampIdAsync(
        Guid campId,
        ApplicationStatus? status,
        DateTime? submittedFrom,
        DateTime? submittedTo,
        int page,
        int pageSize,
        string sortBy,
        CancellationToken cancellationToken = default);
    Task<List<CampApplication>> GetAllByCampIdAsync(
        Guid campId,
        ApplicationStatus? status,
        DateTime? submittedFrom,
        DateTime? submittedTo,
        string sortBy,
        CancellationToken cancellationToken = default);
    Task<List<CampApplication>> GetByIdsAndCampIdAsync(List<Guid> ids, Guid campId, CancellationToken cancellationToken = default);

    /// <summary>Submitted applications of several events that are neither rejected nor cancelled, in one query (the readiness of events, D-124); a status the server learns later is returned too and the readiness decides about it.</summary>
    Task<List<CampApplication>> GetSubmittedLiveByCampIdsAsync(IReadOnlyCollection<Guid> campIds, CancellationToken cancellationToken = default);
    Task<(List<CampApplication> Items, int TotalCount)> GetByParentIdAsync(
        Guid parentId,
        ApplicationStatus? status,
        Guid? campId,
        DateTime? submittedFrom,
        DateTime? submittedTo,
        int page,
        int pageSize,
        string sortBy,
        CancellationToken cancellationToken = default);
    /// <summary>
    /// Odeslané přihlášky všech táborů pořadatele (přehled napříč tábory, B-032) s načteným táborem. Prázdné
    /// <paramref name="statuses"/> = všechny stavy; <paramref name="campId"/> zúží výběr na jeden tábor pořadatele
    /// (cizí tábor nic nevrátí). Řazení <c>submittedAt</c>, <c>camp</c> (s příponou <c>_desc</c> sestupně), výchozí
    /// nejnovější odeslané.
    /// </summary>
    Task<(List<CampApplication> Items, int TotalCount)> GetByOrganizerIdAsync(
        Guid organizerId,
        IReadOnlyCollection<ApplicationStatus> statuses,
        Guid? campId,
        int page,
        int pageSize,
        string? sortBy,
        CancellationToken cancellationToken = default);
    /// <summary>The submitted applications of the event that wait for a place, with their parents, the earliest submission first (D-128).</summary>
    Task<List<CampApplication>> GetWaitlistedByCampIdAsync(Guid campId, CancellationToken cancellationToken = default);
    /// <summary>The submission times of the waiting applications of the events (what the line is computed from, <c>WaitlistRules.Positions</c>).</summary>
    Task<List<WaitlistSubmission>> GetWaitlistSubmissionsAsync(IReadOnlyCollection<Guid> campIds, CancellationToken cancellationToken = default);
    /// <summary>Each event of the organizer (not deleted) where an application waits for a place: its capacity and how many wait, with and without an open offer.</summary>
    Task<List<WaitlistCampCount>> GetWaitlistCountsByOrganizerIdAsync(Guid organizerId, CancellationToken cancellationToken = default);
    Task<int> CountByCampIdAndStatusAsync(Guid campId, ApplicationStatus status, CancellationToken cancellationToken = default);
    Task<int> CountByOrganizerIdAndStatusAsync(Guid organizerId, ApplicationStatus status, CancellationToken cancellationToken = default);
    Task<int> CountByOrganizerIdAsync(Guid organizerId, CancellationToken cancellationToken = default);
    Task<int> CountAllAsync(CancellationToken cancellationToken = default);
    Task<CampApplication> AddAsync(CampApplication application, CancellationToken cancellationToken = default);

    /// <summary>Marks the application for deletion (its child rows go by cascade); persisted by <see cref="SaveChangesAsync"/>.</summary>
    void Remove(CampApplication application);
    Task SaveChangesAsync(CancellationToken cancellationToken = default);
}
