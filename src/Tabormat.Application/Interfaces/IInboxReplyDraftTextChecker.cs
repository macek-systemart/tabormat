using Tabormat.Shared.Enums;

namespace Tabormat.Application.Interfaces;

/// <summary>
/// Judges the text of a draft of a reply that an AI assistant wrote (D-120, third correction round) the way the guard of the texts of the assistant does, so the mailbox can say what the
/// organizer has to check before he sends it. Implemented where the guard lives (the API); the draft is never changed or refused here, a person reads it.
/// </summary>
public interface IInboxReplyDraftTextChecker
{
    /// <summary>
    /// The warnings of the text of a draft, in the order of <see cref="InboxReplyDraftWarning"/> (the text ones only): a link or an address the organizer does not own, a signed link of the platform,
    /// an account he does not have, the shape of a birth number, a character that is not seen. What the organizer owns is read for <paramref name="organizerId"/>.
    /// </summary>
    Task<IReadOnlyList<InboxReplyDraftWarning>> CheckAsync(
        Guid organizerId, Guid userId, bool isAdmin, string body, CancellationToken cancellationToken = default);
}
