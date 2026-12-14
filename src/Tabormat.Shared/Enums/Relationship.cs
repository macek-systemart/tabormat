using System.Text.Json.Serialization;

namespace Tabormat.Shared.Enums;

[JsonConverter(typeof(JsonStringEnumConverter<Relationship>))]
public enum Relationship
{
    Mother,
    Father,
    Guardian,
    Other
}
