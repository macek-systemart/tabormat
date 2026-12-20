namespace Tabormat.Shared.DTOs;

/// <summary>The parent uses a document of an earlier application again (D-140): its copy becomes a new document of the application, waiting for the review.</summary>
public class ReuseDocumentRequest
{
    public Guid? DraftProfileId { get; set; }
    public bool DraftOnly { get; set; }

    public Guid SourceDocumentId { get; set; }
}
