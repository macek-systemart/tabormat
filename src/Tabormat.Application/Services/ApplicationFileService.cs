using Tabormat.Application.Authorization;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Services.InboundMail;
using Tabormat.Domain.Entities;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Application.Services;

/// <inheritdoc cref="IApplicationFileService"/>
public class ApplicationFileService : IApplicationFileService
{
    private readonly TeamAccess? _team;
    public const string FileNotFound = "Soubor nenalezen.";

    /// <summary>The most files a parent adds to one application (B-290, D-103): enough for the documents that belong to no requirement, not a free store.</summary>
    public const int MaxParentFilesPerApplication = ApplicationFileLimits.MaxParentFilesPerApplication;

    public const int NoteMaxLength = ApplicationFileLimits.NoteMaxLength;

    public static readonly string ParentFileLimitReached =
        $"K přihlášce jste už přidali nejvyšší počet souborů ({MaxParentFilesPerApplication}). Některý z nich smažte, nebo se obraťte na pořadatele.";

    public const string ParentDraftError = "Soubor lze přidat až k odeslané přihlášce.";

    public const string ParentClosedApplicationError = "Ke zrušené nebo zamítnuté přihlášce nelze přidávat soubory.";

    public const string ParentCannotDeleteError = "Smazat můžete jen soubor, který jste k přihlášce sami přidali.";

    public const string NoteTooLongError = "Poznámka může mít nejvýše 500 znaků.";

    private readonly IApplicationRepository _applications;
    private readonly IApplicationFileRepository _files;
    private readonly IFileStorageService _storage;
    private readonly TimeProvider _timeProvider;

    public ApplicationFileService(
        IApplicationRepository applications,
        IApplicationFileRepository files,
        IFileStorageService storage,
        TimeProvider timeProvider,
        TeamAccess? team = null)
    {
        _team = team;
        _applications = applications;
        _files = files;
        _storage = storage;
        _timeProvider = timeProvider;
    }

    public async Task<(List<ApplicationFileResponse>? Response, string? Error, int StatusCode)> GetFilesAsync(
        Guid applicationId, Guid userId, string userRole, bool isAdmin, CancellationToken cancellationToken = default)
    {
        var application = await _applications.GetByIdWithCampAndOrganizerAsync(applicationId, cancellationToken);
        if (application is null)
        {
            return (null, ResourceAccess.ApplicationNotFound, 404);
        }

        var access = ResourceAccess.ForApplicationRead(application, new Caller(userId, isAdmin, _team),
            "Nemáte oprávnění zobrazit soubory této přihlášky.", actingRole: userRole);
        if (access.IsDenied)
        {
            return (null, access.Error, access.StatusCode);
        }

        var files = await _files.GetByApplicationIdAsync(applicationId, cancellationToken);
        var showNotes = SeesNotes(userRole, isAdmin);
        return (files.Select(f => ToResponse(f, showNotes)).ToList(), null, 200);
    }

    public async Task<(byte[]? FileBytes, string? FileName, string? ContentType, string? Error, int StatusCode)> GetFileAsync(
        Guid applicationId, Guid fileId, Guid userId, string userRole, bool isAdmin, CancellationToken cancellationToken = default)
    {
        var file = await _files.GetByIdAsync(fileId, cancellationToken);
        if (file is null || file.ApplicationId != applicationId)
        {
            return (null, null, null, FileNotFound, 404);
        }

        var application = await _applications.GetByIdWithCampAndOrganizerAsync(applicationId, cancellationToken);
        if (application is null)
        {
            return (null, null, null, ResourceAccess.ApplicationNotFound, 404);
        }

        var access = ResourceAccess.ForApplicationRead(application, new Caller(userId, isAdmin, _team),
            "Nemáte oprávnění stáhnout tento soubor.", FileNotFound, actingRole: userRole);
        if (access.IsDenied)
        {
            return (null, null, null, access.Error, access.StatusCode);
        }

        var (bytes, error, status) = await _storage.GetFileAsync(file.StoragePath, cancellationToken);
        return bytes is null
            ? (null, null, null, error ?? FileNotFound, status)
            : (bytes, file.FileName, file.ContentType, null, 200);
    }

    public async Task<(string? Error, int StatusCode)> DeleteFileAsync(
        Guid applicationId, Guid fileId, Guid userId, bool isAdmin, CancellationToken cancellationToken = default)
    {
        var file = await _files.GetByIdAsync(fileId, cancellationToken);
        if (file is null || file.ApplicationId != applicationId)
        {
            return (FileNotFound, 404);
        }

        var application = await _applications.GetByIdWithCampAndOrganizerAsync(applicationId, cancellationToken);
        if (application is null)
        {
            return (ResourceAccess.ApplicationNotFound, 404);
        }

        var access = ResourceAccess.ForApplicationAsOrganizer(application, new Caller(userId, isAdmin, _team), AccessIntent.Write,
            "Nemáte oprávnění odebrat tento soubor.", FileNotFound);
        if (access.IsDenied)
        {
            return (access.Error, access.StatusCode);
        }

        _files.Remove(file);
        await _files.SaveChangesAsync(cancellationToken);

        // The file of a child's application does not stay on the disk: only after the row is gone, so a failed save never leaves a row without its file.
        await _storage.DeleteFileAsync(file.StoragePath, cancellationToken);
        return (null, 204);
    }

