using Tabormat.Shared.Enums;

namespace Tabormat.Shared.DTOs;

public class RequiredDocumentResponse
{
    public Guid Id { get; set; }
    public Guid CampId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public DocumentType DocumentType { get; set; }
    public bool SubmissionRequired { get; set; }
    public string[] AllowedFileTypes { get; set; } = [];

    /// <summary>The validity in months from the issue date, or null (D-138).</summary>
    public int? ValidityMonths { get; set; }

    public bool RequiresOriginal { get; set; }

    public bool RequiresIssueDate { get; set; }
    public DateTime CreatedAt { get; set; }
}
