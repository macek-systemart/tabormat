using Tabormat.Shared.DTOs;

namespace Tabormat.Application.Interfaces;

public interface IApplicationLifecycleService
{
    Task<(CreateApplicationResponse? Response, string? Error, int StatusCode)> CreateApplicationAsync(
        Guid campId,
        Guid parentUserId,
        bool isAdmin,
        CancellationToken cancellationToken = default);

    Task<(SubmitApplicationResponse? Response, string? Error, int StatusCode)> SubmitApplicationAsync(
        Guid applicationId,
        Guid parentUserId,
        bool isAdmin = false,
        CancellationToken cancellationToken = default,
        Guid? confirmedChildProfileId = null);

    Task<(UpdateApplicationStatusResponse? Response, string? Error, int StatusCode)> UpdateApplicationStatusAsync(
        Guid applicationId,
        Guid organizerUserId,
        UpdateApplicationStatusRequest request,
        bool isAdmin = false,
        CancellationToken cancellationToken = default);

    Task<(CancelApplicationResponse? Response, string? Error, int StatusCode)> CancelApplicationAsync(
        Guid applicationId,
        Guid parentUserId,
        bool isAdmin = false,
        CancellationToken cancellationToken = default);

    Task<(BulkStatusChangeResponse? Response, string? Error, int StatusCode)> BulkChangeStatusAsync(
        Guid campId,
        Guid userId,
        bool isAdmin,
        BulkStatusChangeRequest request,
        CancellationToken cancellationToken = default);
}
