namespace Tabormat.Application.Models;

/// <summary>
/// What the event says about its places, read <b>after</b> the row of the event was locked (<c>ICampRepository.ExecuteWithCampLockAsync</c>). A check of the capacity under the lock
/// must use these values and not the ones of an entity that was loaded before the lock was granted: the organizer may have lowered the capacity, or switched the waitlist off,
/// in between (D-133).
/// </summary>
public sealed record CampLockState(int Capacity, bool AllowWaitlist, int WaitlistOfferDays);
