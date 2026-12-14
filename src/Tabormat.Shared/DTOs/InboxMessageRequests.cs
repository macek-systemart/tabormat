using System.ComponentModel.DataAnnotations;
using Tabormat.Shared.Enums;

namespace Tabormat.Shared.DTOs;

/// <summary>The number of unread e-mails of the mailbox (not archived): the badge of the menu.</summary>
public class InboxUnreadCountResponse
{
    public int UnreadCount { get; set; }
}

/// <summary>
/// What <c>PATCH</c> changes on an e-mail; a missing member stays as it is. <see cref="IsSpam"/> <c>true</c> deletes the e-mail at once, as
/// Delete does (D-098): the platform keeps no spam; <c>false</c> is refused.
/// </summary>
public class UpdateInboxMessageRequest
{
    public bool? IsRead { get; set; }

    public bool? IsArchived { get; set; }

    public bool? IsSpam { get; set; }
}

/// <summary>The state of an e-mail after <c>PATCH</c>; <see cref="Deleted"/> when it was marked as spam (nothing else of it is true then).</summary>
public class InboxMessageStateResponse
{
    public Guid Id { get; set; }

    public bool IsRead { get; set; }

    public bool IsArchived { get; set; }

    public bool Deleted { get; set; }
}

/// <summary>
/// One action over several e-mails of the mailbox (B-283, D-103). Only the e-mails of this organizer are touched: an identifier that is not one of his
/// (another organizer's, one already deleted, one that never existed) is skipped without a word, so a selection that went stale in another tab still
/// works and nothing tells whether an identifier of someone else exists.
/// </summary>
public class InboxBulkRequest
{
    /// <summary>The most identifiers one request takes (the biggest page of the list).</summary>
    public const int MaxIds = 100;

    [Required]
    [MinLength(1)]
    [MaxLength(MaxIds)]
    public List<Guid> Ids { get; set; } = [];

    /// <summary>
    /// What to do. <c>Delete</c> and <c>Spam</c> delete at once with the attachments and the raw files, like the single actions (D-098), and cannot be taken back.
    /// </summary>
    [Required]
    public InboxBulkAction? Action { get; set; }
}

/// <summary>
/// "Mark all as read" (B-283): marks every unread e-mail that the list would show with the same filters (so the camp, the unassigned and the archive view
/// are kept; the filter of unread is implied). Not limited to the page the organizer sees.
/// </summary>
public class InboxMarkAllReadRequest
{
    public Guid? CampId { get; set; }

    public Guid? ApplicationId { get; set; }

    /// <summary>Only the e-mails assigned neither to an application nor to a camp.</summary>
    public bool Unassigned { get; set; }

    /// <summary>The archive instead of the rest of the mailbox, as in the list.</summary>
    public bool Archived { get; set; }

    /// <summary>A part of the subject, the address or the name of the sender, without regard to case and diacritics, as in the list.</summary>
    public string? Search { get; set; }
}

/// <summary>What a bulk request did: how many e-mails it touched (skipped identifiers are not counted).</summary>
public class InboxBulkResponse
{
    /// <summary>
    /// For <see cref="InboxBulkRequest"/> the e-mails of the organizer named by the identifiers (the action is applied whether or not it changed
    /// anything on them); for <see cref="InboxMarkAllReadRequest"/> the e-mails that were unread and now are read.
    /// </summary>
    public int Affected { get; set; }
}

/// <summary>
/// The assignment of an e-mail: an application (its camp follows), only a camp, or nothing (both null: the e-mail is unassigned). An
/// application must belong to the organizer, be submitted, and belong to <see cref="CampId"/> when that is given too.
/// </summary>
public class AssignInboxMessageRequest
{
    public Guid? ApplicationId { get; set; }

    public Guid? CampId { get; set; }
}

/// <summary>Saves an attachment as the file of a required document of an application, in the name of the parent (D-098).</summary>
public class SaveInboxAttachmentAsDocumentRequest
{
    [Required]
    public Guid ApplicationId { get; set; }

    [Required]
    public Guid RequiredDocumentId { get; set; }

    /// <summary>Approve the document at once (the parent gets the e-mail about it). Refused (400, nothing is saved) when the sender is neither the parent nor a guardian of the application, or when the verification of the sender failed.</summary>
    public bool Approve { get; set; }

    /// <summary>
    /// The date the document was issued (D-138), as the organizer reads it from the document. May stay empty when the type of the document does not ask for a date, or when the organizer fills it in at
    /// the review; a document that is approved at once needs it when the type asks for it. Entered by the organizer in the app only (the assistant has no such argument).
    /// </summary>
    public DateTime? IssuedOn { get; set; }
}

public class SaveInboxAttachmentAsDocumentResponse
{
    public Guid DocumentId { get; set; }

    public Guid ApplicationId { get; set; }

    public ApplicationDocumentStatus Status { get; set; }

    /// <summary>The sender of the e-mail is the parent or a guardian of the application.</summary>
    public bool SenderMatchesApplication { get; set; }

    /// <summary>Czech warning when the sender is not the parent or a guardian of the application (the document was saved and waits for the review); otherwise null.</summary>
    public string? Warning { get; set; }
}

/// <summary>Saves an attachment to the "Další soubory" of an application (D-098).</summary>
public class SaveInboxAttachmentAsFileRequest
{
    [Required]
    public Guid ApplicationId { get; set; }

    [StringLength(500)]
    public string? Note { get; set; }
}

/// <summary>A reply to an e-mail of the mailbox (multipart form: the text and optional attachments within the limits of the bulk e-mail).</summary>
public class InboxReplyRequest
{
    [Required]
    [StringLength(10000, MinimumLength = 1)]
    public string Body { get; set; } = string.Empty;
}

public class InboxReplyResponse
{
    /// <summary>The <c>Message-Id</c> the e-mail leaves with (<c>{id}@domain</c>); a reply of the recipient points to it.</summary>
    public Guid MessageId { get; set; }

    /// <summary>The address the reply went to (<see cref="InboxMessageDetailResponse.ReplyAddress"/> of the message).</summary>
    public string Recipient { get; set; } = string.Empty;

    /// <summary>
    /// The reply went to the history of e-mails of the assigned application (so the reply of the parent is recognised). False when the message is
    /// not assigned to an application, or when the recipient is neither the parent nor a guardian of it: such an address gets no token of the
    /// application and its replies are not tied to the application.
    /// </summary>
    public bool LoggedToApplication { get; set; }
}
