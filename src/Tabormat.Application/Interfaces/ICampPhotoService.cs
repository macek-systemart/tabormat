namespace Tabormat.Application.Interfaces;

public interface ICampPhotoService
{
    Task<(string? PhotoUrl, string? Error, int StatusCode)> UploadPhotoAsync(
        Guid campId,
        Guid userId,
        bool isAdmin,
        string fileName,
        Stream fileStream,
        long fileSizeBytes,
        CancellationToken cancellationToken = default);

    Task<(byte[]? FileBytes, string? ContentType, string? Error, int StatusCode)> GetPhotoAsync(
        Guid campId,
        CancellationToken cancellationToken = default);
}
