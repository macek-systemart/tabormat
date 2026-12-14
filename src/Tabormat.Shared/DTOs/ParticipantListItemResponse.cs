using Tabormat.Shared.Enums;

namespace Tabormat.Shared.DTOs;

public class ParticipantListItemResponse
{
    public Guid ApplicationId { get; set; }
    public string? ChildFirstName { get; set; }
    public string? ChildLastName { get; set; }
    public int? Age { get; set; }
    public Gender? Gender { get; set; }
    public ApplicationStatus Status { get; set; }

    /// <summary>The place in the line while the application waits for a place (D-128); null otherwise.</summary>
    public int? WaitlistPosition { get; set; }

    /// <summary>Rejected while it waited for a place (D-133): the organizer's only way on is back to the waitlist (<c>ApplicationStatusTransitions</c>).</summary>
    public bool RejectedFromWaitlist { get; set; }
    public bool? IsPaid { get; set; }
    public string? ParentEmail { get; set; }
    public string? ParentPhone { get; set; }
    public DateTime? SubmittedAt { get; set; }
    public DateTime CreatedAt { get; set; }

    /// <summary>How the child gets to the event (D-145): the name and the hour of the option, <see cref="TransportLabels.Own"/> or null where nothing was chosen. The note and the adults who may collect the child are not here (D-146).</summary>
    public string? TransportOutbound { get; set; }

    /// <summary>How the child gets home; see <see cref="TransportOutbound"/>.</summary>
    public string? TransportReturn { get; set; }

    /// <summary>The key of the choice there, for the filter of the table: the id of the option or <see cref="TransportLabels.OwnKey"/>; null where nothing was chosen.</summary>
    public string? TransportOutboundKey { get; set; }

    /// <summary>The key of the choice back; see <see cref="TransportOutboundKey"/>.</summary>
    public string? TransportReturnKey { get; set; }

    /// <summary>The event offers options of a direction and the application chose none (nor its own transport): the gap of the readiness (D-145), so the organizer can write to those parents.</summary>
    public bool TransportMissing { get; set; }
}
