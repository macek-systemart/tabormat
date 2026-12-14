using Tabormat.Shared.DTOs;

namespace Tabormat.Application.Interfaces;

public interface ICampRequiredDocumentService
{
    Task<(RequiredDocumentResponse? Response, string? Error, int StatusCode)> CreateAsync(
        Guid campId,
        Guid userId,
        bool isAdmin,
        CreateRequiredDocumentRequest request,
        CancellationToken cancellationToken = default);

    Task<(List<RequiredDocumentResponse>? Response, string? Error, int StatusCode)> GetByCampIdAsync(
        Guid campId,
        Guid userId,
        bool isAdmin,
        CancellationToken cancellationToken = default);

    Task<(RequiredDocumentResponse? Response, string? Error, int StatusCode)> UpdateAsync(
        Guid campId,
        Guid documentId,
        Guid userId,
        bool isAdmin,
        UpdateRequiredDocumentRequest request,
        CancellationToken cancellationToken = default);

    Task<(string? Error, int StatusCode)> DeleteAsync(
        Guid campId,
        Guid documentId,
        Guid userId,
        bool isAdmin,
        CancellationToken cancellationToken = default);

    /// <summary>The settings of the documents of an event; the owner and the admin read.</summary>
    Task<(CampDocumentSettingsResponse? Response, string? Error, int StatusCode)> GetSettingsAsync(
        Guid campId,
        Guid userId,
        bool isAdmin,
        CancellationToken cancellationToken = default);

    /// <summary>The owner changes the settings of the documents of an event; the admin does not write (D-050).</summary>
    Task<(CampDocumentSettingsResponse? Response, string? Error, int StatusCode)> UpdateSettingsAsync(
        Guid campId,
        Guid userId,
        bool isAdmin,
        UpdateCampDocumentSettingsRequest request,
        CancellationToken cancellationToken = default);
}
