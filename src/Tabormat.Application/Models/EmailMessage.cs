using System.Text.Json.Serialization;

namespace Tabormat.Application.Models;

public class EmailMessage
{
    public Guid MessageId { get; set; } = Guid.NewGuid();
    public string TemplateCode { get; set; } = string.Empty;
    public string To { get; set; } = string.Empty;
    public string ToName { get; set; } = string.Empty;
    public string Subject { get; set; } = string.Empty;
    public string Body { get; set; } = string.Empty;
    public string? ReplyTo { get; set; }
    public string? ReplyToName { get; set; }

    /// <summary>Message-Id of the message this one replies to (threading); null for a first message.</summary>
    public string? InReplyTo { get; set; }

    public List<string>? References { get; set; }

    /// <summary>Extra headers; only <c>Auto-Submitted</c> and <c>X-Tabormat-*</c> are sent.</summary>
    public Dictionary<string, string>? Headers { get; set; }

    /// <summary>
    /// The organizer the e-mail is sent for (the e-mails to the parents of the organizer's events, D-097); null = a system e-mail (the registration
    /// code, the reset of a password, a notice to the organizer). The dispatcher takes the organizer's own SMTP server from the mail settings
    /// as they are when the e-mail is sent, not when it is queued: an e-mail that waits or is tried again uses the server as the organizer has set it.
    /// </summary>
    public Guid? OrganizerId { get; set; }

    /// <summary>
    /// The organizer a system e-mail to him is about (<see cref="OrganizerId"/> stays null: it goes by the route of the system e-mails, not through his own
    /// server). It changes nothing about the sending; the demo, which holds several organizations, shows the kept copy to this organizer and to nobody else.
    /// </summary>
    public Guid? NoticeToOrganizerId { get; set; }

    /// <summary>
    /// The own SMTP server of the organizer the e-mail goes through (D-095), set by the dispatcher when it sends; null = the SMTP server of
    /// the instance. Never stored: the outbox keeps no password, not even an encrypted one.
    /// </summary>
    [JsonIgnore]
    public EmailTransport? Transport { get; set; }

    public List<EmailAttachment> Attachments { get; set; } = new();
    public int Priority { get; set; }
    public Guid CorrelationId { get; set; } = Guid.NewGuid();
}
