using Tabormat.Application.Models;
using Tabormat.Domain.Entities;

namespace Tabormat.Application.Interfaces;

/// <summary>
/// The mailbox of an organizer (E3, D-098): the e-mails of <c>InboundEmail</c>, the applications they are assigned to and the counts of the
/// summary of the admin. Every read is bound to the organizer whose mailbox it is, so an identifier of another organizer is simply not found.
/// </summary>
public interface IInboxRepository
{
    Task<(IReadOnlyList<InboxListRow> Items, int TotalCount)> ListAsync(
        Guid organizerId, InboxFilter filter, int page, int pageSize, CancellationToken cancellationToken = default);

    /// <summary>The e-mails not read and not archived: the badge of the menu; with <paramref name="campId"/> only those assigned to that camp (B-284).</summary>
    Task<int> CountUnreadAsync(Guid organizerId, Guid? campId = null, CancellationToken cancellationToken = default);

    /// <summary>
    /// The e-mails of the organizer with these identifiers (an identifier that is not his, or is gone, finds nothing), with their queue rows, tracked: the
    /// caller changes them or <see cref="Remove"/>s them and saves.
    /// </summary>
    Task<IReadOnlyList<InboundEmail>> GetManyAsync(Guid organizerId, IReadOnlyCollection<Guid> emailIds, CancellationToken cancellationToken = default);

    /// <summary>
    /// Marks the unread e-mails that <paramref name="filter"/> selects (the same selection as <see cref="ListAsync"/>, whatever page) as read at
    /// <paramref name="readAt"/>, in one statement; returns how many it marked.
    /// </summary>
    Task<int> MarkAllReadAsync(Guid organizerId, InboxFilter filter, DateTime readAt, CancellationToken cancellationToken = default);

    /// <summary>The answers sent to the e-mail with the names of their attachments, the oldest first (B-282).</summary>
    Task<IReadOnlyList<InboundEmailReply>> GetRepliesAsync(Guid emailId, CancellationToken cancellationToken = default);

    /// <summary>The lines of the histories of applications that hold the answers sent to these e-mails (one answer is one e-mail with both), tracked.</summary>
    Task<IReadOnlyList<ApplicationEmailLog>> GetHistoryOfRepliesAsync(IReadOnlyCollection<Guid> emailIds, CancellationToken cancellationToken = default);

    /// <summary>Stores an answer sent to an e-mail with the next <see cref="SaveChangesAsync"/> (B-282).</summary>
    void AddReply(InboundEmailReply reply);

    /// <summary>The reply an AI assistant wrote for the e-mail and the organizer has not sent (D-120); a message has at most one.</summary>
    Task<InboxReplyDraft?> GetDraftAsync(Guid emailId, CancellationToken cancellationToken = default);

    void AddDraft(InboxReplyDraft draft);

    /// <summary>
    /// Stores a new draft and saves at once; false when another call stored one for the same message in the meantime (the unique index), in which case the new one is forgotten
    /// and the caller reads the stored one and overwrites it (A4: two calls that save a draft for a message without one meet here, and the later one must not fail).
    /// </summary>
    Task<bool> TryAddDraftAsync(InboxReplyDraft draft, CancellationToken cancellationToken = default);

    void RemoveDraft(InboxReplyDraft draft);

    /// <summary>
    /// The e-mail of the mailbox with its attachments, its camp and its queue row (the note on a duplicated <c>Message-ID</c>), tracked (the
    /// caller changes it and saves); null when the organizer has no such e-mail.
    /// </summary>
    Task<InboundEmail?> GetAsync(Guid organizerId, Guid emailId, CancellationToken cancellationToken = default);

    /// <summary>
    /// The submitted applications of the organizer (not of a deleted camp) the picker of an e-mail offers: with <paramref name="search"/> those
    /// that match it (the child, the guardians, the parent, without regard to case and diacritics), otherwise those the sender is the parent
    /// or a guardian of (<paramref name="senderAddress"/>, compared without regard to case); in both cases also the one of
    /// <paramref name="includeApplicationId"/>, which comes first, then the newest submitted (equal times by id). <paramref name="campId"/> narrows the answer
    /// to one event before it is cut at <paramref name="limit"/>.
    /// </summary>
    Task<IReadOnlyList<InboxApplicationRow>> FindApplicationsAsync(
        Guid organizerId,
        string? senderAddress,
        string? search,
        Guid? includeApplicationId,
        Guid? campId,
        int limit,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// The start of the text body of each of the e-mails (at most <paramref name="length"/> characters, read by the database: the bodies are not loaded), by the id of
    /// the e-mail; an e-mail of another organizer is not in the answer.
    /// </summary>
    Task<IReadOnlyDictionary<Guid, string>> GetTextHeadsAsync(
        Guid organizerId, IReadOnlyCollection<Guid> emailIds, int length, CancellationToken cancellationToken = default);

    /// <summary>
    /// The submitted applications of the organizer (not of a deleted camp) that any of <paramref name="senderAddresses"/> is the parent or a guardian of (compared
    /// without regard to case), the newest submitted first, at most <paramref name="limit"/> rows in all: one query for the triage of many e-mails, where
    /// <see cref="FindApplicationsAsync"/> would run one per e-mail. The caller sorts the rows to the senders (<c>InboxService.MatchSender</c>).
    /// </summary>
    Task<IReadOnlyList<InboxApplicationRow>> FindApplicationsBySendersAsync(
        Guid organizerId, IReadOnlyCollection<string> senderAddresses, int limit, CancellationToken cancellationToken = default);

    /// <summary>One application as the mailbox sees it; null when the organizer has no such submitted application (of a camp that is not deleted).</summary>
    Task<InboxApplicationRow?> GetApplicationAsync(Guid organizerId, Guid applicationId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Deletes the e-mail with its attachments and its queue row (the raw message is a file: whoever deletes it checks
    /// <see cref="RawPathInUseAsync"/> first). Saved with the next <see cref="SaveChangesAsync"/>. The e-mail comes from <see cref="GetAsync"/>.
    /// </summary>
    void Remove(InboundEmail email);

    /// <summary>Another queue row or e-mail than the ones of <paramref name="exceptMessageId"/> (the message being deleted) points to the same raw file.</summary>
    Task<bool> RawPathInUseAsync(string rawPath, Guid exceptMessageId, CancellationToken cancellationToken = default);

    Task<InboxStatusCounts> GetStatusCountsAsync(Guid organizerId, CancellationToken cancellationToken = default);

    /// <summary>E-mails to the parents of the organizer's camps that the sending gave up on since <paramref name="since"/>.</summary>
    Task<int> CountFailedDeliveriesAsync(Guid organizerId, DateTime since, CancellationToken cancellationToken = default);

    Task SaveChangesAsync(CancellationToken cancellationToken = default);
}
