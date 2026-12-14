namespace Tabormat.Application.Models;

/// <summary>
/// An event of an organizer where somebody waits for a place (D-128): its capacity, how many applications wait and how many of them have no open offer of a place
/// yet (what the dashboard says „čeká na místo“ about).
/// </summary>
public sealed record WaitlistCampCount(Guid CampId, int Capacity, int Waiting, int WaitingWithoutOffer);
