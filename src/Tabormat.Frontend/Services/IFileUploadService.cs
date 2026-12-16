using Microsoft.AspNetCore.Components.Forms;

namespace Tabormat.Frontend.Services;

public class FileUploadResult
{
    public bool Success { get; set; }
    public string? Url { get; set; }
    public string? ErrorMessage { get; set; }
}

public interface IFileUploadService
{
    Task<FileUploadResult> UploadLogoAsync(Guid organizerId, IBrowserFile file);
    Task<FileUploadResult> UploadLogoAsync(Guid organizerId, byte[] data, string fileName, string contentType);
    Task<FileUploadResult> UploadCampPhotoAsync(Guid campId, IBrowserFile file);
    Task<FileUploadResult> UploadCampPhotoAsync(Guid campId, byte[] data, string fileName, string contentType);

    string? ValidateFile(IBrowserFile file, FileUploadType uploadType);
}

public enum FileUploadType
{
    Logo,
    CampPhoto
}
