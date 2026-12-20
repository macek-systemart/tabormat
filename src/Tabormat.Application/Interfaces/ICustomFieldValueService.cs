using Tabormat.Shared.DTOs;

namespace Tabormat.Application.Interfaces;

public interface ICustomFieldValueService
{
    Task<(UpdateCustomFieldValuesResponse? Response, string? Error, int StatusCode)> UpdateValuesAsync(
        Guid applicationId,
        Guid parentUserId,
        UpdateCustomFieldValuesRequest request,
        bool isAdmin = false,
        CancellationToken cancellationToken = default);

    Task<(UploadCustomFieldFileResponse? Response, string? Error, int StatusCode)> UploadFileAsync(
        Guid applicationId,
        Guid customFieldId,
        Guid parentUserId,
        string fileName,
        Stream fileStream,
        long fileSizeBytes,
        bool isAdmin = false,
        CancellationToken cancellationToken = default,
        Guid? draftProfileId = null,
        bool draftOnly = false);

    Task<(GetApplicationCustomFieldValuesResponse? Response, string? Error, int StatusCode)> GetValuesAsync(
        Guid applicationId,
        Guid userId,
        string userRole,
        bool isAdmin,
        CancellationToken cancellationToken = default);

    /// <summary>Soubor vlastního pole: rodič vlastník, pořadatel tábora (jen odeslané přihlášky) a admin.</summary>
    Task<(byte[]? FileBytes, string? FileName, string? ContentType, string? Error, int StatusCode)> GetFileAsync(
        Guid applicationId,
        Guid customFieldId,
        Guid userId,
        bool isAdmin,
        CancellationToken cancellationToken = default);
}
