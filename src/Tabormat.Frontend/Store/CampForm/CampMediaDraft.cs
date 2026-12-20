using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Services;
using Tabormat.Shared.DTOs;

namespace Tabormat.Frontend.Store.CampForm;

// Page-local: keep the bytes across wizard steps, never an IBrowserFile whose input has gone away.
public sealed class CampMediaDraft
{
    public sealed class Item
    {
        public Guid? Id { get; set; }
        public string? Url { get; set; }
        public bool Pdf { get; set; }
        public BufferedFile? File { get; set; }
        public string? Preview { get; set; }
        public bool Removed { get; set; }
        public string? Error { get; set; }
        public bool Pending => Removed || File is not null;
    }

    public List<Item> Photos { get; } = [];
    public Item Poster { get; } = new();
    public Item? Cover { get; set; }
    public Guid? CreatedCampId { get; set; }
    public bool Busy { get; set; }
    public IEnumerable<Item> VisiblePhotos => Photos.Where(p => !p.Removed);
    public IEnumerable<Item> Failed => Photos.Append(Poster).Where(p => p.Error is not null);
    public bool HasChanges => Photos.Append(Poster).Any(p => p.Pending) || Cover?.Id != _savedCover;
    private Guid? _savedCover;

    public CampMediaDraft(CampMediaResponse? media = null)
    {
        if (media is null) return;
        foreach (var photo in media.Photos)
        {
            var item = new Item { Id = photo.Id, Url = photo.Url };
            Photos.Add(item);
            if (photo.IsCover) Cover = item;
        }
        _savedCover = Cover?.Id;
        Poster.Url = media.CustomPosterUrl;
        Poster.Pdf = media.IsPdf;
    }

    public void Remove(Item item)
    {
        var next = Photos.Skip(Photos.IndexOf(item) + 1).FirstOrDefault(p => !p.Removed);
        item.Error = null;
        item.File = null;
        item.Preview = null;
        item.Removed = item.Url is not null;
        if (!item.Removed) Photos.Remove(item);
        if (Cover == item) Cover = next ?? VisiblePhotos.FirstOrDefault();
    }

    // A success is final even when another upload fails. Only an explicit retry resends a refused file.
    public async Task<bool> SaveAsync(ITabormatApiClient api, Guid campId, Item? retry = null)
    {
        var succeeded = true;
        if (retry is not null) retry.Error = null;
        var selectCover = Cover is not null && (Cover.Id is null || Cover.Id != _savedCover);
        var changes = Photos.Append(Poster).Where(p => p.Pending && p.Error is null && (retry is null || p == retry))
            .OrderByDescending(p => p.Removed).ToList();
        foreach (var item in changes)
        {
            try
            {
                using var upload = item.File is { } file ? new FileParameter(new MemoryStream(file.Data), file.FileName, file.ContentType) : null;
                CampMediaResponse media;
                if (item == Poster)
                {
                    media = item.Removed ? await api.RemoveCustomPosterAsync(campId) : await api.UploadCustomPosterAsync(campId, upload!);
                    item.Url = media.CustomPosterUrl;
                    item.Pdf = media.IsPdf;
                }
                else if (item.Removed)
                {
                    media = await api.RemoveGalleryPhotoAsync(campId, item.Id!.Value);
                    Photos.Remove(item);
                }
                else
                {
                    media = item.Id is Guid id ? await api.ReplaceGalleryPhotoAsync(campId, id, upload!) : await api.AddGalleryPhotoAsync(campId, upload!);
                    item.Id ??= media.Photos.Last().Id;
                    item.Url = media.Photos.Single(p => p.Id == item.Id).Url;
                }
                _savedCover = media.Photos.FirstOrDefault(p => p.IsCover)?.Id;
                item.Removed = false;
                item.File = null;
                item.Preview = null;
            }
            catch (Exception ex)
            {
                item.Error = FileUploadService.GetUploadErrorMessage(ex);
                succeeded = false;
            }
        }

        if (!selectCover && _savedCover is not null)
            Cover = Photos.FirstOrDefault(p => p.Id == _savedCover);
        if (selectCover && Cover is { Id: Guid coverId, Error: null } && coverId != _savedCover && (retry is null || retry == Cover))
        {
            try
            {
                await api.SetGalleryCoverAsync(campId, coverId);
                _savedCover = coverId;
            }
            catch (Exception ex)
            {
                Cover.Error = ApiServerError.MessageOr(ex, "Titulní fotku se nepodařilo nastavit.");
                succeeded = false;
            }
        }
        return succeeded;
    }
}
