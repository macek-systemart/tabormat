using Tabormat.Shared.DTOs;

namespace Tabormat.Application.Interfaces;

public interface IOrganizerService
{
    Task<(OrganizerProfileResponse? Response, string? Error, int StatusCode)> GetOrganizerProfileAsync(
        Guid organizerId,
        Guid userId,
        bool isAdmin,
        CancellationToken cancellationToken = default);

    Task<(UpdateOrganizerResponse? Response, string? Error, int StatusCode)> UpdateOrganizerProfileAsync(
        Guid organizerId,
        Guid userId,
        bool isAdmin,
        UpdateOrganizerRequest request,
        CancellationToken cancellationToken = default);

    Task<(DashboardResponse? Response, string? Error, int StatusCode)> GetDashboardAsync(
        Guid organizerId,
        Guid userId,
        bool isAdmin,
        CancellationToken cancellationToken = default);
}
