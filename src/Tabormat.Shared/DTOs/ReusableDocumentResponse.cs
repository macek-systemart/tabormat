namespace Tabormat.Shared.DTOs;

/// <summary>
/// A document of the parent from an earlier application that can be used again for a required document of the event he applies to (D-140): the same child, the same type, and valid for this
/// event. It says only what the parent needs to recognize it; the file is never part of the answer.
/// </summary>
public class ReusableDocumentResponse
{
    /// <summary>The document to copy (<c>sourceDocumentId</c> of the reuse).</summary>
    public Guid SourceDocumentId { get; set; }

    /// <summary>The required document of the event it can be used for.</summary>
    public Guid RequiredDocumentId { get; set; }

    /// <summary>The name of the event the document was uploaded for ("Použít dokument z {akce}").</summary>
    public string SourceCampName { get; set; } = string.Empty;

    public string FileName { get; set; } = string.Empty;

    public DateTime UploadedAt { get; set; }

    /// <summary>The issue date of the document (a calendar day), null when it has none.</summary>
    public DateTime? IssuedOn { get; set; }

    /// <summary>The last day it is valid, null for a type without a validity.</summary>
    public DateTime? ValidUntil { get; set; }
}
