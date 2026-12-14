using System.Text.Json.Serialization;

namespace Tabormat.Shared.Enums;

[JsonConverter(typeof(JsonStringEnumConverter<ApplicationEmailType>))]
public enum ApplicationEmailType
{
    System,
    Invoice,
    Custom
}
