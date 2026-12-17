using Tabormat.Shared.Enums;

namespace Tabormat.Shared.DTOs;

/// <summary>
/// One e-mail of the mailbox of an organizer with everything the page shows (D-098). The HTML body is never the sender's: it is what
/// <c>EmailHtml.SanitizeInbound</c> leaves of it (no images, no scripts, no forms, limited styles, links that open in a new tab), and is meant
/// for an <c>iframe sandbox</c>; the text body is shown by default.
/// </summary>
public class InboxMessageDetailResponse
{
    public Guid Id { get; set; }

    /// <summary>The conversation the e-mail is in (<c>GET inbox/threads/{threadId}</c>).</summary>
    public Guid ThreadId { get; set; }

    public string FromAddress { get; set; } = string.Empty;

    public string FromName { get; set; } = string.Empty;

    public string To { get; set; } = string.Empty;

    public string Cc { get; set; } = string.Empty;

    /// <summary>The address a reply from the application goes to: the first valid address of <c>Reply-To</c>, otherwise the sender; null when there is none.</summary>
    public string? ReplyAddress { get; set; }

    public string Subject { get; set; } = string.Empty;

    public DateTime ReceivedAt { get; set; }

    /// <summary>The <c>Date</c> the sender wrote; null when it is missing or unreadable.</summary>
    public DateTime? SentDate { get; set; }

    public bool IsRead { get; set; }

    public bool IsArchived { get; set; }

    public bool IsAutomatic { get; set; }

    /// <summary>False for an automatic message (and one without a usable address): the reply endpoint refuses it.</summary>
    public bool CanReply { get; set; }

    public string TextBody { get; set; } = string.Empty;

    /// <summary>
    /// Sanitized HTML of the body for the sandboxed frame; null when the message has no HTML body. Sensitive as a whole: a tag or an entity may split a birth number, which only the text of it shows, so a key
    /// without the sensitive data reads <see cref="TextBody"/> (for a message that has only HTML, the text of the HTML).
    /// </summary>
    [SensitiveData]
    public string? SafeHtml { get; set; }

    public List<InboxAttachmentResponse> Attachments { get; set; } = [];

    /// <summary>The answers the organizer sent to this e-mail from the mailbox (B-282), the oldest first; empty when he sent none.</summary>
    public List<InboxSentReplyResponse> Replies { get; set; } = [];

    public SenderVerificationStatus SenderVerification { get; set; }

    /// <summary>The Czech sentence of the check of the sender ("Odesílatel nebyl ověřen: …"); null when there is none.</summary>
    public string? SenderVerificationReason { get; set; }

    /// <summary>The message has the <c>Message-ID</c> of another message of the mailbox (a forgery or a copy): the page warns about it.</summary>
    public bool HasMessageIdConflict { get; set; }

    public InboundAssignmentSource AssignmentSource { get; set; }

    public Guid? CampId { get; set; }

    public string? CampName { get; set; }

    public Guid? ApplicationId { get; set; }

    public string? ApplicationChildName { get; set; }

    /// <summary>
    /// Applications of the organizer whose parent or guardian has the e-mail address of the sender (a suggestion only: the sender can be
    /// forged); the application the message is assigned to comes first. Drafts and deleted camps are never suggested.
    /// </summary>
    public List<InboxApplicationCandidateResponse> Suggestions { get; set; } = [];

    /// <summary>The reply an AI assistant wrote and the organizer has not sent yet (D-120), null when there is none.</summary>
    public InboxReplyDraftResponse? AiReplyDraft { get; set; }
}
