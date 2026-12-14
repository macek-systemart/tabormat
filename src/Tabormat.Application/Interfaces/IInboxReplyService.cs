using Tabormat.Application.Models;
using Tabormat.Shared.DTOs;

namespace Tabormat.Application.Interfaces;

/// <summary>An answer to an e-mail of the mailbox that the organizer writes in the application (E3a, D-098).</summary>
public interface IInboxReplyService
{
    /// <summary>
    /// Queues the answer to the sender of the e-mail through the outbox, as the organizer's e-mails to parents are sent (his address, or his own
    /// server, D-097), with <c>In-Reply-To</c> and <c>References</c> of the e-mail answered, so that the reply of the recipient is recognised. When the e-mail is assigned to
    /// an application, the answer is also a line of its history of e-mails. An automatic message is not answered (400), the admin is refused (403).
    /// </summary>
    Task<(InboxReplyResponse? Response, string? Error, int StatusCode)> ReplyAsync(
        Guid organizerId,
        Guid userId,
        bool isAdmin,
        Guid emailId,
        InboxReplyRequest request,
        List<EmailAttachment>? attachments,
        CancellationToken cancellationToken = default);
}
