using Tabormat.Shared.Enums;

namespace Tabormat.Domain.Entities;

public class ApplicationDocument
{
    public Guid Id { get; set; }

    public Guid ApplicationId { get; set; }

    public Guid RequiredDocumentId { get; set; }

    public string FileName { get; set; } = string.Empty;

    public string StoragePath { get; set; } = string.Empty;

    public long FileSize { get; set; }

    public string ContentType { get; set; } = string.Empty;

    public ApplicationDocumentStatus Status { get; set; } = ApplicationDocumentStatus.PendingReview;

    public string? ReviewComment { get; set; }

    public DateTime? ReviewedAt { get; set; }

    public Guid? ReviewedByUserId { get; set; }

    public DateTime UploadedAt { get; set; }

    /// <summary>The issue date (a calendar day, stored as the Prague day at 00:00 UTC): entered by the parent at the upload or by the organizer at the review; null when not known (D-138).</summary>
    public DateTime? IssuedOn { get; set; }

    /// <summary>The organizer approved the document although its validity ends before the end of the event (D-138): when, and who.</summary>
    public DateTime? ValidityAcceptedAt { get; set; }

    public Guid? ValidityAcceptedByUserId { get; set; }

    /// <summary>The paper original was presented at the entry (D-141); the time is the clock of the server.</summary>
    public DateTime? OriginalPresentedAt { get; set; }

    /// <summary>The paper original was given back after the event (D-141).</summary>
    public DateTime? OriginalReturnedAt { get; set; }

    /// <summary>The document this one is a copy of (the parent reused a document of an earlier application, D-140); null for an upload. Set null when the source is deleted.</summary>
    public Guid? ReusedFromDocumentId { get; set; }

    /// <summary>The organizer who uploaded the document in the name of the parent (an attachment of an e-mail, D-098); null when the parent uploaded it.</summary>
    public Guid? UploadedByUserId { get; set; }

    public DateTime CreatedAt { get; set; }

    public DateTime UpdatedAt { get; set; }

    public Application Application { get; set; } = null!;

    public CampRequiredDocument RequiredDocument { get; set; } = null!;

    public User? ReviewedByUser { get; set; }

    public User? UploadedByUser { get; set; }

    public User? ValidityAcceptedByUser { get; set; }
}
