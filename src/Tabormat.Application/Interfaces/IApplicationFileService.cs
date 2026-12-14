using Tabormat.Shared.DTOs;

namespace Tabormat.Application.Interfaces;

/// <summary>
/// The "Další soubory" of an application (D-098): files the organizer saved from an e-mail of his mailbox or added by hand (B-291), and files the parent added
/// to his own submitted application (B-290, D-103). All of them pass the same checks of the type, the size and the content.
/// </summary>
public interface IApplicationFileService
{
    /// <summary>The files of an application: its parent, the organizer of its camp or the admin read; only the organizer sees the notes.</summary>
    Task<(List<ApplicationFileResponse>? Response, string? Error, int StatusCode)> GetFilesAsync(
        Guid applicationId,
        Guid userId,
        string userRole,
        bool isAdmin,
        CancellationToken cancellationToken = default);

    Task<(byte[]? FileBytes, string? FileName, string? ContentType, string? Error, int StatusCode)> GetFileAsync(
        Guid applicationId,
        Guid fileId,
        Guid userId,
        string userRole,
        bool isAdmin,
        CancellationToken cancellationToken = default);

    /// <summary>Deletes a file, row and file on the disk; the organizer of the camp only, whatever its source (the admin is refused, D-050).</summary>
    Task<(string? Error, int StatusCode)> DeleteFileAsync(
        Guid applicationId,
        Guid fileId,
        Guid userId,
        bool isAdmin,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Keeps the decoded attachment of an e-mail as a file of the application: the type, the size and the content are checked here. The
    /// caller has already checked that the application is one of the organizer's.
    /// </summary>
    Task<(ApplicationFileResponse? Response, string? Error, int StatusCode)> AddFromInboxAsync(
        Guid applicationId,
        Guid organizerUserId,
        Guid sourceEmailId,
        string fileName,
        byte[] content,
        string? note,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// The organizer adds a file by hand to an application of his camp (B-291, D-103), with an optional note only he sees. The admin is refused (D-050), a draft
    /// of a parent does not exist for the organizer.
    /// </summary>
    Task<(ApplicationFileResponse? Response, string? Error, int StatusCode)> AddByOrganizerAsync(
        Guid applicationId,
        Guid organizerUserId,
        bool isAdmin,
        string fileName,
        Stream content,
        string? note,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// The parent adds a file to his own submitted application (B-290, D-103): not to a draft, not to a cancelled or rejected application, at most
    /// <see cref="Services.ApplicationFileService.MaxParentFilesPerApplication"/> of them. The organizer is not notified.
    /// </summary>
    Task<(ApplicationFileResponse? Response, string? Error, int StatusCode)> AddByParentAsync(
        Guid applicationId,
        Guid parentUserId,
        bool isAdmin,
        string fileName,
        Stream content,
        CancellationToken cancellationToken = default);

    /// <summary>Deletes a file the parent added to his own application (row and file on the disk); any other file of the application is refused.</summary>
    Task<(string? Error, int StatusCode)> DeleteByParentAsync(
        Guid applicationId,
        Guid fileId,
        Guid parentUserId,
        bool isAdmin,
        CancellationToken cancellationToken = default);
}
