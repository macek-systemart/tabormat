using Tabormat.Shared.DTOs;

namespace Tabormat.Application.Interfaces;

public interface IGuardianService
{
    Task<(UpsertGuardiansResponse? Response, string? Error, int StatusCode)> UpsertGuardiansAsync(
        Guid applicationId,
        Guid parentUserId,
        string parentUserEmail,
        UpsertGuardiansRequest request,
        bool isAdmin = false,
        CancellationToken cancellationToken = default);

    Task<(GetGuardiansResponse? Response, string? Error, int StatusCode)> GetGuardiansAsync(
        Guid applicationId,
        Guid userId,
        string userRole,
        bool isAdmin,
        CancellationToken cancellationToken = default);
}
