using System.Text.Json.Serialization;

namespace Tabormat.Shared.Enums;

/// <summary>Whose turn an item of the readiness of an application is (D-124).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ReadinessSeverity>))]
public enum ReadinessSeverity
{
    /// <summary>Something is missing and the parent has to do it (counts as a missing item).</summary>
    Missing,

    /// <summary>A state the organizer has to move on (a document waits for the review, the invoice is not issued yet): it is listed, but it is not a gap of the parent.</summary>
    Waiting,

    /// <summary>Done: an accepted document, a paid invoice.</summary>
    Done,
}
