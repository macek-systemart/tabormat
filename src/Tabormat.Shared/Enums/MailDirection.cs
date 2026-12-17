using System.Text.Json.Serialization;

namespace Tabormat.Shared.Enums;

/// <summary>Which way a message of a mail thread went.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<MailDirection>))]
public enum MailDirection
{
    /// <summary>It came to the mailbox of the organizer.</summary>
    Received,

    /// <summary>The organizer or the platform in his name sent it.</summary>
    Sent
}
