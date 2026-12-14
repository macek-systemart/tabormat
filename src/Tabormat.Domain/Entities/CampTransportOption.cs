using Tabormat.Shared.Enums;

namespace Tabormat.Domain.Entities;

/// <summary>
/// One way to get to an event or home from it (D-145): a bus line, a meeting point, a pick-up at the gate. The organizer keeps the list in the editing of the event; the parent picks one for
/// the way there and one for the way back in the application (or says that the child travels on its own). The text is read by parents, so a person writes it in the app; an AI assistant only
/// proposes a change (<c>propose_transport_option</c>, D-147).
/// </summary>
public class CampTransportOption
{
    public const int NameMaxLength = 100;

    public const int PlaceMaxLength = 200;

    /// <summary>How many options an event may offer (a flood is refused, not queued).</summary>
    public const int MaxPerCamp = 30;

    public Guid Id { get; set; }

    public Guid CampId { get; set; }

    public TransportDirection Direction { get; set; }

    public string Name { get; set; } = string.Empty;

    public string? Place { get; set; }

    /// <summary>The time of the day of the departure or the meeting, on the first day of the event for the way there and on its last day for the way back.</summary>
    public TimeOnly Time { get; set; }

    public DateTime CreatedAt { get; set; }

    public DateTime UpdatedAt { get; set; }

    public Camp Camp { get; set; } = null!;
}
