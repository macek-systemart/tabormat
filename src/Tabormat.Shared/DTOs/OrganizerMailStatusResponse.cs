using Tabormat.Shared.Enums;

namespace Tabormat.Shared.DTOs;

/// <summary>
/// The summary of the mailbox and of the sending of an organizer (D-098): counts and the state of the receiving and the sending, and nothing of the
/// content: no subject, no address, no name of an attachment. The organizer sees it on the page of the mail settings.
/// </summary>
public class OrganizerMailStatusResponse
{
    public int MessageCount { get; set; }

    /// <summary>E-mails assigned neither to an application nor to a camp.</summary>
    public int UnassignedCount { get; set; }

    public int UnreadCount { get; set; }

    public int ArchivedCount { get; set; }

    /// <summary>When the last message came (processed or not); null when none ever did.</summary>
    public DateTime? LastReceivedAt { get; set; }

    /// <summary>Received messages that wait for the processing (or are being processed).</summary>
    public int PendingMessageCount { get; set; }

    /// <summary>Received messages the processing gave up on (they never reach the mailbox): a failure of the platform to look into.</summary>
    public int FailedMessageCount { get; set; }

    /// <summary>The organizer's own SMTP server is really used (saved, verified, key present).</summary>
    public bool OwnSmtpActive { get; set; }

    public DateTime? OwnSmtpLastFailureAt { get; set; }

    /// <summary>The category of the last failure of the own server (<c>EmailEventCategories</c>), never a text of the server.</summary>
    public string? OwnSmtpLastFailureCategory { get; set; }

    /// <summary>E-mails to parents the sending gave up on in the last 30 days.</summary>
    public int FailedDeliveryCount { get; set; }

    /// <summary>The organizer is notified about new mail (the contact e-mail).</summary>
    public bool NotifyOnNewMail { get; set; }

    /// <summary>How the download of the organizer's own mailbox stands (B-296, D-103): the state only, never where it downloads from or with which account.</summary>
    public MailboxDownloadState MailboxState { get; set; }

    /// <summary>IMAP or POP3; null when no mailbox is saved. Not the server, the user or the folder: the admin does not see where the organizer's mail lives.</summary>
    public MailboxProtocol? MailboxProtocol { get; set; }

    /// <summary>The category of the last failure (<c>MailboxFailureCategories</c>) while the download fails or was switched off for it, never a text of the server.</summary>
    public string? MailboxLastFailureCategory { get; set; }

    /// <summary>When the download last succeeded; null when it never did.</summary>
    public DateTime? MailboxLastSuccessAt { get; set; }
}
