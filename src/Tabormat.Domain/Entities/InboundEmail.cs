using Tabormat.Shared.Enums;

namespace Tabormat.Domain.Entities;

/// <summary>
/// An e-mail in the mailbox of an organizer: the result of processing an <see cref="InboundMessage"/> (D-088, D-093). The
/// body and the attachments are read from the raw message (<see cref="RawPath"/>) on demand. The organizer owns it; the
/// camp and the application are optional (the e-mail can sit unassigned in the mailbox).
/// </summary>
public class InboundEmail
{
    public Guid Id { get; set; }

    public Guid OrganizerId { get; set; }

    /// <summary>The camp the message was addressed to or assigned to; null when it is not about one camp or the camp is gone.</summary>
    public Guid? CampId { get; set; }

    /// <summary>The application the message is assigned to; null when it is unassigned or the application is gone.</summary>
    public Guid? ApplicationId { get; set; }

    public InboundAssignmentSource AssignmentSource { get; set; }

    public InboundMessageSource Source { get; set; }

    public Guid InboundMessageId { get; set; }

    /// <summary>The <c>Message-ID</c> header; null when there is none (or it is longer than the column). The organizer's e-mails are unique by it.</summary>
    public string? MessageIdHeader { get; set; }

    public string? InReplyTo { get; set; }

    public string References { get; set; } = string.Empty;

    /// <summary>
    /// The thread the message belongs to (<c>MailThreadResolver</c>): the key of the nearest message of the organizer its <c>In-Reply-To</c> and <c>References</c> name,
    /// otherwise one made of the oldest identifier it carries. Set once, when the message is processed. It shows the messages of a conversation together and nothing
    /// more: the application of a message is decided apart (<see cref="ApplicationId"/>). The answers sent to the message (<see cref="Replies"/>) are in its thread.
    /// </summary>
    public Guid ThreadKey { get; set; }

    public string FromAddress { get; set; } = string.Empty;

    public string FromName { get; set; } = string.Empty;

    public string To { get; set; } = string.Empty;

    public string Cc { get; set; } = string.Empty;

    public string? ReplyTo { get; set; }

    public string Subject { get; set; } = string.Empty;

    /// <summary>
    /// The start of the text body for the list (B-280, D-103): about 140 characters without the quoted lines and the signature, white space collapsed.
    /// Made when the message is processed, so the list never reads the bodies. Plain text, never HTML.
    /// </summary>
    public string Preview { get; set; } = string.Empty;

    public string TextBody { get; set; } = string.Empty;

    public string HtmlBody { get; set; } = string.Empty;

    /// <summary>The <c>Date</c> header, as the sender wrote it; null when it is missing or unreadable.</summary>
    public DateTime? SentDate { get; set; }

    public DateTime ReceivedAt { get; set; }

    public DateTime? ReadAt { get; set; }

    public DateTime? ArchivedAt { get; set; }

    public bool IsSpam { get; set; }

    /// <summary>An automatic message (<c>Auto-Submitted</c>, <c>Precedence: bulk</c>): it never triggers a notification.</summary>
    public bool IsAutomatic { get; set; }

    /// <summary>Path of the raw message in the file storage; the same file as <see cref="InboundMessage.RawPath"/>.</summary>
    public string RawPath { get; set; } = string.Empty;

    public long Size { get; set; }

    /// <summary>SHA-256 of the raw message as 64 lower-case hex characters; tells the same message apart when it has no <c>Message-ID</c>.</summary>
    public string RawSha256 { get; set; } = string.Empty;

    /// <summary>Summary of the check of the sender (SPF, DKIM, DMARC); the details are in <see cref="SenderVerificationDetail"/>.</summary>
    public SenderVerificationStatus SenderVerification { get; set; } = SenderVerificationStatus.Unknown;

    /// <summary>JSON (jsonb) with the results of the single checks (the result of each check, the domain it concerned); null while <see cref="SenderVerification"/> is <see cref="SenderVerificationStatus.Unknown"/>.</summary>
    public string? SenderVerificationDetail { get; set; }

    public Organizer Organizer { get; set; } = null!;

    public Camp? Camp { get; set; }

    public Application? Application { get; set; }

    public InboundMessage InboundMessage { get; set; } = null!;

    public List<InboundEmailAttachment> Attachments { get; set; } = [];

    /// <summary>The answers the organizer sent to this e-mail (B-282); deleted with it.</summary>
    public List<InboundEmailReply> Replies { get; set; } = [];

    /// <summary>The reply an AI assistant wrote and the organizer has not sent yet (D-120); at most one, deleted with the e-mail.</summary>
    public InboxReplyDraft? ReplyDraft { get; set; }
}
