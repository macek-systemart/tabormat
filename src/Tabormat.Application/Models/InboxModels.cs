using Tabormat.Shared.Enums;

namespace Tabormat.Application.Models;

/// <summary>Which e-mails of a mailbox the list shows (E3, D-098). The archive and the rest of the mailbox are two lists: <see cref="Archived"/> picks one.</summary>
/// <param name="CampId">Only the e-mails assigned to this camp.</param>
/// <param name="ApplicationId">Only the e-mails assigned to this application.</param>
/// <param name="Unassigned">Only the e-mails assigned neither to an application nor to a camp.</param>
/// <param name="UnreadOnly">Only the e-mails not read yet.</param>
/// <param name="Archived">The archive (archived e-mails) instead of the mailbox (the others).</param>
/// <param name="Search">A part of the subject, of the address or of the name of the sender, without regard to case and diacritics.</param>
public sealed record InboxFilter(Guid? CampId, Guid? ApplicationId, bool Unassigned, bool UnreadOnly, bool Archived, string? Search);

/// <summary>One row of the list of the mailbox: what the list shows, read without the bodies.</summary>
public sealed record InboxListRow(
    Guid Id,
    string FromAddress,
    string FromName,
    string Subject,
    string Preview,
    DateTime ReceivedAt,
    DateTime? ReadAt,
    DateTime? ArchivedAt,
    bool IsReplied,
    bool IsAutomatic,
    int AttachmentCount,
    Guid? CampId,
    string? CampName,
    Guid? ApplicationId,
    string? ApplicationChildName,
    InboundAssignmentSource AssignmentSource,
    SenderVerificationStatus SenderVerification,
    Guid ThreadId);

/// <summary>
/// A submitted application of the organizer (its camp is not deleted) as the mailbox offers it: with the addresses the sender of an e-mail is
/// compared to (the account of the parent and the guardians), and the name of the primary guardian, which is how an answer that an assistant sends by itself addresses the family (the display
/// name the sender wrote is the sender's text and is not used for it).
/// </summary>
public sealed record InboxApplicationRow(
    Guid ApplicationId,
    Guid CampId,
    string CampName,
    string ChildName,
    ApplicationStatus Status,
    Guid ParentId,
    string? ParentEmail,
    string? PrimaryGuardianEmail,
    string? SecondaryGuardianEmail,
    string? PrimaryGuardianName = null);

/// <summary>The counts of a mailbox and of its queue for the summary of the admin (<c>OrganizerMailStatusResponse</c>); no content.</summary>
public sealed record InboxStatusCounts(
    int MessageCount,
    int UnassignedCount,
    int UnreadCount,
    int ArchivedCount,
    DateTime? LastReceivedAt,
    int PendingMessageCount,
    int FailedMessageCount);

/// <summary>A file the mailbox hands out (an attachment decoded from the raw message, or the raw message itself).</summary>
public sealed record InboxDownload(byte[] Content, string ContentType, string FileName);
