namespace Tabormat.Application.Interfaces;

public interface ILogoService
{
    Task<(string? LogoUrl, string? Error, int StatusCode)> UploadLogoAsync(
        Guid organizerId,
        Guid userId,
        bool isAdmin,
        string fileName,
        Stream fileStream,
        long fileSizeBytes,
        CancellationToken cancellationToken = default);

    Task<(byte[]? FileBytes, string? ContentType, string? Error, int StatusCode)> GetLogoAsync(
        Guid organizerId,
        CancellationToken cancellationToken = default);
}
