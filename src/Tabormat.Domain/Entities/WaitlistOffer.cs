using Tabormat.Shared.Enums;

namespace Tabormat.Domain.Entities;

/// <summary>
/// An offer of a place to a waiting application (D-129). While <see cref="Status"/> is <see cref="WaitlistOfferStatus.Pending"/> and
/// <see cref="ExpiresAt"/> has not passed, the offer holds one place of the event (<c>CountOccupiedPlacesAsync</c>), so a place that was offered
/// is not lost to somebody else while the parent decides. At most one pending offer per application (a filtered unique index); the offers that were
/// answered or closed stay as the history the organizer reads.
/// </summary>
public class WaitlistOffer
{
    public Guid Id { get; set; }

    public Guid ApplicationId { get; set; }

    public DateTime OfferedAt { get; set; }

    /// <summary>The organizer or the administrator who offered the place (also through an AI client, which acts as its user); null once that user is gone.</summary>
    public Guid? OfferedByUserId { get; set; }

    /// <summary>Until when the place is reserved: <see cref="OfferedAt"/> plus <c>Camp.WaitlistOfferDays</c> at the time of the offer.</summary>
    public DateTime ExpiresAt { get; set; }

    public WaitlistOfferStatus Status { get; set; } = WaitlistOfferStatus.Pending;

    /// <summary>When the offer left <see cref="WaitlistOfferStatus.Pending"/> (answered, expired or withdrawn); null while it is pending.</summary>
    public DateTime? ClosedAt { get; set; }

    /// <summary>
    /// Concurrency token (PostgreSQL xmin): an answer of the parent, the withdrawal by a cancellation and the expiry by the background service all change the same
    /// row, so of two that meet the first write wins and the second is refused instead of closing the offer twice.
    /// </summary>
    public uint Version { get; set; }

    public Application Application { get; set; } = null!;

    public User? OfferedByUser { get; set; }
}
