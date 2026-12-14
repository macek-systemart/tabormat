using Tabormat.Shared.DTOs;

namespace Tabormat.Application.Interfaces;

public interface IParticipantQueryService
{
    Task<(PaginatedResponse<ParticipantListItemResponse>? Response, string? Error, int StatusCode)> GetParticipantsByCampIdAsync(
        Guid campId,
        Guid userId,
        bool isAdmin,
        string? status,
        DateTime? submittedFrom,
        DateTime? submittedTo,
        int? minAge,
        int? maxAge,
        bool? isPaid,
        int page,
        int pageSize,
        string sortBy,
        CancellationToken cancellationToken = default);

    Task<(PaginatedResponse<ParentApplicationListItemResponse>? Response, string? Error, int StatusCode)> GetParentApplicationsAsync(
        Guid parentUserId,
        string? status,
        Guid? campId,
        DateTime? submittedFrom,
        DateTime? submittedTo,
        int page,
        int pageSize,
        string sortBy,
        CancellationToken cancellationToken = default);

    Task<(ApplicationDetailResponse? Response, string? Error, int StatusCode)> GetApplicationDetailAsync(
        Guid applicationId,
        Guid userId,
        bool isAdmin,
        CancellationToken cancellationToken = default);

    Task<(List<ApplicationEmailLogResponse>? Response, string? Error, int StatusCode)> GetApplicationEmailLogsAsync(
        Guid applicationId,
        Guid userId,
        bool isAdmin,
        CancellationToken cancellationToken = default);
}
