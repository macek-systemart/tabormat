using Microsoft.AspNetCore.Components.Forms;
using Tabormat.Frontend.Services;

namespace Tabormat.Frontend.Tests.TestDoubles;

/// <summary>
/// <see cref="IFileDownloadService"/> that records the requested URL and fallback file name; optionally throws
/// (<see cref="ShouldThrow"/>) or keeps a GET download pending (<see cref="PendingDownload"/>).
/// </summary>
public sealed class FakeFileDownloadService : IFileDownloadService
{
    public string? LastUrl { get; private set; }
    public string? LastFallbackFileName { get; private set; }
    public object? LastBody { get; private set; }
    public int DownloadCount { get; private set; }
    public Exception? ShouldThrow { get; set; }

    /// <summary>When set, DownloadFileAsync completes only together with this task (a download in progress).</summary>
    public TaskCompletionSource<bool>? PendingDownload { get; set; }

    public Task<bool> DownloadFileAsync(string url, string fallbackFileName, CancellationToken cancellationToken = default)
    {
        Record(url, fallbackFileName, null);
        return PendingDownload?.Task ?? Task.FromResult(true);
    }

    public Task<bool> DownloadFilePostAsync<TBody>(string url, TBody body, string fallbackFileName, CancellationToken cancellationToken = default)
    {
        Record(url, fallbackFileName, body);
        return Task.FromResult(true);
    }

    private void Record(string url, string fallbackFileName, object? body)
    {
        DownloadCount++;
        LastUrl = url;
        LastFallbackFileName = fallbackFileName;
        LastBody = body;
        if (ShouldThrow != null)
        {
            throw ShouldThrow;
        }
    }
}

/// <summary><see cref="IFileUploadService"/> that records logo and camp photo uploads and returns preset results.</summary>
public sealed class FakeFileUploadService : IFileUploadService
{
    public FileUploadResult UploadLogoResult { get; set; } = new() { Success = true };
    public Guid? LastUploadLogoOrganizerId { get; private set; }
    public IBrowserFile? LastUploadLogoFile { get; private set; }
    public byte[]? LastUploadLogoData { get; private set; }
    public int UploadLogoCount { get; private set; }

    public FileUploadResult UploadCampPhotoResult { get; set; } = new() { Success = true };
    public Guid? LastUploadCampPhotoCampId { get; private set; }
    public IBrowserFile? LastUploadCampPhotoFile { get; private set; }
    public int UploadCampPhotoCount { get; private set; }

    public Task<FileUploadResult> UploadLogoAsync(Guid organizerId, IBrowserFile file)
    {
        LastUploadLogoOrganizerId = organizerId;
        LastUploadLogoFile = file;
        UploadLogoCount++;
        return Task.FromResult(UploadLogoResult);
    }

    public Task<FileUploadResult> UploadLogoAsync(Guid organizerId, byte[] data, string fileName, string contentType)
    {
        LastUploadLogoOrganizerId = organizerId;
        LastUploadLogoData = data;
        UploadLogoCount++;
        return Task.FromResult(UploadLogoResult);
    }

    public Task<FileUploadResult> UploadCampPhotoAsync(Guid campId, IBrowserFile file)
    {
        LastUploadCampPhotoCampId = campId;
        LastUploadCampPhotoFile = file;
        UploadCampPhotoCount++;
        return Task.FromResult(UploadCampPhotoResult);
    }

    public Task<FileUploadResult> UploadCampPhotoAsync(Guid campId, byte[] data, string fileName, string contentType)
    {
        LastUploadCampPhotoCampId = campId;
        return Task.FromResult(UploadCampPhotoResult);
    }

    public string? ValidateFile(IBrowserFile file, FileUploadType uploadType) => null;
}
