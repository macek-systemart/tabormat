using System.Text.Json.Serialization;

namespace Tabormat.Shared.Enums;

/// <summary>How an organizer is told that a parent changed an application after sending it or asked for a correction (D-144): once a day in a digest (the default), at once, or not at all.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ChangeNotificationMode>))]
public enum ChangeNotificationMode
{
    /// <summary>One e-mail a day with what changed since the last one.</summary>
    Digest = 0,

    /// <summary>An e-mail after every change.</summary>
    Immediate = 1,

    /// <summary>No e-mail; the change is in the history of the application and in the tile "Žádosti o opravu".</summary>
    Off = 2
}
