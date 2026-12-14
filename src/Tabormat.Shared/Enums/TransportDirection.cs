using System.Text.Json.Serialization;

namespace Tabormat.Shared.Enums;

/// <summary>The direction of a transport option of an event (D-145): the way there (to the start of the event) or the way back (from its end).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<TransportDirection>))]
public enum TransportDirection
{
    /// <summary>To the event, on its first day.</summary>
    Outbound = 1,

    /// <summary>Back home, on its last day.</summary>
    Return = 2
}
