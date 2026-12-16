namespace Tabormat.Domain.Entities;

/// <summary>
/// An e-mail the public demo (<c>Demo:Enabled</c>) caught instead of sending it: the demo never opens a connection to a mail server, so the outbox hands its
/// messages to the demo sender, which keeps this copy for the page „Odeslaná pošta (ukázka)“. An organizer reads the copies of his organization
/// (<see cref="OrganizerId"/>), any other account only the copies sent to its own address (<see cref="RecipientsNormalized"/>). The attachments are not kept, only their names. Outside a demo the table
/// stays empty; on a demo the nightly reset drops it with everything else, so there is no retention of its own.
/// </summary>
public class DemoEmail
{
    public const int RecipientsMaxLength = 2000;

    public const int SubjectMaxLength = 500;

    public const int AttachmentNamesMaxLength = 2000;

    /// <summary>The separator of <see cref="AttachmentNames"/> (a name never holds a line break, the sender takes them out).</summary>
    public const char AttachmentNameSeparator = '\n';

    public Guid Id { get; set; }

    /// <summary>The id of the e-mail (<c>EmailMessage.MessageId</c>), the one the history of an application and the outbox know it by.</summary>
    public Guid MessageId { get; set; }

    /// <summary>The organizer the e-mail was sent for, or the one a notice was sent to; null for a system e-mail of nobody's organization (an account e-mail).</summary>
    public Guid? OrganizerId { get; set; }

    /// <summary>Who the e-mail was for as the page shows it: <c>Jméno &lt;adresa&gt;</c>, or the address alone.</summary>
    public string Recipients { get; set; } = string.Empty;

    /// <summary>The addresses of the recipients in lower case between semicolons (<c>;a@x;b@y;</c>), so that one address is found whole and never as a part of another.</summary>
    public string RecipientsNormalized { get; set; } = string.Empty;

    public string Subject { get; set; } = string.Empty;

    /// <summary>The HTML of the e-mail as it would have been sent; it is sanitized when it is read, never shown as stored.</summary>
    public string HtmlBody { get; set; } = string.Empty;

    /// <summary>The text part as the sender would have built it from the HTML.</summary>
    public string? TextBody { get; set; }

    /// <summary>The names of the attachments separated by <see cref="AttachmentNameSeparator"/>; null when the e-mail had none.</summary>
    public string? AttachmentNames { get; set; }

    public DateTime CreatedAt { get; set; }
}
