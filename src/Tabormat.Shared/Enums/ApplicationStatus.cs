using System.Text.Json.Serialization;

namespace Tabormat.Shared.Enums;

[JsonConverter(typeof(JsonStringEnumConverter<ApplicationStatus>))]
public enum ApplicationStatus
{
    New,
    PendingCompletion,
    Approved,
    Rejected,
    Cancelled,

    /// <summary>A submitted application of a full event that waits for a place (D-128): it holds no place and has no invoice; the organizer offers it a place (<c>WaitlistOffer</c>) and the parent accepts it, which makes it <see cref="New"/>.</summary>
    Waitlisted
}
