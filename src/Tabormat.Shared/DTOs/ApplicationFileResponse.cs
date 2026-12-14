using Tabormat.Shared.Enums;

namespace Tabormat.Shared.DTOs;

/// <summary>A file of the "Další soubory" of an application (D-098). The parent sees the list too, without the note.</summary>
public class ApplicationFileResponse
{
    public Guid Id { get; set; }

    public Guid ApplicationId { get; set; }

    public string FileName { get; set; } = string.Empty;

    public string ContentType { get; set; } = string.Empty;

    public long Size { get; set; }

    public DateTime CreatedAt { get; set; }

    public ApplicationFileSource Source { get; set; }

    /// <summary>The organizer's note; always null for the parent.</summary>
    public string? Note { get; set; }
}