    public Task<(ApplicationFileResponse? Response, string? Error, int StatusCode)> AddFromInboxAsync(
        Guid applicationId, Guid organizerUserId, Guid sourceEmailId, string fileName, byte[] content, string? note,
        CancellationToken cancellationToken = default) =>
        StoreAsync(applicationId, fileName, content, ApplicationFileSource.InboundEmail, sourceEmailId, organizerUserId, note, showNote: true, cancellationToken);

    public async Task<(ApplicationFileResponse? Response, string? Error, int StatusCode)> AddByOrganizerAsync(
        Guid applicationId, Guid organizerUserId, bool isAdmin, string fileName, Stream content, string? note, CancellationToken cancellationToken = default)
    {
        var application = await _applications.GetByIdWithCampAndOrganizerAsync(applicationId, cancellationToken);
        if (application is null)
        {
            return (null, ResourceAccess.ApplicationNotFound, 404);
        }

        // A draft of a parent does not exist for the organizer (404); the admin reads the files but never adds one (D-050).
        var access = ResourceAccess.ForApplicationAsOrganizer(application, new Caller(organizerUserId, isAdmin, _team), AccessIntent.Write,
            "Nemáte oprávnění přidávat soubory k této přihlášce.");
        if (access.IsDenied)
        {
            return (null, access.Error, access.StatusCode);
        }

        if (note is { Length: > NoteMaxLength })
        {
            return (null, NoteTooLongError, 400);
        }

        var (bytes, readError, readStatus) = await ReadBoundedAsync(content, cancellationToken);
        if (bytes is null)
        {
            return (null, readError, readStatus);
        }

        return await StoreAsync(applicationId, SafeName(fileName), bytes, ApplicationFileSource.Organizer, null, organizerUserId, note, showNote: true, cancellationToken);
    }

    public async Task<(ApplicationFileResponse? Response, string? Error, int StatusCode)> AddByParentAsync(
        Guid applicationId, Guid parentUserId, bool isAdmin, string fileName, Stream content, CancellationToken cancellationToken = default)
    {
        var application = await _applications.GetByIdWithCampAndOrganizerAsync(applicationId, cancellationToken);
        if (application is null)
        {
            return (null, ResourceAccess.ApplicationNotFound, 404);
        }

        var access = ResourceAccess.ForApplicationWrite(application, new Caller(parentUserId, isAdmin), "Nemáte oprávnění přidávat soubory k této přihlášce.");
        if (access.IsDenied)
        {
            return (null, access.Error, access.StatusCode);
        }

        // The states of the parent's upload of a document (not a cancelled or rejected application) and one more: only a submitted application, the one the
        // organizer sees. A draft has no organizer to read the file, and a file of a draft would have to be cleaned up with every way a draft can go.
        if (application.SubmittedAt is null)
        {
            return (null, ParentDraftError, 400);
        }

        if (application.Status is ApplicationStatus.Cancelled or ApplicationStatus.Rejected)
        {
            return (null, ParentClosedApplicationError, 400);
        }

        if (await _files.CountBySourceAsync(applicationId, ApplicationFileSource.Parent, cancellationToken) >= MaxParentFilesPerApplication)
        {
            return (null, ParentFileLimitReached, 400);
        }

        var (bytes, readError, readStatus) = await ReadBoundedAsync(content, cancellationToken);
        if (bytes is null)
        {
            return (null, readError, readStatus);
        }

        return await StoreAsync(applicationId, SafeName(fileName), bytes, ApplicationFileSource.Parent, null, parentUserId, null, showNote: false, cancellationToken);
    }

    public async Task<(string? Error, int StatusCode)> DeleteByParentAsync(
        Guid applicationId, Guid fileId, Guid parentUserId, bool isAdmin, CancellationToken cancellationToken = default)
    {
        var file = await _files.GetByIdAsync(fileId, cancellationToken);
        if (file is null || file.ApplicationId != applicationId)
        {
            return (FileNotFound, 404);
        }

        var application = await _applications.GetByIdWithCampAndOrganizerAsync(applicationId, cancellationToken);
        if (application is null)
        {
            return (ResourceAccess.ApplicationNotFound, 404);
        }

        var access = ResourceAccess.ForApplicationWrite(application, new Caller(parentUserId, isAdmin), "Nemáte oprávnění odebrat tento soubor.");
        if (access.IsDenied)
        {
            return (access.Error, access.StatusCode);
        }

        // The parent takes back what he added; what the organizer saved or added is the organizer's.
        if (file.Source != ApplicationFileSource.Parent || file.UploadedByUserId != parentUserId)
        {
            return (ParentCannotDeleteError, 403);
        }

        _files.Remove(file);
        await _files.SaveChangesAsync(cancellationToken);
        await _storage.DeleteFileAsync(file.StoragePath, cancellationToken);
        return (null, 204);
    }

