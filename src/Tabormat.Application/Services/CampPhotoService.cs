using Tabormat.Application.Authorization;
using Tabormat.Application.Interfaces;
using Tabormat.Domain.Entities;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Application.Services;

public class CampPhotoService(IFileStorageService storage, ICampRepository camps, TimeProvider time, TeamAccess? team = null) : ICampPhotoService
{
    internal static CampMediaResponse Describe(Camp camp)
    {
        var root = $"/api/camps/{camp.Id}";
        var version = $"?v={camp.UpdatedAt.Ticks}";
        return new CampMediaResponse
        {
            Photos = camp.Photos.OrderBy(p => p.SortOrder).Select(p => new CampPhotoResponse
            {
                Id = p.Id,
                Url = $"{root}/photos/{p.Id}{version}",
                IsCover = p.FilePath == camp.PhotoPath
            }).ToList(),
            CustomPosterUrl = camp.CustomPosterPath is null ? null : $"{root}/custom-poster{version}",
            IsPdf = Path.GetExtension(camp.CustomPosterPath) == ".pdf"
        };
    }

    // Preserve POST /photo: replace the current cover, never append a second cover.
    public async Task<(string? PhotoUrl, string? Error, int StatusCode)> UploadPhotoAsync(
        Guid campId, Guid userId, bool isAdmin, string fileName, Stream fileStream, long fileSizeBytes,
        CancellationToken cancellationToken = default)
    {
        var (media, error, status) = await ChangeAsync(campId, new Caller(userId, isAdmin), CampMediaChange.UploadCover,
            null, new CampMediaUpload(fileName, fileStream, fileSizeBytes), cancellationToken);
        return (media is null ? null : $"/api/camps/{campId}/photo", error, status);
    }

    public async Task<(CampMediaResponse? Media, string? Error, int StatusCode)> ChangeAsync(
        Guid campId, Caller caller, CampMediaChange change, Guid? photoId, CampMediaUpload? file, CancellationToken cancellationToken)
    {
        (CampMediaResponse? Media, string? Error, int StatusCode) result = (null, "Akce nenalezena.", 404);
        string? newPath = null;
        string? oldPath = null;
        var poster = change is CampMediaChange.UploadPoster or CampMediaChange.RemovePoster;
        try
        {
            await camps.ExecuteWithMediaLockAsync(campId, async camp =>
            {
                if (camp is null || camp.DeletedAt.HasValue)
                    return;
                var access = ResourceAccess.ForCampWork(camp, caller with { Team = team ?? caller.Team }, AccessIntent.Write);
                if (access.IsDenied)
                {
                    result = (null, access.Error, access.StatusCode);
                    return;
                }

                if (change is CampMediaChange.AddPhoto or CampMediaChange.ReplacePhoto or CampMediaChange.UploadCover or CampMediaChange.UploadPoster
                    && file is not { Size: > 0 })
                {
                    result = (null, "Nebyl poskytnut žádný soubor.", 400);
                    return;
                }

                var photo = change == CampMediaChange.UploadCover
                    ? camp.Photos.SingleOrDefault(p => p.FilePath == camp.PhotoPath)
                    : camp.Photos.SingleOrDefault(p => p.Id == photoId);
                if (photo is null && change is CampMediaChange.ReplacePhoto or CampMediaChange.RemovePhoto or CampMediaChange.SetCover)
                {
                    result = (null, "Fotka nenalezena.", 404);
                    return;
                }
                if (change == CampMediaChange.RemovePoster && camp.CustomPosterPath is null)
                {
                    result = (null, "Plakát nenalezen.", 404);
                    return;
                }
                if (!poster && photo is null && camp.Photos.Count >= CampMediaResponse.MaxPhotos)
                {
                    result = (null, $"K akci lze přidat nejvýš {CampMediaResponse.MaxPhotos} fotek.", 400);
                    return;
                }

                if (file is not null)
                {
                    var upload = poster
                        ? await storage.UploadCustomPosterAsync(campId, file.FileName, file.Stream, file.Size, cancellationToken)
                        : await storage.UploadCampPhotoAsync(campId, file.FileName, file.Stream, file.Size, cancellationToken);
                    if (upload.FilePath is null)
                    {
                        result = (null, upload.Error, upload.StatusCode);
                        return;
                    }
                    newPath = upload.FilePath;
                }

                if (poster)
                {
                    oldPath = camp.CustomPosterPath;
                    camp.CustomPosterPath = newPath;
                }
                else if (change == CampMediaChange.SetCover)
                {
                    camp.PhotoPath = photo!.FilePath;
                }
                else if (change == CampMediaChange.RemovePhoto)
                {
                    oldPath = photo!.FilePath;
                    camp.Photos.Remove(photo);
                    if (camp.PhotoPath == oldPath)
                        camp.PhotoPath = (camp.Photos.Where(p => p.SortOrder > photo.SortOrder).MinBy(p => p.SortOrder)
                            ?? camp.Photos.MinBy(p => p.SortOrder))?.FilePath;
                }
                else if (photo is not null)
                {
                    oldPath = photo.FilePath;
                    photo.FilePath = newPath!;
                    if (camp.PhotoPath == oldPath)
                        camp.PhotoPath = newPath;
                }
                else
                {
                    var order = (camp.Photos.Max(p => (int?)p.SortOrder) ?? -1) + 1;
                    camp.Photos.Add(new CampPhoto { CampId = campId, SortOrder = order, FilePath = newPath! });
                    if (camp.Photos.Count == 1)
                        camp.PhotoPath = newPath;
                }

                camp.UpdatedAt = time.GetUtcNow().UtcDateTime;
                await camps.SaveChangesAsync(cancellationToken);
                result = (Describe(camp), null, 200);
            }, cancellationToken);
        }
        catch
        {
            await DiscardAsync(campId, newPath, poster);
            throw;
        }
        await DiscardAsync(campId, oldPath, poster);
        return result;
    }

