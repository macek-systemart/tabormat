namespace Tabormat.Domain.Entities;

/// <summary>
/// Metadata of an attachment (or an inline part) of an <see cref="InboundEmail"/> (D-093). The content stays in the raw
/// message and is decoded from it when it is downloaded.
/// </summary>
public class InboundEmailAttachment
{
    public Guid Id { get; set; }

    public Guid InboundEmailId { get; set; }

    /// <summary>A safe file name: no path, no control characters, never empty.</summary>
    public string FileName { get; set; } = string.Empty;

    public string ContentType { get; set; } = string.Empty;

    /// <summary>Size of the decoded content in bytes.</summary>
    public long Size { get; set; }

    /// <summary>Index of the part among the leaf parts of the raw message in the order of <c>MimeMessage.BodyParts</c> (depth first, from zero); how the part is found in the raw message.</summary>
    public int PartIndex { get; set; }

    /// <summary>The <c>Content-ID</c> of an inline part (what <c>cid:</c> refers to), without angle brackets.</summary>
    public string? ContentId { get; set; }

    public bool IsInline { get; set; }

    public InboundEmail InboundEmail { get; set; } = null!;
}
