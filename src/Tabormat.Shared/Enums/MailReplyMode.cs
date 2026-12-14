using System.Text.Json.Serialization;

namespace Tabormat.Shared.Enums;

/// <summary>Where the replies of parents to e-mails of an organizer go (D-097): to the contact e-mail of the organizer or to the sender address of the organizer's own SMTP server (their own mailbox).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<MailReplyMode>))]
public enum MailReplyMode
{
    ContactEmail,
    OwnMailbox
}
