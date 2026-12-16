using System.Buffers;
using System.Globalization;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Services;
using Tabormat.Application.Settings;
using Microsoft.Extensions.Options;

namespace Tabormat.Infrastructure.Services;

public class LocalFileStorageService : IFileStorageService
{
    private static readonly string[] _allowedExtensions = [".jpg", ".jpeg", ".png"];
    private readonly string _basePath;
    private readonly long _maxFileSizeBytes;

    public LocalFileStorageService(IOptions<FileStorageSettings> settings)
    {
        _basePath = settings.Value.BasePath;
        _maxFileSizeBytes = settings.Value.MaxFileSizeBytes;
    }

    public string[] AllowedImageExtensions => _allowedExtensions;

    public long MaxFileSizeBytes => _maxFileSizeBytes;

    public Task<(string? FilePath, string? Error, int StatusCode)> UploadLogoAsync(
        Guid organizerId,
        string fileName,
        Stream fileStream,
        long fileSizeBytes,
        CancellationToken cancellationToken = default) =>
        UploadImageAsync("logos", organizerId, "logo", UploadedImage.LogoMaxEdge, fileName, fileStream, fileSizeBytes, cancellationToken);

    public Task<(string? FilePath, string? Error, int StatusCode)> UploadCampPhotoAsync(
        Guid campId,
        string fileName,
        Stream fileStream,
        long fileSizeBytes,
        CancellationToken cancellationToken = default) =>
        UploadImageAsync("photos", campId, "photo", UploadedImage.PhotoMaxEdge, fileName, fileStream, fileSizeBytes, cancellationToken);

    /// <summary>
    /// The organizer logo and the camp photo: one image per owner under <c>{folder}/{ownerId}/{storedName}.{ext}</c>, served
    /// publicly. Everything is checked before the previous image is replaced, so a refused upload keeps it: name, size,
    /// extension, the content matching the extension (a PDF or HTML renamed to .png), and the image itself, which is stored
    /// decoded, scaled down to <paramref name="maxEdge"/> px on the longer edge and encoded again without metadata
    /// (<see cref="UploadedImage"/>, D-057, D-072).
    /// </summary>
    private async Task<(string? FilePath, string? Error, int StatusCode)> UploadImageAsync(
        string folder,
        Guid ownerId,
        string storedName,
        int maxEdge,
        string fileName,
        Stream fileStream,
        long fileSizeBytes,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return (null, "Název souboru je povinný.", 400);
        }

        if (fileStream is null || fileSizeBytes <= 0)
        {
            return (null, "Soubor je prázdný.", 400);
        }

        if (fileSizeBytes > _maxFileSizeBytes)
        {
            return (null, $"Soubor překračuje maximální povolenou velikost {_maxFileSizeBytes / (1024 * 1024)} MB.", 400);
        }

        var extension = Path.GetExtension(fileName)?.ToLowerInvariant();
        if (string.IsNullOrEmpty(extension) || !_allowedExtensions.Contains(extension))
        {
            return (null, $"Typ souboru není povolen. Povolené typy: {string.Join(", ", _allowedExtensions)}", 400);
        }

        if (!await DocumentFileTypes.HasMatchingSignatureAsync(fileStream, extension, cancellationToken))
        {
            return (null, $"Obsah souboru neodpovídá jeho příponě '{DocumentFileTypes.Normalize(extension)}'.", 400);
        }

        var (image, imageError) = await UploadedImage.ReencodeAsync(fileStream, asPng: extension == ".png", maxEdge, cancellationToken);
        if (image is null)
        {
            return (null, imageError, 400);
        }

        var ownerDirectory = Path.Combine(_basePath, folder, ownerId.ToString());
        Directory.CreateDirectory(ownerDirectory);

        // One image per owner: the previous one goes, also when it had another extension.
        foreach (var existingFile in Directory.GetFiles(ownerDirectory, $"{storedName}.*"))
        {
            File.Delete(existingFile);
        }

        var storedFileName = $"{storedName}{extension}";
        await File.WriteAllBytesAsync(Path.Combine(ownerDirectory, storedFileName), image, cancellationToken);

