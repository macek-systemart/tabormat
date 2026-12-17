using Tabormat.Shared.Enums;

namespace Tabormat.Shared.DTOs;

/// <summary>One conversation: the e-mails that answer one another, received and sent. Only the headers of the messages put it together, never the subject.</summary>
public class MailThreadSummaryResponse
{
    /// <summary>The identifier of the thread; it stays the same when messages are added to it.</summary>
    public Guid Id { get; set; }

    /// <summary>The subject of the first message.</summary>
    public string Subject { get; set; } = string.Empty;

    /// <summary>Who the conversation is with: the sender of the newest received message, otherwise whom the newest sent one went to.</summary>
    public string CounterpartyAddress { get; set; } = string.Empty;

    /// <summary>The name the sender wrote; empty when there is none.</summary>
    public string CounterpartyName { get; set; } = string.Empty;

    /// <summary>All messages of the thread, received and sent; an answer is one message although the history of the application has it too.</summary>
    public int MessageCount { get; set; }

    /// <summary>Received messages not read yet. In the archive those archived, everywhere else those not archived.</summary>
    public int UnreadCount { get; set; }

    /// <summary>Received messages assigned neither to an application nor to a camp.</summary>
    public int UnassignedCount { get; set; }

    /// <summary>Every received message of the thread is in the archive (false for a thread without any).</summary>
    public bool IsArchived { get; set; }

    /// <summary>The newest received message is an automatic one (a bounce, an auto-reply, bulk mail); false for a thread without any.</summary>
    public bool IsAutomatic { get; set; }

    public DateTime LastMessageAt { get; set; }

    public MailDirection LastMessageDirection { get; set; }

    /// <summary>The start of the text of the last message (about 140 characters). Plain text: show it as text, never as HTML. Empty when there is nothing to show.</summary>
    public string LastMessagePreview { get; set; } = string.Empty;

    /// <summary>Some message has an attachment that is not an inline image.</summary>
    public bool HasAttachments { get; set; }

    /// <summary>The check of the sender of the newest received message; null for a thread without any.</summary>
    public SenderVerificationStatus? SenderVerification { get; set; }

    /// <summary>The camp and the application of the newest message that has any.</summary>
    public Guid? CampId { get; set; }

    public string? CampName { get; set; }

    public Guid? ApplicationId { get; set; }

    /// <summary>The child of the application as "First Last"; null without an application.</summary>
    public string? ApplicationChildName { get; set; }

    /// <summary>The received messages, the newest first, at most 100: what the actions of the mailbox (read, archive, delete, reply) are called with.</summary>
    public List<Guid> ReceivedMessageIds { get; set; } = [];
}
