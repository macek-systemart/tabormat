using System.Text.Json.Serialization;

namespace Tabormat.Shared.Enums;

/// <summary>Where the request of a parent to collect the child earlier stands (D-145).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<EarlyPickupStatus>))]
public enum EarlyPickupStatus
{
    /// <summary>No request.</summary>
    None = 0,

    /// <summary>The parent asked; the organizer has not answered.</summary>
    Requested = 1,

    /// <summary>The organizer confirmed it with one click (the parent got a fixed e-mail).</summary>
    Confirmed = 2
}
