using System.Text.Json.Serialization;

namespace Tabormat.Shared.Enums;

[JsonConverter(typeof(JsonStringEnumConverter<EventType>))]
public enum EventType
{
    Camp,
    Training,
    Other
}
