using Tabormat.Shared.Enums;

namespace Tabormat.Shared.DTOs;

/// <summary>One e-mail in the list of the mailbox of an organizer (D-098), newest first.</summary>
public class InboxListItemResponse
{
    public Guid Id { get; set; }

    /// <summary>The conversation the e-mail is in (<c>GET inbox/threads/{threadId}</c>).</summary>
    public Guid ThreadId { get; set; }

    public string FromAddress { get; set; } = string.Empty;

    public string FromName { get; set; } = string.Empty;

    public string Subject { get; set; } = string.Empty;

    /// <summary>
    /// The start of the text of the e-mail (about 140 characters, without quoted lines and the signature, white space collapsed), made when the e-mail
    /// was processed. Plain text: show it as text, never as HTML. Empty when there is nothing to show.
    /// </summary>
    public string Preview { get; set; } = string.Empty;

    public DateTime ReceivedAt { get; set; }

    public bool IsRead { get; set; }

    public bool IsArchived { get; set; }

    /// <summary>The organizer answered the e-mail from the mailbox (an answer that is not known to have failed is stored with it).</summary>
    public bool IsReplied { get; set; }

    /// <summary>An automatic message (a bounce, an auto-reply, bulk mail): it is not answered.</summary>
    public bool IsAutomatic { get; set; }

    /// <summary>Attachments that are not inline images of the body.</summary>
    public int AttachmentCount { get; set; }

    public Guid? CampId { get; set; }

    public string? CampName { get; set; }

    public Guid? ApplicationId { get; set; }

    /// <summary>The child of the assigned application as "First Last"; null without an application.</summary>
    public string? ApplicationChildName { get; set; }

    public InboundAssignmentSource AssignmentSource { get; set; }

    public SenderVerificationStatus SenderVerification { get; set; }
}
