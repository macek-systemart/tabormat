using Tabormat.Shared.Enums;

namespace Tabormat.Shared.DTOs;

public class ApplicationEmailLogResponse
{
    public Guid Id { get; set; }

    public string Subject { get; set; } = string.Empty;

    public string BodyPreview { get; set; } = string.Empty;

    /// <summary>
    /// The plain text the parent got, without codes and links that open something by themselves. Null when it is not kept (<see cref="IsBodyStored"/>), and for the admin when the e-mail is an answer
    /// from the mailbox (the mail of the organizer is his alone).
    /// </summary>
    public string? BodyText { get; set; }

    /// <summary>False for an e-mail sent before the version 1.1.0, whose text was not kept, and for an answer to a message deleted from the mailbox.</summary>
    public bool IsBodyStored { get; set; }

    /// <summary>The names of the attachments; empty for an e-mail sent before the version 1.1.0, whose attachments are not known. The files are not kept.</summary>
    public List<string> AttachmentNames { get; set; } = [];

    /// <summary>The conversation the e-mail is in (<c>GET applications/{applicationId}/mail-threads/{threadId}</c>).</summary>
    public Guid ThreadId { get; set; }

    public ApplicationEmailType EmailType { get; set; }

    public ParentMailTarget MailTarget { get; set; }

    public DateTime SentAt { get; set; }

    public string? SentByUserName { get; set; }

    public string? TemplateCode { get; set; }

    /// <summary>What the e-mail worker reported about the message (D-097); <c>Queued</c> can stay for good, <c>Unknown</c> is a row from before the reports.</summary>
    public EmailDeliveryStatus DeliveryStatus { get; set; }
}
