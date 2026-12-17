using Tabormat.Application.Models;
using Tabormat.Shared.DTOs;

namespace Tabormat.Application.Interfaces;

/// <summary>
/// The mail of an organizer by conversations: the messages that came to the mailbox, the answers sent from it and the e-mails sent about applications, put together by the headers of the messages
/// (<c>ThreadKey</c>). It only reads. Received mail is the owner's alone, at an application too: <b>the admin is refused with 403 everywhere here</b>.
/// </summary>
public interface IMailThreadService
{
    /// <summary>The threads of the mailbox, the one with the newest message first: those of the e-mails <see cref="IInboxService.ListAsync"/> shows with the same filter.</summary>
    Task<(PaginatedResponse<MailThreadSummaryResponse>? Response, string? Error, int StatusCode)> ListInboxThreadsAsync(
        Guid organizerId, Guid userId, bool isAdmin, InboxFilter filter, int page, int pageSize, CancellationToken cancellationToken = default);

    /// <summary>One thread of the organizer's mail with a page of its messages, also one made only of e-mails he sent. Reading marks nothing as read.</summary>
    Task<(MailThreadResponse? Response, string? Error, int StatusCode)> GetInboxThreadAsync(
        Guid organizerId, Guid userId, bool isAdmin, Guid threadId, int page, int pageSize, CancellationToken cancellationToken = default);

    /// <summary>The same thread with one of its messages instead of a page (a reader that takes a long text by parts asks for it again and again).</summary>
    Task<(MailThreadResponse? Response, string? Error, int StatusCode)> GetInboxThreadMessageAsync(
        Guid organizerId, Guid userId, bool isAdmin, Guid threadId, Guid messageId, CancellationToken cancellationToken = default);

    /// <summary>The threads of an application: the e-mails sent about it, the messages assigned to it (archived too) and the answers to them, each once.</summary>
    Task<(PaginatedResponse<MailThreadSummaryResponse>? Response, string? Error, int StatusCode)> ListApplicationThreadsAsync(
        Guid applicationId, Guid userId, bool isAdmin, int page, int pageSize, CancellationToken cancellationToken = default);

    /// <summary>One thread of an application: only the messages that belong to it.</summary>
    Task<(MailThreadResponse? Response, string? Error, int StatusCode)> GetApplicationThreadAsync(
        Guid applicationId, Guid userId, bool isAdmin, Guid threadId, int page, int pageSize, CancellationToken cancellationToken = default);
}
