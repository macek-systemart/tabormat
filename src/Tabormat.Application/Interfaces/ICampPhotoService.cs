using Tabormat.Application.Authorization;
using Tabormat.Shared.DTOs;

namespace Tabormat.Application.Interfaces;

public enum CampMediaChange { UploadCover, AddPhoto, ReplacePhoto, SetCover, RemovePhoto, UploadPoster, RemovePoster }

public sealed record CampMediaUpload(string FileName, Stream Stream, long Size);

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

    Task<(CampMediaResponse? Media, string? Error, int StatusCode)> ChangeAsync(
        Guid campId, Caller caller, CampMediaChange change, Guid? photoId, CampMediaUpload? file, CancellationToken cancellationToken);

    Task<(byte[]? FileBytes, string? ContentType, string? Error, int StatusCode)> GetPhotoAsync(
        Guid campId, CancellationToken cancellationToken = default, Guid? photoId = null, bool poster = false);
}
