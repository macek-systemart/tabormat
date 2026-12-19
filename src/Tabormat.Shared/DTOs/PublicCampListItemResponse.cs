namespace Tabormat.Shared.DTOs;

public class PublicCampListItemResponse
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public DateTime StartDate { get; set; }
    public DateTime EndDate { get; set; }
    public int? Capacity { get; set; }
    public int? CurrentApplicationCount { get; set; }
    public bool IsRegistrationOpen { get; set; }

    /// <summary>
    /// When the registration opens by its schedule: set only while it is closed and the opening is still to come (UTC), otherwise null. Only the card of the
    /// single event mode can have it, the public list holds open events only.
    /// </summary>
    public DateTime? RegistrationOpensAt { get; set; }

    /// <summary>A full event takes applications as waiting ones (D-128): the card says „přihlásit jako náhradník“ instead of „Obsazeno“.</summary>
    public bool AllowWaitlist { get; set; }

    /// <summary>
    /// A new application would not get a place: every place is held, or the event keeps a waitlist and the free places are for the ones who wait (D-133). The same
    /// value the detail of the event gives (<see cref="CampDetailResponse.IsFull"/>); public, whatever the organizer shows of <see cref="Capacity"/>.
    /// </summary>
    public bool IsFull { get; set; }
    public decimal Price { get; set; }
    public string Currency { get; set; } = string.Empty;
    public string? Location { get; set; }
    public int? MinAge { get; set; }
    public int? MaxAge { get; set; }
    public string OrganizerName { get; set; } = string.Empty;
    public string? PhotoUrl { get; set; }
    public GenderBreakdownResponse? GenderBreakdown { get; set; }
}
