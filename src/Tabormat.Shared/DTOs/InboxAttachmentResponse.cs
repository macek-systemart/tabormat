namespace Tabormat.Shared.DTOs;

/// <summary>An attachment (or an inline part) of an e-mail of the mailbox; the content is downloaded from the endpoint of the attachment.</summary>
public class InboxAttachmentResponse
{
    public Guid Id { get; set; }

    /// <summary>A safe name: no path, no control characters.</summary>
    public string FileName { get; set; } = string.Empty;

    public string ContentType { get; set; } = string.Empty;

    /// <summary>Size of the decoded content in bytes.</summary>
    public long Size { get; set; }

    /// <summary>A part of the body (an image the HTML refers to by <c>cid:</c>); the page lists it apart from the attachments.</summary>
    public bool IsInline { get; set; }
}
