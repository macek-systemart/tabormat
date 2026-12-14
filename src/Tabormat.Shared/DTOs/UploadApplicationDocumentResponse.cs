using Tabormat.Shared.Enums;

namespace Tabormat.Shared.DTOs;

public class UploadApplicationDocumentResponse
{
    public Guid DocumentId { get; set; }
    public Guid ApplicationId { get; set; }
    public Guid RequiredDocumentId { get; set; }
    public string FileName { get; set; } = string.Empty;
    public long FileSize { get; set; }
    public string ContentType { get; set; } = string.Empty;
    public ApplicationDocumentStatus Status { get; set; }
    public DateTime UploadedAt { get; set; }

    public DateTime? IssuedOn { get; set; }

    public DocumentValidityState Validity { get; set; }
}
