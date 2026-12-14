using System.Text.Json.Serialization;

namespace Tabormat.Shared.Enums;

/// <summary>How a cell of an extra column of the entry check (D-141) is shown: a plain value, a value that is fine, a value the organizer should look at.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<CheckInCellState>))]
public enum CheckInCellState
{
    Info,
    Ok,
    Attention,
}
