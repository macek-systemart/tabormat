using System.Text.Json.Serialization;

namespace Tabormat.Shared.Enums;

[JsonConverter(typeof(JsonStringEnumConverter<UserRole>))]
public enum UserRole
{
    Organizer,
    Parent,
    Admin
}
