using Tabormat.Shared.Enums;

namespace Tabormat.Domain.Entities;

public class CampRequiredDocument
{
    public Guid Id { get; set; }

    public Guid CampId { get; set; }

    public string Name { get; set; } = string.Empty;

    public string? Description { get; set; }

    public DocumentType DocumentType { get; set; } = DocumentType.Jine;

    public bool SubmissionRequired { get; set; } = true;

    public string[] AllowedFileTypes { get; set; } = ["pdf", "jpg", "png"];

    /// <summary>
    /// How many months the document is valid from its issue date (a medical certificate: 24), or null for a type without a validity (D-138). An uploaded document is valid when its issue date plus
    /// this many months is not before the last day of the event.
    /// </summary>
    public int? ValidityMonths { get; set; }

    /// <summary>The organizer checks the paper original at the entry and gives it back after the event (D-141).</summary>
    public bool RequiresOriginal { get; set; }

    /// <summary>The parent enters the issue date at the upload; true whenever <see cref="ValidityMonths"/> is set.</summary>
    public bool RequiresIssueDate { get; set; }

    public DateTime CreatedAt { get; set; }

    public Camp Camp { get; set; } = null!;
}
