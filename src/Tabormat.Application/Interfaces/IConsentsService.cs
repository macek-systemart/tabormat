using Tabormat.Shared.DTOs;

namespace Tabormat.Application.Interfaces;

public interface IConsentsService
{
    Task<(GetConsentsResponse? Response, string? Error, int StatusCode)> GetConsentsAsync(
        Guid applicationId,
        Guid userId,
        string userRole,
        bool isAdmin,
        CancellationToken cancellationToken = default);

    Task<(UpsertConsentsResponse? Response, string? Error, int StatusCode)> UpsertConsentsAsync(
        Guid applicationId,
        Guid parentUserId,
        UpsertConsentsRequest request,
        bool isAdmin = false,
        CancellationToken cancellationToken = default);
}
