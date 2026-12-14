using System.Text.Json.Serialization;

namespace Tabormat.Shared.Enums;

/// <summary>Who made a change recorded in the history of an application (D-144).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ChangeActor>))]
public enum ChangeActor
{
    /// <summary>The parent, in the application after it was sent.</summary>
    Parent = 0,

    /// <summary>The organizer, in the detail of the application.</summary>
    Organizer = 1,

    /// <summary>The approval of a request of the parent: the organizer decided, the values are the parent's.</summary>
    Correction = 2
}
