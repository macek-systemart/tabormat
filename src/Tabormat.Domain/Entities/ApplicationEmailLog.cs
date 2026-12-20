using Tabormat.Shared.Enums;

namespace Tabormat.Domain.Entities;

public class ApplicationEmailLog
{
    /// <summary>The separator of <see cref="AttachmentNames"/> (a name is one line).</summary>
    public const char AttachmentNameSeparator = '\n';

    public Guid Id { get; set; }

    public Guid ApplicationId { get; set; }

    public string Subject { get; set; } = string.Empty;

    public string BodyPreview { get; set; } = string.Empty;

    /// <summary>
    /// The plain text the parent got (never a code, a password or a link with a token, <c>SentEmailLog</c>). Null when there is none to show: the e-mail was sent
    /// before the text was kept (1.1.0), or it answered a message the organizer has since deleted from the mailbox.
    /// </summary>
    public string? BodyText { get; set; }

    /// <summary>The names of the attachments separated by <see cref="AttachmentNameSeparator"/> (never the files), empty without any; null for an e-mail from before 1.1.0.</summary>
    public string? AttachmentNames { get; set; }

    public ApplicationEmailType EmailType { get; set; }

    public ParentMailTarget MailTarget { get; set; }

    public string? ContactFingerprint { get; set; }

    public DateTime SentAt { get; set; }

    public Guid? SentByUserId { get; set; }

    public string? TemplateCode { get; set; }

    /// <summary>
    /// <c>EmailMessage.MessageId</c> of the queued message (its Message-Id header is derived from it, D-090). An e-mail
    /// to a parent covering several applications (bulk) is one message, so its rows share the id; null for older rows.
    /// </summary>
    public Guid? EmailMessageId { get; set; }

    /// <summary>
    /// The thread the e-mail belongs to, the same value as <see cref="InboundEmail.ThreadKey"/>: its own <see cref="EmailMessageId"/> when it started the thread, the
    /// thread of the message it answers when it was sent from the mailbox. Only within the organizer, and only to show the messages together.
    /// </summary>
    public Guid ThreadKey { get; set; }

    /// <summary>
    /// What the e-mail worker reported about the message (D-097). A new row starts <see cref="EmailDeliveryStatus.Queued"/>; the reports are best
    /// effort, so it can stay so; rows from before the reports are <see cref="EmailDeliveryStatus.Unknown"/> (the database default, the first member of the enum).
    /// </summary>
    public EmailDeliveryStatus DeliveryStatus { get; set; } = EmailDeliveryStatus.Queued;

    /// <summary>The id the SMTP server answered with (Amazon SES replaces our Message-ID with it, D-089); replies name it in In-Reply-To. Null when the server gave none.</summary>
    public string? ProviderMessageId { get; set; }

    // Navigation properties
    public Application Application { get; set; } = null!;

    public User? SentByUser { get; set; }
}
