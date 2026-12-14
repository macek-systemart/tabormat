using Tabormat.Application.Models;
using Tabormat.Domain.Entities;
using Tabormat.Shared.DTOs;

namespace Tabormat.Application.Interfaces;

/// <summary>
/// The mailbox of an organizer (E3, D-098): the owner reads, sorts, assigns and deletes the e-mails of his mailbox. <b>Nobody else gets in, the
/// admin neither</b> (<c>ResourceAccess.ForOrganizerMailbox</c>): every method answers 403 to him, with a message of its own. An e-mail or an
/// organizer that is not the caller's is 404 or 403 as everywhere (a foreign e-mail is not found).
/// </summary>
public interface IInboxService
{
    /// <summary>The e-mails of the mailbox, newest first.</summary>
    Task<(PaginatedResponse<InboxListItemResponse>? Response, string? Error, int StatusCode)> ListAsync(
        Guid organizerId, Guid userId, bool isAdmin, InboxFilter filter, int page, int pageSize, CancellationToken cancellationToken = default);

    /// <summary>The e-mails not read and not archived: of the whole mailbox, or with <paramref name="campId"/> of the e-mails assigned to that camp (B-284).</summary>
    Task<(InboxUnreadCountResponse? Response, string? Error, int StatusCode)> GetUnreadCountAsync(
        Guid organizerId, Guid userId, bool isAdmin, Guid? campId = null, CancellationToken cancellationToken = default);

