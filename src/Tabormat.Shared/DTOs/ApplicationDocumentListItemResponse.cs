using Tabormat.Shared.Enums;

namespace Tabormat.Shared.DTOs;

public class ApplicationDocumentListItemResponse
{
    public Guid Id { get; set; }
    public Guid RequiredDocumentId { get; set; }
    public string RequiredDocumentName { get; set; } = string.Empty;
    public string FileName { get; set; } = string.Empty;
    public long FileSize { get; set; }
    public string ContentType { get; set; } = string.Empty;
    public ApplicationDocumentStatus Status { get; set; }
    public string? ReviewComment { get; set; }
    public DateTime UploadedAt { get; set; }
    public DateTime? ReviewedAt { get; set; }

    /// <summary>The organizer saved the document in the name of the parent (an attachment of an e-mail, D-098).</summary>
    public bool UploadedByOrganizer { get; set; }

    /// <summary>The issue date of the document (a calendar day), entered by the parent at the upload or by the organizer at the review; null when not known (D-138).</summary>
    public DateTime? IssuedOn { get; set; }

    /// <summary>Whether the document is valid on the last day of the event; <see cref="DocumentValidityState.NotApplicable"/> for a type without a validity.</summary>
    public DocumentValidityState Validity { get; set; }

    /// <summary>The last day the document is valid (the issue date plus the validity), a calendar day; null when it cannot be counted.</summary>
    public DateTime? ValidUntil { get; set; }

    /// <summary>The sentence that says why the document is not valid for the event (where the validity ends and when the event does), the same words to the parent and the organizer; null for a valid document.</summary>
    public string? ValidityDetail { get; set; }

    /// <summary>The organizer accepted the document although its validity ends before the end of the event (an explicit act with a record, D-138).</summary>
    public bool ValidityAcceptedAnyway { get; set; }

    /// <summary>The type needs the issue date of the document.</summary>
    public bool RequiresIssueDate { get; set; }

    /// <summary>The organizer checks the original at the entry (D-141).</summary>
    public bool RequiresOriginal { get; set; }

    public DateTime? OriginalPresentedAt { get; set; }

    public DateTime? OriginalReturnedAt { get; set; }

    /// <summary>The parent reused the document of an earlier application (D-140): the file is a copy that goes to the review as new.</summary>
    public bool IsReused { get; set; }
}
