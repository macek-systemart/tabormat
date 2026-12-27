using Tabormat.Domain.Entities;

namespace Tabormat.Application.Interfaces;

public interface IOrganizerRepository
{
    Task<Organizer?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);
    Task<Organizer?> GetByIdWithUserAsync(Guid id, CancellationToken cancellationToken = default);
    /// <summary>The organizer with its privacy policy and consent texts (the conditions of opening a registration).</summary>
    Task<Organizer?> GetByIdWithLegalTextsAsync(Guid id, CancellationToken cancellationToken = default);
    Task<Organizer?> GetByUserIdAsync(Guid userId, CancellationToken cancellationToken = default);
    Task<bool> ExistsByUserIdAsync(Guid userId, CancellationToken cancellationToken = default);
    Task<OrganizerMember?> GetActiveMemberAsync(Guid userId, CancellationToken cancellationToken = default);
    Task<int> CountAllAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// The organization that runs the instance (the first-run setup creates it): the first organizer created; null while the
    /// instance is not set up. An instance has one organization; where several organizers are allowed (tests, development) the oldest one is it.
    /// </summary>
    Task<Organizer?> GetInstanceOrganizerAsync(CancellationToken cancellationToken = default);
    Task<OrganizerPrivacyPolicy?> GetRegistrationPolicyAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// The one organizer of the instance, for the brand of the instance (<c>IBrandingService</c>); null when there is none or
    /// several of them (the tests and development, where several organizers are allowed, keep the neutral brand of the software).
    /// </summary>
    Task<Organizer?> GetOnlyAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Takes the lock of the first-run setup for the rest of the open transaction (a PostgreSQL advisory lock), so two setups that finish at once run
    /// one after the other and the second one sees the organizer the first created.
    /// </summary>
    Task LockForSetupAsync(CancellationToken cancellationToken = default);
    Task<Organizer> AddAsync(Organizer organizer, CancellationToken cancellationToken = default);

    /// <summary>Removes the profile of an unverified account that a new registration replaces (D-059); billing details by cascade.</summary>
    void Remove(Organizer organizer);
    Task SaveChangesAsync(CancellationToken cancellationToken = default);
}
