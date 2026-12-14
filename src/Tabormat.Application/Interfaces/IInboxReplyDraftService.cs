using Tabormat.Shared.DTOs;

namespace Tabormat.Application.Interfaces;

/// <summary>
/// The replies an AI assistant wrote for the mailbox and the organizer has not sent (D-120). The assistant saves one (<c>reply_to_inbox_message</c> in its default mode),
/// the mailbox shows it under the e-mail, and the organizer sends it through the ordinary reply (which removes the draft) or discards it here. The mailbox is the owner's
/// alone: the admin is refused like on every mailbox endpoint, and a message of another organizer is 404.
/// </summary>
public interface IInboxReplyDraftService
{
    /// <summary>
    /// Saves the draft of the e-mail; a draft that is there is replaced (a message has one). The same rules as the reply: an automatic message and one without
    /// an address to answer get none, the text is not empty and at most <see cref="Tabormat.Domain.Entities.InboxReplyDraft.BodyMaxLength"/> characters.
    /// </summary>
    /// <param name="clientName">The name of the connected application that wrote it.</param>
    Task<(InboxReplyDraftResponse? Response, string? Error, int StatusCode)> SaveAsync(
        Guid organizerId, Guid userId, bool isAdmin, Guid emailId, string body, string clientName, CancellationToken cancellationToken = default);

    /// <summary>Discards the draft of the e-mail; 404 when there is none.</summary>
    Task<(string? Error, int StatusCode)> DiscardAsync(
        Guid organizerId, Guid userId, bool isAdmin, Guid emailId, CancellationToken cancellationToken = default);
}
