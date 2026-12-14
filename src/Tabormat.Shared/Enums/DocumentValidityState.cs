using System.Text.Json.Serialization;

namespace Tabormat.Shared.Enums;

/// <summary>
/// Whether an uploaded document is still valid on the last day of the event (D-138, W1). The state is computed from the issue date, the validity of the
/// document type and the end of the event, never stored: a change of the event dates or of the validity changes it at once.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<DocumentValidityState>))]
public enum DocumentValidityState
{
    /// <summary>The document type of the event has no validity (a declaration, a form): nothing to check.</summary>
    NotApplicable,

    /// <summary>The document is valid until the last day of the event or longer.</summary>
    Valid,

    /// <summary>The validity ends before the last day of the event.</summary>
    Expired,

    /// <summary>The type has a validity but the issue date of the document is not known yet: the organizer fills it in at the review.</summary>
    DateMissing,
}
