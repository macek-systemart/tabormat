namespace Tabormat.Shared;

/// <summary>The rules of the waitlist of an event (D-128, D-129) that the server, the frontend and the tests share.</summary>
public static class WaitlistRules
{
    /// <summary>How many days an offered place stays reserved for the parent when the organizer set nothing else (<c>Camp.WaitlistOfferDays</c>).</summary>
    public const int DefaultOfferDays = 3;

    public const int MinOfferDays = 1;

    public const int MaxOfferDays = 14;

    public static bool IsValidOfferDays(int days) => days is >= MinOfferDays and <= MaxOfferDays;

    /// <summary>
    /// A full event refuses a new application only when it keeps no waitlist (D-128): with one, the application goes on as a waiting one. The
    /// pages of the parent (catalog, detail, wizard) ask this instead of reading <c>IsFull</c> alone.
    /// </summary>
    public static bool RefusesApplicationsWhenFull(bool isFull, bool allowWaitlist) => isFull && !allowWaitlist;

    /// <summary>
    /// Where a new application goes (D-133): to the waitlist of an event that keeps one when no place is free, <b>and also when a place is free but somebody
    /// who waits could still be offered it</b>. The organizer offers a free place to anybody on the list; a newcomer who took it meanwhile would make the offer fail,
    /// so the place goes to the ones who were first. Without a waitlist the event takes the application while a place is free and refuses it otherwise (D-046).
    /// <paramref name="waitingWithoutOffer"/> counts the waiting applications that have no open offer: an open offer already holds its place (it is among the occupied
    /// ones), and one whose time has passed holds nothing, so that application counts again.
    /// </summary>
    public static bool QueuesNewApplication(bool allowWaitlist, int freePlaces, int waitingWithoutOffer) =>
        allowWaitlist && (freePlaces <= 0 || waitingWithoutOffer > 0);

    /// <summary>
    /// What the public <c>IsFull</c> says (D-128, D-133): no place is free, or the event keeps a waitlist and the free places are for the ones who wait, so a new application would
    /// not get a place. The parent learns this before sending the application; the server decides by <see cref="QueuesNewApplication"/>, which this follows.
    /// </summary>
    public static bool IsFull(int capacity, int occupiedPlaces, bool allowWaitlist, int waitingWithoutOffer) =>
        capacity - occupiedPlaces <= 0 || QueuesNewApplication(allowWaitlist, capacity - occupiedPlaces, waitingWithoutOffer);

    /// <summary>
    /// The order of the waiting applications of one event, computed and never stored (D-128): the earlier submission goes first and the id breaks
    /// a tie, so the order is the same on every read and nobody is renumbered. Leaving the list moves the ones behind forward.
    /// </summary>
    public static IReadOnlyDictionary<Guid, int> Positions(IEnumerable<(Guid ApplicationId, DateTime SubmittedAt)> waiting)
    {
        var positions = new Dictionary<Guid, int>();
        var position = 0;
        foreach (var (applicationId, _) in waiting.OrderBy(w => w.SubmittedAt).ThenBy(w => w.ApplicationId))
        {
            positions[applicationId] = ++position;
        }

        return positions;
    }
}
