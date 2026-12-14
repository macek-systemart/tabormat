using Tabormat.Shared.Enums;

namespace Tabormat.Shared.DTOs;

public class ReviewDocumentResponse
{
    public Guid DocumentId { get; set; }
    public Guid ApplicationId { get; set; }
    public Guid RequiredDocumentId { get; set; }
    public string FileName { get; set; } = string.Empty;
    public ApplicationDocumentStatus Status { get; set; }
    public string? ReviewComment { get; set; }
    public DateTime? ReviewedAt { get; set; }
    public Guid? ReviewedByUserId { get; set; }
    public DateTime UpdatedAt { get; set; }

    public bool ValidityAcceptedAnyway { get; set; }
}