        return (Path.Combine(folder, ownerId.ToString(), storedFileName).Replace("\\", "/"), null, 200);
    }

    public async Task<(string? FilePath, string? Error, int StatusCode)> UploadApplicationDocumentAsync(
        Guid applicationId,
        Guid requiredDocumentId,
        string fileName,
        Stream fileStream,
        long fileSizeBytes,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return (null, "Název souboru je povinný.", 400);
        }

        if (fileStream is null || fileSizeBytes <= 0)
        {
            return (null, "Soubor je prázdný.", 400);
        }

        var extension = Path.GetExtension(fileName)?.ToLowerInvariant() ?? string.Empty;
        var documentDirectory = Path.Combine(_basePath, "documents", applicationId.ToString(), requiredDocumentId.ToString());
        Directory.CreateDirectory(documentDirectory);

        var storedFileName = $"{Guid.NewGuid()}{extension}";
        var filePath = Path.Combine(documentDirectory, storedFileName);

        using var fileStreamOutput = new FileStream(filePath, FileMode.Create, FileAccess.Write);
        await fileStream.CopyToAsync(fileStreamOutput, cancellationToken);

        var relativePath = Path.Combine("documents", applicationId.ToString(), requiredDocumentId.ToString(), storedFileName).Replace("\\", "/");
        return (relativePath, null, 200);
    }

    public async Task<(string? FilePath, string? Error, int StatusCode)> UploadInvoiceAsync(
        Guid applicationId,
        string fileName,
        Stream fileStream,
        long fileSizeBytes,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return (null, "Název souboru je povinný.", 400);
        }

        if (fileStream is null || fileSizeBytes <= 0)
        {
            return (null, "Soubor je prázdný.", 400);
        }

        var extension = Path.GetExtension(fileName)?.ToLowerInvariant() ?? string.Empty;
        var invoiceDirectory = Path.Combine(_basePath, "invoices", applicationId.ToString());
        Directory.CreateDirectory(invoiceDirectory);

        var storedFileName = $"{Guid.NewGuid()}{extension}";
        var filePath = Path.Combine(invoiceDirectory, storedFileName);

        using var fileStreamOutput = new FileStream(filePath, FileMode.Create, FileAccess.Write);
        await fileStream.CopyToAsync(fileStreamOutput, cancellationToken);

        var relativePath = Path.Combine("invoices", applicationId.ToString(), storedFileName).Replace("\\", "/");
        return (relativePath, null, 200);
    }

    public async Task<(string? FilePath, string? Error, int StatusCode)> UploadApplicationFileAsync(
        Guid applicationId,
        string fileName,
        Stream fileStream,
        long fileSizeBytes,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return (null, "Název souboru je povinný.", 400);
        }

        if (fileStream is null || fileSizeBytes <= 0)
        {
            return (null, "Soubor je prázdný.", 400);
        }

        var extension = Path.GetExtension(fileName)?.ToLowerInvariant() ?? string.Empty;
        var fileDirectory = Path.Combine(_basePath, "application-files", applicationId.ToString());
        Directory.CreateDirectory(fileDirectory);

        var storedFileName = $"{Guid.NewGuid()}{extension}";

        using (var fileStreamOutput = new FileStream(Path.Combine(fileDirectory, storedFileName), FileMode.Create, FileAccess.Write))
        {
            await fileStream.CopyToAsync(fileStreamOutput, cancellationToken);
        }

        return (Path.Combine("application-files", applicationId.ToString(), storedFileName).Replace("\\", "/"), null, 200);
    }

    public async Task<(string? FilePath, string? Error, int StatusCode)> UploadCustomFieldFileAsync(
        Guid applicationId,
        Guid customFieldId,
        string fileName,
        Stream fileStream,
        long fileSizeBytes,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return (null, "Název souboru je povinný.", 400);
        }

        if (fileStream is null || fileSizeBytes <= 0)
        {
            return (null, "Soubor je prázdný.", 400);
        }

        var extension = Path.GetExtension(fileName)?.ToLowerInvariant() ?? string.Empty;
        var fieldDirectory = Path.Combine(_basePath, "custom-fields", applicationId.ToString(), customFieldId.ToString());
        Directory.CreateDirectory(fieldDirectory);

        var storedFileName = $"{Guid.NewGuid()}{extension}";
        var filePath = Path.Combine(fieldDirectory, storedFileName);

        using var fileStreamOutput = new FileStream(filePath, FileMode.Create, FileAccess.Write);
        await fileStream.CopyToAsync(fileStreamOutput, cancellationToken);

        var relativePath = Path.Combine("custom-fields", applicationId.ToString(), customFieldId.ToString(), storedFileName).Replace("\\", "/");
        return (relativePath, null, 200);
    }

    public async Task<string> SaveRawInboundMailAsync(
        DateTime receivedAtUtc,
        ReadOnlySequence<byte> content,
        CancellationToken cancellationToken = default)
    {
        var relativePath = string.Create(
            CultureInfo.InvariantCulture, $"mail/raw/{receivedAtUtc:yyyy}/{receivedAtUtc:MM}/{Guid.NewGuid():N}.eml");
        var fullPath = ResolveInsideStorage(relativePath)
            ?? throw new InvalidOperationException("The path of an inbound message is outside the file storage.");
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);

        try
        {
            // CreateNew: a name is never reused, so this call can only ever delete a file it made itself.
            await using (var file = new FileStream(
                fullPath,
                new FileStreamOptions
                {
                    Mode = FileMode.CreateNew,
                    Access = FileAccess.Write,
                    Share = FileShare.None,
                    Options = FileOptions.Asynchronous,
                }))
            {
                foreach (var segment in content)
                {
                    await file.WriteAsync(segment, cancellationToken);
                }

                // The sender gets its 250 only after this (and the commit of the row): the bytes must be on the disk, not in a cache.
                await file.FlushAsync(cancellationToken);
                file.Flush(flushToDisk: true);
            }
        }
        catch
        {
            TryDelete(fullPath);
            throw;
        }

        return relativePath;
    }

    public Task<IReadOnlyList<StoredFileInfo>> ListRawInboundMailAsync(CancellationToken cancellationToken = default)
    {
        var root = Path.GetFullPath(_basePath);
        var rawRoot = Path.Combine(root, "mail", "raw");
        if (!Directory.Exists(rawRoot))
        {
            return Task.FromResult<IReadOnlyList<StoredFileInfo>>([]);
        }

        var files = new List<StoredFileInfo>();
        foreach (var fullPath in Directory.EnumerateFiles(rawRoot, "*.eml", SearchOption.AllDirectories))
        {
            cancellationToken.ThrowIfCancellationRequested();
            files.Add(new StoredFileInfo(
                Path.GetRelativePath(root, fullPath).Replace(Path.DirectorySeparatorChar, '/'),
                File.GetLastWriteTimeUtc(fullPath)));
        }

        return Task.FromResult<IReadOnlyList<StoredFileInfo>>(files);
    }

    private static void TryDelete(string fullPath)
    {
        try
        {
            File.Delete(fullPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The original failure is the one that matters; a leftover is only an orphan file.
        }
    }

    public async Task<(byte[]? FileBytes, string? Error, int StatusCode)> GetFileAsync(
        string relativePath,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(relativePath))
        {
            return (null, "Cesta k souboru je povinná.", 400);
        }

        var fullPath = ResolveInsideStorage(relativePath);
        if (fullPath is null || !File.Exists(fullPath))
        {
            return (null, "Soubor nebyl nalezen.", 404);
        }

        var bytes = await File.ReadAllBytesAsync(fullPath, cancellationToken);
        return (bytes, null, 200);
    }

    public Task<(Stream? Stream, string? Error, int StatusCode)> OpenFileAsync(
        string relativePath,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(relativePath))
        {
            return Task.FromResult<(Stream?, string?, int)>((null, "Cesta k souboru je povinná.", 400));
        }

        var fullPath = ResolveInsideStorage(relativePath);
        if (fullPath is null || !File.Exists(fullPath))
        {
            return Task.FromResult<(Stream?, string?, int)>((null, "Soubor nebyl nalezen.", 404));
        }

        try
        {
            // Delete is shared: the retention or the delete of a message may remove the file while a download of it is running.
            var stream = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            return Task.FromResult<(Stream?, string?, int)>((stream, null, 200));
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            // Gone between the check and the open.
            return Task.FromResult<(Stream?, string?, int)>((null, "Soubor nebyl nalezen.", 404));
        }
    }

    public Task<bool> DeleteFileAsync(string filePath, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            return Task.FromResult(false);
        }

        var fullPath = ResolveInsideStorage(filePath);
        if (fullPath is not null && File.Exists(fullPath))
        {
            File.Delete(fullPath);
            return Task.FromResult(true);
        }

        return Task.FromResult(false);
    }

    public void DeleteApplicationFolders(Guid applicationId)
    {
        foreach (var folder in new[] { "documents", "invoices", "application-files", "custom-fields" })
        {
            var directory = new DirectoryInfo(Path.Combine(_basePath, folder, applicationId.ToString()));
            if (directory.Exists)
            {
                directory.Delete(recursive: true);
            }
        }
    }

    /// <summary>
    /// Plná cesta uloženého souboru, nebo <c>null</c>, když by relativní cesta (<c>..</c>, absolutní cesta) vedla mimo
    /// úložiště. Cesty dnes generuje jen server; tohle je obrana do hloubky pro čtení i mazání.
    /// </summary>
    private string? ResolveInsideStorage(string relativePath)
    {
        var root = Path.GetFullPath(_basePath);
        var rootWithSeparator = Path.EndsInDirectorySeparator(root) ? root : root + Path.DirectorySeparatorChar;
        var fullPath = Path.GetFullPath(Path.Combine(root, relativePath));
        return fullPath.StartsWith(rootWithSeparator, StringComparison.Ordinal) ? fullPath : null;
    }
}
