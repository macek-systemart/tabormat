using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Application.Interfaces;

public interface ICampService
{
    Task<(PaginatedResponse<CampListItemResponse>? Response, string? Error, int StatusCode)> GetCampsByOrganizerIdAsync(
        Guid organizerId,
        Guid userId,
        bool isAdmin,
        int page,
        int pageSize,
        string sortBy,
        CancellationToken cancellationToken = default);

    Task<(PaginatedResponse<PublicCampListItemResponse>? Response, string? Error, int StatusCode)> GetPublicCampsAsync(
        string? search,
        int? minAge,
        int? maxAge,
        DateTime? dateFrom,
        DateTime? dateTo,
        string? location,
        int page,
        int pageSize,
        string sortBy,
        CancellationToken cancellationToken = default);

    Task<PaginatedResponse<PublicCampListItemResponse>> GetParentCampsAsync(
        Guid parentId, bool reserved, string? search, int? minAge, int? maxAge, DateTime? dateFrom, DateTime? dateTo,
        string? location, int page, int pageSize, string sortBy, CancellationToken cancellationToken = default);

    /// <summary>Distinct types of the events the public catalog offers (D-092), for the anonymous platform info.</summary>
    Task<List<EventType>> GetCatalogEventTypesAsync(CancellationToken cancellationToken = default);

    Task<(CreateCampResponse? Response, string? Error, int StatusCode)> CreateCampAsync(
        Guid userId,
        bool isAdmin,
        CreateCampRequest request,
        CancellationToken cancellationToken = default);

    Task<(UpdateCampResponse? Response, string? Error, int StatusCode)> UpdateCampAsync(
        Guid campId,
        Guid userId,
        bool isAdmin,
        UpdateCampRequest request,
        CancellationToken cancellationToken = default);

    Task<(ToggleRegistrationResponse? Response, string? Error, int StatusCode)> ToggleRegistrationAsync(
        Guid campId,
        Guid userId,
        bool isAdmin,
        ToggleRegistrationRequest request,
        CancellationToken cancellationToken = default);

    Task<(CampDetailResponse? Response, string? Error, int StatusCode)> GetCampDetailAsync(
        Guid campId,
        Guid? userId,
        bool isAdmin,
        CancellationToken cancellationToken = default);

    Task<(string? Error, int StatusCode)> DeleteCampAsync(
        Guid campId,
        Guid userId,
        bool isAdmin,
        CancellationToken cancellationToken = default);

    Task<(byte[]? PdfBytes, string? FileName, string? Error, int StatusCode)> GetCampPosterAsync(
        Guid campId,
        Guid userId,
        bool isAdmin,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// The conditions of opening the camp's registration and their state (B-027), read only: the owning organizer,
    /// the admin reads.
    /// </summary>
    Task<(RegistrationReadinessResponse? Response, string? Error, int StatusCode)> GetRegistrationReadinessAsync(
        Guid campId,
        Guid userId,
        bool isAdmin,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// The same conditions for a camp the organizer is creating (no camp yet): the camp form's last step shows what
    /// is missing (B-027).
    /// </summary>
    Task<(RegistrationReadinessResponse? Response, string? Error, int StatusCode)> GetNewCampRegistrationReadinessAsync(
        Guid organizerId,
        Guid userId,
        bool isAdmin,
        CancellationToken cancellationToken = default);
}
