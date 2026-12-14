using Tabormat.Domain.Entities;

namespace Tabormat.Application.Interfaces;

/// <summary>The offers of a place to the waiting applications of a full event (D-129).</summary>
public interface IWaitlistOfferRepository
{
    Task AddAsync(WaitlistOffer offer, CancellationToken cancellationToken = default);

    /// <summary>The open offers of the applications, tracked (a caller closes them); at most one per application.</summary>
    Task<List<WaitlistOffer>> GetPendingByApplicationIdsAsync(IReadOnlyCollection<Guid> applicationIds, CancellationToken cancellationToken = default);

    /// <summary>The newest offer (any state) of each application that has one, by the application id.</summary>
    Task<Dictionary<Guid, WaitlistOffer>> GetLatestByApplicationIdsAsync(IReadOnlyCollection<Guid> applicationIds, CancellationToken cancellationToken = default);

    /// <summary>The ids of the open offers whose time has passed, oldest first (the background service closes each in a scope of its own).</summary>
    Task<List<Guid>> GetDueIdsAsync(DateTime now, int take, CancellationToken cancellationToken = default);

    /// <summary>One offer, tracked, with its application, the parent, the event and the organizer of the event (what closing it and the e-mail to the organizer need); null when there is none.</summary>
    Task<WaitlistOffer?> GetByIdWithContextAsync(Guid offerId, CancellationToken cancellationToken = default);

    Task SaveChangesAsync(CancellationToken cancellationToken = default);
}