    /// <summary>One e-mail with the sanitized HTML, the attachments and the suggestions of applications by the sender. It does not mark the e-mail as read.</summary>
    Task<(InboxMessageDetailResponse? Response, string? Error, int StatusCode)> GetAsync(
        Guid organizerId, Guid userId, bool isAdmin, Guid emailId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Read, archive, spam. Spam deletes the e-mail at once (the platform keeps none, D-098); "not spam" is 400.
    /// </summary>
    Task<(InboxMessageStateResponse? Response, string? Error, int StatusCode)> UpdateAsync(
        Guid organizerId, Guid userId, bool isAdmin, Guid emailId, UpdateInboxMessageRequest request, CancellationToken cancellationToken = default);

    /// <summary>
    /// Assigns the e-mail to an application (its camp follows), to a camp only, or to nothing. The application must be a submitted one of this
    /// organizer; 404 for any other, 400 when it is not of the given camp.
    /// </summary>
    Task<(InboxMessageDetailResponse? Response, string? Error, int StatusCode)> AssignAsync(
        Guid organizerId, Guid userId, bool isAdmin, Guid emailId, AssignInboxMessageRequest request, CancellationToken cancellationToken = default);

    /// <summary>
    /// The applications the picker of the assignment offers for the e-mail: without <paramref name="search"/> those of the sender (and the one
    /// the e-mail is assigned to), with it those that match the search; at most 20.
    /// </summary>
    Task<(List<InboxApplicationCandidateResponse>? Response, string? Error, int StatusCode)> FindApplicationCandidatesAsync(
        Guid organizerId, Guid userId, bool isAdmin, Guid emailId, string? search, CancellationToken cancellationToken = default);

    /// <summary>
    /// The suggestions for many senders in one query, for the triage of the mailbox in the tools of the AI assistant (D-113), which would ask once per e-mail: for
    /// each of <paramref name="senderAddresses"/> the submitted applications it is the parent or a guardian of (what <see cref="FindApplicationCandidatesAsync"/> offers
    /// an e-mail without a search), the newest first, at most <paramref name="perSender"/> of them; the key is the address as given, compared without regard to case,
    /// and an address that is nobody's has an empty list.
    /// </summary>
    Task<(Dictionary<string, List<InboxApplicationCandidateResponse>>? Response, string? Error, int StatusCode)> FindApplicationCandidatesBySendersAsync(
        Guid organizerId, Guid userId, bool isAdmin, IReadOnlyCollection<string> senderAddresses, int perSender, CancellationToken cancellationToken = default);

    /// <summary>
    /// The submitted applications of the organizer that match a text (the child, a guardian, the parent; case and diacritics ignored), the newest first, at
    /// most <paramref name="limit"/> (and never more than 20), of the event <paramref name="campId"/> when it is given (applied before the cut): for the tools of the AI
    /// assistant that look for an application without an e-mail to start from (D-113). The text is required; the admin is refused like everywhere else here, because
    /// the lookup is a part of the organizer's mailbox rules.
    /// </summary>
    Task<(List<InboxApplicationCandidateResponse>? Response, string? Error, int StatusCode)> SearchApplicationsAsync(
        Guid organizerId, Guid userId, bool isAdmin, string search, Guid? campId, int limit, CancellationToken cancellationToken = default);

    /// <summary>
    /// What the sender wrote in each of the e-mails, for the classifier of the triage (D-113): the start of the text body without the quoted lines and the signature
    /// (what the preview of the list leaves out in the same way), white space collapsed, at most <paramref name="length"/> characters; the key is the id of the e-mail.
    /// An e-mail without a text body (an HTML-only one) has an empty text; an e-mail that is not the organizer's is not in the answer. One query for all of them.
    /// </summary>
    Task<(Dictionary<Guid, string>? Response, string? Error, int StatusCode)> GetOwnTextsAsync(
        Guid organizerId, Guid userId, bool isAdmin, IReadOnlyCollection<Guid> emailIds, int length, CancellationToken cancellationToken = default);

    /// <summary>An attachment decoded from the raw message; the controller sends it as a download, never inline.</summary>
    Task<(InboxDownload? Download, string? Error, int StatusCode)> GetAttachmentAsync(
        Guid organizerId, Guid userId, bool isAdmin, Guid emailId, Guid attachmentId, CancellationToken cancellationToken = default);

    /// <summary>The raw message as a <c>.eml</c> file ("show the source").</summary>
    Task<(InboxDownload? Download, string? Error, int StatusCode)> GetSourceAsync(
        Guid organizerId, Guid userId, bool isAdmin, Guid emailId, CancellationToken cancellationToken = default);

    /// <summary>Deletes the e-mail with its attachments, its queue row and its raw file (unless another row points to it).</summary>
    Task<(string? Error, int StatusCode)> DeleteAsync(
        Guid organizerId, Guid userId, bool isAdmin, Guid emailId, CancellationToken cancellationToken = default);

    /// <summary>
    /// One action over the named e-mails (B-283): the single actions of read, unread, archive, unarchive, delete and spam (delete and spam delete at once,
    /// with the raw files). An identifier that is not an e-mail of this organizer is skipped, not refused; the answer counts the e-mails touched.
    /// </summary>
    Task<(InboxBulkResponse? Response, string? Error, int StatusCode)> BulkAsync(
        Guid organizerId, Guid userId, bool isAdmin, InboxBulkRequest request, CancellationToken cancellationToken = default);

    /// <summary>Marks every unread e-mail the list would show with the same filters as read (B-283); the answer counts the e-mails marked.</summary>
    Task<(InboxBulkResponse? Response, string? Error, int StatusCode)> MarkAllReadAsync(
        Guid organizerId, Guid userId, bool isAdmin, InboxMarkAllReadRequest request, CancellationToken cancellationToken = default);

    /// <summary>
    /// Which of the e-mails are in the mailbox of the organizer (D-120): a preview of a bulk action and the answer of one that names what it did. An identifier of another mailbox,
    /// a deleted one and an invented one are left out alike, so the answer does not tell them apart.
    /// </summary>
    Task<(IReadOnlyList<Guid>? Response, string? Error, int StatusCode)> GetOwnedIdsAsync(
        Guid organizerId, Guid userId, bool isAdmin, IReadOnlyCollection<Guid> emailIds, CancellationToken cancellationToken = default);
}

/// <summary>Reads the content of an attachment of an e-mail of the mailbox from its raw message (D-093, D-096).</summary>
public interface IInboxAttachmentReader
{
    /// <summary>
    /// The decoded bytes of the part the attachment names. 404 when the raw file or the part is gone, 422 when the raw message no longer
    /// reads (it did when it was processed). The e-mail must be the one of the attachment.
    /// </summary>
    Task<(byte[]? Content, string? Error, int StatusCode)> ReadAsync(
        InboundEmail email, InboundEmailAttachment attachment, CancellationToken cancellationToken = default);
}
