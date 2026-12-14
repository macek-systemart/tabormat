using System.Text.Json.Serialization;

namespace Tabormat.Shared.Enums;

/// <summary>Where a file of the "Další soubory" of an application (<c>ApplicationFile</c>) came from (D-098).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ApplicationFileSource>))]
public enum ApplicationFileSource
{
    /// <summary>The organizer saved an attachment of an e-mail of the mailbox.</summary>
    InboundEmail,

    /// <summary>The organizer added it directly in the detail of the application (B-291, D-103).</summary>
    Organizer,

    /// <summary>The parent added it to his own submitted application (B-290, D-103); the parent deletes only these.</summary>
    Parent
}
