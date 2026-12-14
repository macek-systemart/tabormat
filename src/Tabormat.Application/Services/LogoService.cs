using Tabormat.Application.Authorization;
using Tabormat.Application.Interfaces;

namespace Tabormat.Application.Services;

public class LogoService : ILogoService
{
    private readonly IFileStorageService _fileStorageService;
    private readonly IOrganizerRepository _organizerRepository;
    private readonly TimeProvider _timeProvider;

    public LogoService(
        IFileStorageService fileStorageService,
        IOrganizerRepository organizerRepository,
        TimeProvider timeProvider)
    {
        _fileStorageService = fileStorageService;
        _organizerRepository = organizerRepository;
        _timeProvider = timeProvider;
    }

    public async Task<(string? LogoUrl, string? Error, int StatusCode)> UploadLogoAsync(
        Guid organizerId,
        Guid userId,
        bool isAdmin,
        string fileName,
        Stream fileStream,
        long fileSizeBytes,
        CancellationToken cancellationToken = default)
    {
        // Check if organizer exists
        var organizer = await _organizerRepository.GetByIdAsync(organizerId, cancellationToken);
        if (organizer is null)
        {
            return (null, "Pořadatel nenalezen.", 404);
        }

        // Check ownership - Admin bypasses ownership check
        var access = ResourceAccess.ForOrganizer(organizer, new Caller(userId, isAdmin), AccessIntent.Write);
        if (access.IsDenied)
        {
            return (null, access.Error, access.StatusCode);
        }

        // Upload logo file
        var (filePath, error, statusCode) = await _fileStorageService.UploadLogoAsync(
            organizerId, fileName, fileStream, fileSizeBytes, cancellationToken);

        if (filePath is null)
        {
            return (null, error, statusCode);
        }

        // Update organizer's LogoPath
        organizer.LogoPath = filePath;
        organizer.UpdatedAt = _timeProvider.GetUtcNow().UtcDateTime;
        await _organizerRepository.SaveChangesAsync(cancellationToken);

        return ($"/api/organizers/{organizerId}/logo", null, 200);
    }

    public async Task<(byte[]? FileBytes, string? ContentType, string? Error, int StatusCode)> GetLogoAsync(
        Guid organizerId,
        CancellationToken cancellationToken = default)
    {
        var organizer = await _organizerRepository.GetByIdAsync(organizerId, cancellationToken);
        if (organizer is null)
        {
            return (null, null, "Pořadatel nenalezen.", 404);
        }

        if (string.IsNullOrEmpty(organizer.LogoPath))
        {
            return (null, null, "Pořadatel nemá logo.", 404);
        }

        var (fileBytes, error, statusCode) = await _fileStorageService.GetFileAsync(organizer.LogoPath, cancellationToken);
        if (fileBytes is null)
        {
            return (null, null, error, statusCode);
        }

        var extension = Path.GetExtension(organizer.LogoPath)?.ToLowerInvariant();
        var contentType = extension switch
        {
            ".jpg" or ".jpeg" => "image/jpeg",
            ".png" => "image/png",
            _ => "application/octet-stream"
        };

        return (fileBytes, contentType, null, 200);
    }
}
