using System.Text.Json.Serialization;

namespace Tabormat.Shared.Enums;

/// <summary>Where an inbound message came from (D-100): the IMAP or the POP3 mailbox of the organizer (E5).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<InboundMessageSource>))]
public enum InboundMessageSource
{
    Imap,
    Pop3
}
