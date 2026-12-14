using Tabormat.Shared.Enums;

namespace Tabormat.Shared.DTOs;

/// <summary>
/// An application of the organizer that an e-mail can be assigned to or an attachment saved to (D-098): a suggestion by the sender, or a result
/// of the search. <see cref="SenderMatch"/> tells whether the sender of the e-mail is the parent or a guardian of it; without it a document
/// from the e-mail cannot be approved at once.
/// </summary>
public class InboxApplicationCandidateResponse
{
    public Guid ApplicationId { get; set; }

    public Guid CampId { get; set; }

    public string CampName { get; set; } = string.Empty;

    /// <summary>The child as "First Last".</summary>
    public string ChildName { get; set; } = string.Empty;

    public ApplicationStatus Status { get; set; }

    public InboxSenderMatch SenderMatch { get; set; }
}
