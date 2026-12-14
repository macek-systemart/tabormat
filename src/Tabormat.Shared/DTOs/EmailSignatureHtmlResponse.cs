namespace Tabormat.Shared.DTOs;

/// <summary>Sanitized HTML of a signature: the default one, or the preview of the one being edited with a sample block of an event (D-107).</summary>
public class EmailSignatureHtmlResponse
{
    public string Html { get; set; } = string.Empty;
}
