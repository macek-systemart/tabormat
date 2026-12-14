using Tabormat.Application.Authorization;
using Tabormat.Application.Interfaces;
using Tabormat.Shared;
using Tabormat.Shared.Enums;

namespace Tabormat.Application.Services;

public class CampPhotoService : ICampPhotoService
{
    private readonly IFileStorageService _fileStorageService;
    private readonly ICampRepository _campRepository;
    private readonly TimeProvider _timeProvider;

    public CampPhotoService(
        IFileStorageService fileStorageService,
        ICampRepository campRepository,
        TimeProvider timeProvider)
    {
        _fileStorageService = fileStorageService;
        _campRepository = campRepository;
        _timeProvider = timeProvider;
    }

    public async Task<(string? PhotoUrl, string? Error, int StatusCode)> UploadPhotoAsync(
        Guid campId,
        Guid userId,
        bool isAdmin,
        string fileName,
        Stream fileStream,
        long fileSizeBytes,
        CancellationToken cancellationToken = default)
    {
        // Check if camp exists (with organizer for ownership check)
        var camp = await _campRepository.GetByIdWithOrganizerAsync(campId, cancellationToken);
        if (camp is null)
        {
            return (null, "Akce nenalezena.", 404);
        }

        // Check ownership - Admin bypasses ownership check
        var access = ResourceAccess.ForCamp(camp, new Caller(userId, isAdmin), AccessIntent.Write);
        if (access.IsDenied)
        {
            return (null, access.Error, access.StatusCode);
        }

        // Upload photo file
        var (filePath, error, statusCode) = await _fileStorageService.UploadCampPhotoAsync(
            campId, fileName, fileStream, fileSizeBytes, cancellationToken);

        if (filePath is null)
        {
            return (null, error, statusCode);
        }

        // Update camp's PhotoPath
        camp.PhotoPath = filePath;
        camp.UpdatedAt = _timeProvider.GetUtcNow().UtcDateTime;
        await _campRepository.SaveChangesAsync(cancellationToken);

        return ($"/api/camps/{campId}/photo", null, 200);
    }

    public async Task<(byte[]? FileBytes, string? ContentType, string? Error, int StatusCode)> GetPhotoAsync(
        Guid campId,
        CancellationToken cancellationToken = default)
    {
        var camp = await _campRepository.GetByIdAsync(campId, cancellationToken);
        if (camp is null)
        {
            return (null, null, "Akce nenalezena.", 404);
        }

        if (string.IsNullOrEmpty(camp.PhotoPath))
        {
            return (null, null, $"{EventTypeLabelService.GetNameCapitalized(camp.EventType, CzechCase.Nominative)} nemá fotku.", 404);
        }

        var (fileBytes, error, statusCode) = await _fileStorageService.GetFileAsync(camp.PhotoPath, cancellationToken);
        if (fileBytes is null)
        {
            return (null, null, error, statusCode);
        }

        var extension = Path.GetExtension(camp.PhotoPath)?.ToLowerInvariant();
        var contentType = extension switch
        {
            ".jpg" or ".jpeg" => "image/jpeg",
            ".png" => "image/png",
            _ => "application/octet-stream"
        };

        return (fileBytes, contentType, null, 200);
    }
}
