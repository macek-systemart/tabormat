using System.Buffers;

namespace Tabormat.Application.Interfaces;

public interface IFileStorageService
{
    Task<(string? FilePath, string? Error, int StatusCode)> UploadLogoAsync(
        Guid organizerId,
        string fileName,
        Stream fileStream,
        long fileSizeBytes,
        CancellationToken cancellationToken = default);

    Task<(string? FilePath, string? Error, int StatusCode)> UploadCustomPosterAsync(
        Guid campId, string fileName, Stream fileStream, long fileSizeBytes, CancellationToken cancellationToken = default);

    Task<(string? FilePath, string? Error, int StatusCode)> UploadCampPhotoAsync(
        Guid campId,
        string fileName,
        Stream fileStream,
        long fileSizeBytes,
        CancellationToken cancellationToken = default);

    /// <summary>Stores an already validated attachment outside the public event photos, under a server-generated name.</summary>
    Task<string> SaveParentInfoAttachmentAsync(Guid campId, Stream content, CancellationToken cancellationToken = default);

    Task<string> SaveConversationAttachmentAsync(Guid applicationId, Stream content, CancellationToken cancellationToken = default);

    Task<(string? FilePath, string? Error, int StatusCode)> UploadApplicationDocumentAsync(
        Guid applicationId,
        Guid requiredDocumentId,
        string fileName,
        Stream fileStream,
        long fileSizeBytes,
        CancellationToken cancellationToken = default);

    Task<(string? FilePath, string? Error, int StatusCode)> UploadInvoiceAsync(
        Guid applicationId,
        string fileName,
        Stream fileStream,
        long fileSizeBytes,
        CancellationToken cancellationToken = default);

    /// <summary>Stores a file of the "Další soubory" of an application (D-098) as <c>application-files/{applicationId}/{guid}{ext}</c>.</summary>
    Task<(string? FilePath, string? Error, int StatusCode)> UploadApplicationFileAsync(
        Guid applicationId,
        string fileName,
        Stream fileStream,
        long fileSizeBytes,
        CancellationToken cancellationToken = default);

    Task<(string? FilePath, string? Error, int StatusCode)> UploadCustomFieldFileAsync(
        Guid applicationId,
        Guid customFieldId,
        string fileName,
        Stream fileStream,
        long fileSizeBytes,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Stores a raw inbound message (the bytes as they came, D-093) as <c>mail/raw/{yyyy}/{MM}/{guid}.eml</c> and returns that
    /// relative path. The file is on the disk (flushed) when this returns; when it throws, no file of this call is left behind.
    /// </summary>
    Task<string> SaveRawInboundMailAsync(
        DateTime receivedAtUtc,
        ReadOnlySequence<byte> content,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// The raw inbound messages on the disk (<c>mail/raw/**/*.eml</c>) with the time each was last written. The retention (D-098) uses it to
    /// find the files no row points to any more; nothing else lists the storage.
    /// </summary>
    Task<IReadOnlyList<StoredFileInfo>> ListRawInboundMailAsync(CancellationToken cancellationToken = default);

    Task<(byte[]? FileBytes, string? Error, int StatusCode)> GetFileAsync(
        string relativePath,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Opens a stored file for reading as a seekable stream, so a big file is read where it is wanted and not copied into memory whole (the
    /// raw inbound messages, D-098). The caller disposes the stream. The same answers as <see cref="GetFileAsync"/> when there is no file.
    /// </summary>
    Task<(Stream? Stream, string? Error, int StatusCode)> OpenFileAsync(
        string relativePath,
        CancellationToken cancellationToken = default);

    Task<bool> DeleteFileAsync(string filePath, CancellationToken cancellationToken = default);

    /// <summary>Deletes every file of an application (documents, invoices, further files, files of the custom fields); for an application that was rolled back, so no row names them.</summary>
    void DeleteApplicationFolders(Guid applicationId);

    string[] AllowedImageExtensions { get; }

    long MaxFileSizeBytes { get; }
}

/// <summary>A file of the storage as the disk reports it: the path relative to the storage and when it was last written (UTC).</summary>
public sealed record StoredFileInfo(string RelativePath, DateTime LastWriteUtc);
