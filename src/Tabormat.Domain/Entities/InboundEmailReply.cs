using Tabormat.Shared.Enums;

namespace Tabormat.Domain.Entities;

/// <summary>
/// An answer the organizer sent to an e-mail of his mailbox (B-282, D-103): kept with the e-mail so the mailbox shows what was answered. It holds what
/// the organizer wrote and to whom it went, never the attached files (their names and sizes only). It lives and dies with the e-mail: the delete of
/// the e-mail (also a delete as spam) takes it along (cascade).
/// </summary>
public class InboundEmailReply
{
    public Guid Id { get; set; }

    public Guid InboundEmailId { get; set; }

    public DateTime SentAt { get; set; }

    /// <summary>The address the answer went to (<c>Reply-To</c> of the e-mail answered, otherwise its sender).</summary>
    public string Recipient { get; set; } = string.Empty;

    public string Subject { get; set; } = string.Empty;

    /// <summary>The text of the answer as the organizer wrote it (plain text, trimmed).</summary>
    public string Body { get; set; } = string.Empty;

    /// <summary>The organizer's account that sent it; null when that account is gone.</summary>
    public Guid? SentByUserId { get; set; }

    /// <summary>The identifier the e-mail left with (the <c>Message-Id</c> is made of it); the delivery reports of the e-mail worker name it (D-097).</summary>
    public Guid EmailMessageId { get; set; }

    /// <summary>What the e-mail worker reported (D-097). A new answer starts <see cref="EmailDeliveryStatus.Queued"/>; the report is best effort, so it can stay so.</summary>
    public EmailDeliveryStatus DeliveryStatus { get; set; } = EmailDeliveryStatus.Queued;

    public InboundEmail InboundEmail { get; set; } = null!;

    public User? SentByUser { get; set; }

    public List<InboundEmailReplyAttachment> Attachments { get; set; } = [];
}

/// <summary>The name and the size of a file attached to an answer (B-282); the file itself is not kept.</summary>
public class InboundEmailReplyAttachment
{
    public Guid Id { get; set; }

    public Guid InboundEmailReplyId { get; set; }

    public string FileName { get; set; } = string.Empty;

    public long Size { get; set; }

    public InboundEmailReply Reply { get; set; } = null!;
}
