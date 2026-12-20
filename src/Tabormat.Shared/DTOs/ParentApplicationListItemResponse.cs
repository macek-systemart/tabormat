using Tabormat.Shared.Enums;

namespace Tabormat.Shared.DTOs;

public class ParentApplicationListItemResponse
{
    public Guid ApplicationId { get; set; }
    public long? DraftVersion { get; set; }
    public Guid CampId { get; set; }
    public string CampName { get; set; } = string.Empty;

    /// <summary>Type of the event the application is for (D-092): the lists of the parent name it "tábor", "soustředění" or "akce".</summary>
    public EventType EventType { get; set; } = EventType.Camp;

    /// <summary>The child's name (B-020: "Už máte přihlášku pro …"); null while a draft has no child yet.</summary>
    public string? ChildFirstName { get; set; }
    public string? ChildLastName { get; set; }
    public ApplicationStatus Status { get; set; }

    /// <summary>The place in the line of the event while the application waits for a place (D-128); null otherwise.</summary>
    public int? WaitlistPosition { get; set; }
    public DateTime? SubmittedAt { get; set; }
    public bool? IsPaid { get; set; }
    public InvoiceStatus? InvoiceStatus { get; set; }

    /// <summary>How many things the submitted application still lacks (D-124: documents, completion, payment, answers); null where it does not apply (a draft, a rejected or a cancelled application).</summary>
    public int? ReadinessMissingCount { get; set; }
}
