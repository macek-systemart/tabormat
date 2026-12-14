namespace Tabormat.Domain.Entities;

/// <summary>
/// A reply to a message of the mailbox that an AI assistant wrote and the organizer has not sent yet (D-108, D-120): <c>reply_to_inbox_message</c> in its default
/// mode saves one instead of sending. The mailbox shows it under the message as "Koncept od AI asistenta" with the buttons to send it (through the ordinary reply, with the
/// signature) or to discard it. The text is whatever the assistant wrote, possibly after reading a hostile message, so it is the organizer's to read before it leaves.
/// A message has at most one draft: a new one replaces the old.
/// </summary>
public class InboxReplyDraft
{
    public const int BodyMaxLength = 10000;

    public Guid Id { get; set; }

    public Guid InboundEmailId { get; set; }

    public InboundEmail InboundEmail { get; set; } = null!;

    /// <summary>The user the connection acts for (the organizer).</summary>
    public Guid CreatedByUserId { get; set; }

    public User CreatedByUser { get; set; } = null!;

    /// <summary>The name of the connected application that wrote the draft (<see cref="OAuthClient.NameMaxLength"/> characters at most).</summary>
    public string ClientName { get; set; } = string.Empty;

    public string Body { get; set; } = string.Empty;

    public DateTime CreatedAt { get; set; }

    public DateTime UpdatedAt { get; set; }
}
