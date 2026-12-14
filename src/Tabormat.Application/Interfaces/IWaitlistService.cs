using Tabormat.Shared.DTOs;

namespace Tabormat.Application.Interfaces;

/// <summary>
/// The waitlist of a full event (D-128, D-129): the organizer's list of the waiting applications, the offer of a place to one of them, the parent's answer
/// to the offer and the closing of an offer nobody answered. A waiting application holds no place; an open offer does, until its time.
/// </summary>
public interface IWaitlistService
{
    /// <summary>The waiting applications of the event in the order of the line, with where the event stands. The organizer of the event; the admin reads.</summary>
    Task<(WaitlistResponse? Response, string? Error, int StatusCode)> GetWaitlistAsync(
        Guid campId, Guid userId, bool isAdmin, int page, int pageSize, CancellationToken cancellationToken = default);

    /// <summary>
    /// The organizer offers a free place to a waiting application, whichever place in the line it has (the line is a suggestion, not a rule; the UI says so):
    /// the place is held for <c>Camp.WaitlistOfferDays</c> days and the parent gets an e-mail. Refused when no place is free or an offer is already open.
    /// </summary>
    Task<(WaitlistOfferResponse? Response, string? Error, int StatusCode)> OfferPlaceAsync(
        Guid applicationId, Guid userId, bool isAdmin = false, CancellationToken cancellationToken = default);

    /// <summary>The parent accepts the open offer: the application becomes New and goes on as any other (D-129). Only its parent; only before the offer lapses.</summary>
    Task<(WaitlistOfferAnswerResponse? Response, string? Error, int StatusCode)> AcceptOfferAsync(
        Guid applicationId, Guid parentUserId, bool isAdmin = false, CancellationToken cancellationToken = default);

    /// <summary>The parent declines the open offer: the offer is closed, the application stays on the waitlist and the organizer is told that the place is free again.</summary>
    Task<(WaitlistOfferAnswerResponse? Response, string? Error, int StatusCode)> DeclineOfferAsync(
        Guid applicationId, Guid parentUserId, bool isAdmin = false, CancellationToken cancellationToken = default);

    /// <summary>
    /// Withdraws the open offers of applications that leave the waitlist without answering (the organizer rejects or cancels them, the parent cancels). Returns how many offers
    /// were open. Changes are tracked and saved by the caller, in the transaction of the status change.
    /// </summary>
    Task<int> CancelOpenOffersAsync(IReadOnlyCollection<Guid> applicationIds, CancellationToken cancellationToken = default);

    /// <summary>
    /// Tells the organizer by e-mail that a place of the event is free and somebody waits for it. Nothing is sent when no place is free or nobody waits (without an open offer).
    /// Called after a place frees up: a cancellation, a rejection, an offer that was declined or lapsed, a capacity that was raised.
    /// </summary>
    Task NotifyFreePlaceAsync(Guid campId, CancellationToken cancellationToken = default);

    /// <summary>The ids of the open offers whose time has passed, oldest first.</summary>
    Task<List<Guid>> GetDueOfferIdsAsync(int take, CancellationToken cancellationToken = default);

    /// <summary>Closes one lapsed offer as expired and tells the organizer; false when there was nothing to close (answered, withdrawn or not due yet).</summary>
    Task<bool> ExpireOfferAsync(Guid offerId, CancellationToken cancellationToken = default);
}
