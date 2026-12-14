using Tabormat.Shared.Enums;

namespace Tabormat.Shared.DTOs;

/// <summary>An answer the organizer sent to an e-mail of his mailbox, shown under that e-mail (B-282, D-103).</summary>
public class InboxSentReplyResponse
{
    public Guid Id { get; set; }

    public DateTime SentAt { get; set; }

    /// <summary>The address the answer went to.</summary>
    public string Recipient { get; set; } = string.Empty;

    public string Subject { get; set; } = string.Empty;

    /// <summary>The text the organizer wrote. Plain text.</summary>
    public string Body { get; set; } = string.Empty;

    /// <summary>The files that went with the answer: their names and sizes only (the files are not kept).</summary>
    public List<InboxSentReplyAttachmentResponse> Attachments { get; set; } = [];

    /// <summary>What the e-mail worker reported (D-097); a report is best effort, so <c>Queued</c> can stay for good.</summary>
    public EmailDeliveryStatus DeliveryStatus { get; set; }
}

public class InboxSentReplyAttachmentResponse
{
    public string FileName { get; set; } = string.Empty;

    public long Size { get; set; }
}
