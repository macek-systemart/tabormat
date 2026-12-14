using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Components.Organizer.Inbox;

/// <summary>Which application the dialogs of the mailbox start with (B-294, D-103).</summary>
public static class InboxPreselection
{
    /// <summary>
    /// The application the dialog for assigning an e-mail and the dialogs for saving its attachments start with. An e-mail that is assigned starts
    /// with its application. One that is not starts with the sender's application only when there is exactly one: with two or more the organizer
    /// chooses (a child of the same family, the second camp of the year), with none there is nothing to offer. The sender's application is one of the account of his address: an
    /// application that only names the address as a guardian's is no start, a parent wrote that address and nobody verified it (D-121). An e-mail assigned only to a camp
    /// counts only the applications of that camp: the camp is what the organizer (or the address) already said. Never more than a start: the
    /// organizer can change it, and "Schválit rovnou" is never ticked for him.
    /// </summary>
    public static InboxApplicationCandidateResponse? StartingCandidate(InboxMessageDetailResponse message)
    {
        if (message.ApplicationId is { } assigned)
        {
            return message.Suggestions.FirstOrDefault(c => c.ApplicationId == assigned);
        }

        var ofTheSender = message.Suggestions
            .Where(c => c.SenderMatch == InboxSenderMatch.Parent && (message.CampId is not { } camp || c.CampId == camp))
            .Take(2)
            .ToList();
        return ofTheSender.Count == 1 ? ofTheSender[0] : null;
    }
}
