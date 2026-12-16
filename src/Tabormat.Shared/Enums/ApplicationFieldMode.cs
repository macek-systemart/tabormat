using System.Text.Json.Serialization;

namespace Tabormat.Shared.Enums;

/// <summary>How an event asks for a built-in field of the application (<c>ApplicationFieldCatalog</c>).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ApplicationFieldMode>))]
public enum ApplicationFieldMode
{
    /// <summary>The field is not asked for; what the client sends in it is not stored.</summary>
    Hidden,

    Optional,

    Required
}