    // What is kept is checked here whoever adds it (the organizer from an e-mail or by hand, the parent): the type from the whitelist, the size, the content
    // against the extension. The decoded bytes are checked, never the size or the type the sender of an e-mail or the browser declared.
    private async Task<(ApplicationFileResponse? Response, string? Error, int StatusCode)> StoreAsync(
        Guid applicationId, string fileName, byte[] content, ApplicationFileSource source, Guid? sourceEmailId, Guid uploadedByUserId, string? note, bool showNote,
        CancellationToken cancellationToken)
    {
        var extension = DocumentFileTypes.Normalize(Path.GetExtension(fileName));
        if (content.Length == 0)
        {
            return (null, "Soubor je prázdný.", 400);
        }

        if (extension.Length == 0)
        {
            return (null, $"Soubor nemá příponu, nelze určit jeho typ. Povolené typy: {AllowedTypes}.", 400);
        }

        if (!ApplicationFileTypes.IsAllowed(extension))
        {
            return (null, $"Typ souboru '{extension}' není povolen. Povolené typy: {AllowedTypes}.", 400);
        }

        if (content.Length > ApplicationFileTypes.MaxSizeBytes)
        {
            return (null, $"Soubor překračuje maximální povolenou velikost {ApplicationFileTypes.MaxSizeMB} MB.", 400);
        }

        if (!ApplicationFileTypes.HasMatchingContent(extension, content))
        {
            return (null, $"Obsah souboru neodpovídá jeho příponě '{extension}'.", 400);
        }

        using var stream = new MemoryStream(content, writable: false);
        var (storagePath, storageError, storageStatus) = await _storage.UploadApplicationFileAsync(
            applicationId, fileName, stream, content.Length, cancellationToken);
        if (storagePath is null)
        {
            return (null, storageError, storageStatus);
        }

        var file = new ApplicationFile
        {
            Id = Guid.NewGuid(),
            ApplicationId = applicationId,
            FileName = fileName,
            ContentType = ApplicationFileTypes.ContentTypeOf(extension),
            Size = content.Length,
            StoragePath = storagePath,
            Source = source,
            SourceInboundEmailId = sourceEmailId,
            UploadedByUserId = uploadedByUserId,
            Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim(),
            CreatedAt = _timeProvider.GetUtcNow().UtcDateTime
        };

        try
        {
            await _files.AddAsync(file, cancellationToken);
            await _files.SaveChangesAsync(cancellationToken);
        }
        catch
        {
            // A file without a row would stay on the disk for good.
            await _storage.DeleteFileAsync(storagePath, CancellationToken.None);
            throw;
        }

        return (ToResponse(file, showNote), null, 201);
    }

    // A name the browser gave: only the last segment, no control characters, at most 255 characters (the same rules as the name of an attachment of an e-mail).
    private static string SafeName(string? fileName) => InboundFileNames.Sanitize(fileName, 1, null);

    // The upload is read up to the limit and not a byte more, whatever length the request declared.
    private static async Task<(byte[]? Content, string? Error, int StatusCode)> ReadBoundedAsync(Stream stream, CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = await stream.ReadAsync(chunk, cancellationToken)) > 0)
        {
            if (buffer.Length + read > ApplicationFileTypes.MaxSizeBytes)
            {
                return (null, $"Soubor překračuje maximální povolenou velikost {ApplicationFileTypes.MaxSizeMB} MB.", 400);
            }

            buffer.Write(chunk, 0, read);
        }

        return (buffer.ToArray(), null, 200);
    }

    private static string AllowedTypes => string.Join(", ", CustomFieldFileDefaults.AllowedFileTypes);

    // Only the organizer reads his own notes: the parent and the admin do not.
    private static bool SeesNotes(string userRole, bool isAdmin) =>
        !isAdmin && string.Equals(userRole, nameof(UserRole.Organizer), StringComparison.OrdinalIgnoreCase);

    private static ApplicationFileResponse ToResponse(ApplicationFile file, bool showNote) => new()
    {
        Id = file.Id,
        ApplicationId = file.ApplicationId,
        FileName = file.FileName,
        ContentType = file.ContentType,
        Size = file.Size,
        CreatedAt = file.CreatedAt,
        Source = file.Source,
        Note = showNote ? file.Note : null
    };
}
