using Tabormat.Shared.DTOs;

namespace Tabormat.Application.Interfaces;

public interface ICampEmailTemplateService
{
    Task<(List<CampEmailTemplateListResponse>? Response, string? Error, int StatusCode)> GetAllAsync(
        Guid campId,
        Guid userId,
        bool isAdmin,
        CancellationToken cancellationToken = default);

    Task<(CampEmailTemplateDetailResponse? Response, string? Error, int StatusCode)> GetByCodeAsync(
        Guid campId,
        string templateCode,
        Guid userId,
        bool isAdmin,
        CancellationToken cancellationToken = default);

    Task<(CampEmailTemplateDetailResponse? Response, string? Error, int StatusCode)> UpsertAsync(
        Guid campId,
        string templateCode,
        Guid userId,
        bool isAdmin,
        UpsertCampEmailTemplateRequest request,
        CancellationToken cancellationToken = default);

    Task<(string? Error, int StatusCode)> DeleteAsync(
        Guid campId,
        string templateCode,
        Guid userId,
        bool isAdmin,
        CancellationToken cancellationToken = default);

    /// <summary>Preview of a template; without <paramref name="applicationId"/> it renders the camp's sample data.</summary>
    Task<(RenderedEmailResponse? Response, string? Error, int StatusCode)> GetPreviewAsync(
        Guid campId,
        string templateCode,
        Guid? applicationId,
        Guid userId,
        bool isAdmin,
        CancellationToken cancellationToken = default);
}
