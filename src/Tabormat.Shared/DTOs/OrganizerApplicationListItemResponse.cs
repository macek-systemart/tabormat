using Tabormat.Shared.Enums;

namespace Tabormat.Shared.DTOs;

/// <summary>A submitted application in the organizer's list across all camps (B-032, <c>/organizer/applications</c>).</summary>
public class OrganizerApplicationListItemResponse
{
    public Guid ApplicationId { get; set; }
    public Guid CampId { get; set; }
    public string CampName { get; set; } = string.Empty;
    public string? ChildFirstName { get; set; }
    public string? ChildLastName { get; set; }
    public ApplicationStatus Status { get; set; }
    public DateTime? SubmittedAt { get; set; }
}
