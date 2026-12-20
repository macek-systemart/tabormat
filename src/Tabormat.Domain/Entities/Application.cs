using Tabormat.Shared.Enums;

namespace Tabormat.Domain.Entities;

public class Application
{
    public Guid Id { get; set; }

    public Guid CampId { get; set; }

    public Guid ParentId { get; set; }

    public ApplicationStatus Status { get; set; } = ApplicationStatus.New;

    public DateTime? SubmittedAt { get; set; }

    // Not a foreign key: deleting the profile must not remove the review requirement from a saved draft.
    public Guid? DraftProfileId { get; set; }

    /// <summary>
    /// The organizer rejected the application while it was waiting for a place (D-133), so it never held one: reopening it returns it to the waitlist, to the place in the line
    /// that <see cref="SubmittedAt"/> gives, and not to a decision about the child. Set when a waiting application is rejected, cleared when it leaves <c>Rejected</c>; false otherwise
    /// (an application that was rejected after it held a place reopens as before).
    /// </summary>
    public bool RejectedFromWaitlist { get; set; }

    public string? RejectionReason { get; set; }

    /// <summary>
    /// The organizer's message of the latest "Vyžádat doplnění" (null when the organizer wrote none). Kept after the
    /// parent resubmits and after the next decision, so the organizer still sees what was asked (B-056, B-100).
    /// </summary>
    public string? CompletionMessage { get; set; }

    /// <summary>When the organizer last asked for completion; null when never asked (or asked before it was stored).</summary>
    public DateTime? CompletionRequestedAt { get; set; }

    /// <summary>When the parent last resubmitted the application after a completion request (SubmittedAt stays the first submission).</summary>
    public DateTime? ResubmittedAt { get; set; }

    public DateTime CreatedAt { get; set; }

    public DateTime UpdatedAt { get; set; }

    /// <summary>Concurrency token (PostgreSQL xmin): souběžné změny stavu se nepřepíšou, druhá skončí 409.</summary>
    public uint Version { get; set; }

    public Camp Camp { get; set; } = null!;

    public User Parent { get; set; } = null!;
}
