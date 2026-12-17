using Tabormat.Application.Models;
using Tabormat.Domain.Entities;

namespace Tabormat.Application.Interfaces;

/// <summary>The messages of the mail threads of an organizer. Every query is bound to the organizer: the key of a thread of another one finds nothing.</summary>
public interface IMailThreadRepository
{
    /// <summary>
    /// The threads by their last message (received or sent), the newest first. With <paramref name="filter"/> the threads of the e-mails the list of the mailbox shows with the same filter.
    /// </summary>
    Task<(IReadOnlyList<Guid> ThreadIds, int TotalCount)> ListAsync(
        MailThreadScope scope, InboxFilter? filter, int page, int pageSize, CancellationToken cancellationToken = default);

    /// <summary>The messages of the threads without their bodies, the newest first; every message once.</summary>
    Task<IReadOnlyList<MailThreadRow>> GetRowsAsync(MailThreadScope scope, IReadOnlyCollection<Guid> threadIds, CancellationToken cancellationToken = default);

    /// <summary>Received messages with their attachments and whether a draft of an AI assistant waits for them.</summary>
    Task<IReadOnlyList<InboundEmail>> GetReceivedAsync(Guid organizerId, IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken = default);

    /// <summary>Answers sent from the mailbox with the names of their attachments and who sent them.</summary>
    Task<IReadOnlyList<InboundEmailReply>> GetAnswersAsync(Guid organizerId, IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken = default);

    /// <summary>E-mails sent about applications, with who sent them.</summary>
    Task<IReadOnlyList<ApplicationEmailLog>> GetHistoryAsync(Guid organizerId, IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken = default);

    /// <summary>
    /// The subjects of the newest messages received from the address and sent to it, with their threads (but <paramref name="exceptThreadId"/>), at most <paramref name="limit"/> of each,
    /// the newest first.
    /// </summary>
    Task<IReadOnlyList<(Guid ThreadId, string Subject)>> FindByCounterpartyAsync(
        Guid organizerId, string address, Guid exceptThreadId, int limit, CancellationToken cancellationToken = default);
}
