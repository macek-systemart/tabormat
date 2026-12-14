namespace Tabormat.Shared.DTOs;

/// <summary>How an event treats the documents of the parents (D-139).</summary>
public class CampDocumentSettingsResponse
{
    /// <summary>The parent is told by e-mail that a document of his arrived and waits for the review.</summary>
    public bool SendDocumentReceivedEmail { get; set; }
}
