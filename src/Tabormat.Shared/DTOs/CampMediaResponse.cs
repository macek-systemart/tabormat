namespace Tabormat.Shared.DTOs;

public sealed class CampMediaResponse
{
    public const int MaxPhotos = 10;
    public List<CampPhotoResponse> Photos { get; set; } = [];
    public string? CustomPosterUrl { get; set; }
    public bool IsPdf { get; set; }
}

public sealed class CampPhotoResponse
{
    public Guid Id { get; set; }
    public string Url { get; set; } = string.Empty;
    public bool IsCover { get; set; }
}
