using Tabormat.Shared.Enums;

namespace Tabormat.Shared.DTOs;

/// <summary>
/// An uploaded document waiting for the organizer's review (B-032): the list across camps
/// (<c>/organizer/documents</c>) and the queue in the camp's Dokumenty tab.
/// </summary>
public class OrganizerPendingDocumentListItemResponse
{
    public Guid DocumentId { get; set; }
    public Guid ApplicationId { get; set; }
    public Guid CampId { get; set; }
    public string CampName { get; set; } = string.Empty;
    public string? ChildFirstName { get; set; }
    public string? ChildLastName { get; set; }

    /// <summary>The name of the camp's required document the upload belongs to.</summary>
    public string DocumentName { get; set; } = string.Empty;
    public DateTime UploadedAt { get; set; }

    /// <summary>The status of the application the document belongs to.</summary>
    public ApplicationStatus ApplicationStatus { get; set; }

    /// <summary>Whether the document is valid on the last day of the event (D-138): the queue shows an expired one and one without the date the type needs.</summary>
    public DocumentValidityState Validity { get; set; }

    public DateTime? IssuedOn { get; set; }

    /// <summary>The type asks for the issue date: the document without it cannot be approved until the organizer fills it in.</summary>
    public bool RequiresIssueDate { get; set; }

    public DateTime? ValidUntil { get; set; }
}
