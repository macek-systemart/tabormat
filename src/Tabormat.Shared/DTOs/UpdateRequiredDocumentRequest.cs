using System.ComponentModel.DataAnnotations;
using Tabormat.Shared.Enums;

namespace Tabormat.Shared.DTOs;

public class UpdateRequiredDocumentRequest
{
    [Required]
    [StringLength(100, MinimumLength = 2)]
    public string Name { get; set; } = string.Empty;

    [StringLength(500)]
    public string? Description { get; set; }

    public DocumentType DocumentType { get; set; } = DocumentType.Jine;

    public bool SubmissionRequired { get; set; } = true;

    public string[]? AllowedFileTypes { get; set; }

    /// <summary>How many months the document is valid from its issue date (a medical certificate: 24); null for a type without a validity (D-138). A document is valid when it is valid on the last day of the event.</summary>
    [Range(1, 120)]
    public int? ValidityMonths { get; set; }

    /// <summary>The organizer checks the original at the entry (D-141).</summary>
    public bool RequiresOriginal { get; set; }

    /// <summary>The parent enters the issue date when he uploads the document; always true when <see cref="ValidityMonths"/> is set (the validity is counted from it).</summary>
    public bool RequiresIssueDate { get; set; }
}