    internal static bool BelongsToCamp(Guid campId, string path, bool poster) =>
        path == $"{(poster ? "posters" : "photos")}/{campId}/{Path.GetFileName(path)}" && !path.Contains('\\');

    private async Task DiscardAsync(Guid campId, string? path, bool poster)
    {
        if (path is null || !BelongsToCamp(campId, path, poster))
            return;
        try
        {
            await storage.DeleteFileAsync(path, CancellationToken.None);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // An orphan is not addressable via the API. Do not retry an already committed upload.
        }
    }

    public async Task<(byte[]? FileBytes, string? ContentType, string? Error, int StatusCode)> GetPhotoAsync(
        Guid campId, CancellationToken cancellationToken = default, Guid? photoId = null, bool poster = false)
    {
        var camp = await camps.GetByIdAsync(campId, cancellationToken);
        if (camp is null || camp.DeletedAt.HasValue)
            return (null, null, "Akce nenalezena.", 404);

        var path = poster ? camp.CustomPosterPath : camp.PhotoPath;
        if (photoId.HasValue)
        {
            await camps.LoadPhotosAsync(camp, cancellationToken);
            path = camp.Photos.SingleOrDefault(p => p.Id == photoId)?.FilePath;
        }
        if (string.IsNullOrEmpty(path) || !BelongsToCamp(campId, path, poster))
        {
            var message = poster ? "Plakát nenalezen." : photoId.HasValue ? "Fotka nenalezena."
                : $"{EventTypeLabelService.GetNameCapitalized(camp.EventType, CzechCase.Nominative)} nemá fotku.";
            return (null, null, message, 404);
        }

        var (bytes, error, status) = await storage.GetFileAsync(path, cancellationToken);
        var contentType = DocumentFileTypes.ContentTypeOf(Path.GetExtension(path));
        return (bytes, bytes is null ? null : contentType, error, status);
    }
}
