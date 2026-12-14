using Tabormat.Shared.Enums;

namespace Tabormat.Domain.Entities;

/// <summary>
/// A file kept with an application that is no answer to a required document ("Další soubory", D-098): an attachment of an e-mail the
/// organizer saved to the application. The file is a copy on the disk of its own, so deleting the source e-mail does not touch it. The
/// organizer sees and deletes it, the parent only reads and downloads it.
/// </summary>
public class ApplicationFile
{
    public Guid Id { get; set; }

    public Guid ApplicationId { get; set; }

    /// <summary>The name shown and downloaded: a safe name (no path, no control characters).</summary>
    public string FileName { get; set; } = string.Empty;

    /// <summary>Derived from the extension on the server, never taken from the sender of the e-mail.</summary>
    public string ContentType { get; set; } = string.Empty;

    public long Size { get; set; }

    /// <summary>Relative path in the file storage (<c>application-files/{applicationId}/{guid}{ext}</c>); never sent to a client.</summary>
    public string StoragePath { get; set; } = string.Empty;

    public ApplicationFileSource Source { get; set; }

    /// <summary>The e-mail the file came from; null once that e-mail is deleted (the file stays).</summary>
    public Guid? SourceInboundEmailId { get; set; }

    public Guid? UploadedByUserId { get; set; }

    /// <summary>The organizer's note to the file; only the organizer side sees it.</summary>
    public string? Note { get; set; }

    public DateTime CreatedAt { get; set; }

    public Application Application { get; set; } = null!;

    public InboundEmail? SourceInboundEmail { get; set; }

    public User? UploadedByUser { get; set; }
}
