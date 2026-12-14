using System.Text.Json.Serialization;

namespace Tabormat.Shared.Enums;

/// <summary>The protocol an organizer's own mailbox is downloaded with (E5, D-100). The download only reads: IMAP in a read-only folder, POP3 without ever deleting.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<MailboxProtocol>))]
public enum MailboxProtocol
{
    Imap,
    Pop3
}
