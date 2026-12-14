using Tabormat.Shared.DTOs;

namespace Tabormat.Application.Interfaces;

public interface IOrganizerBillingService
{
    Task<(BillingInfoResponse? Response, string? Error, int StatusCode)> UpdateBillingInfoAsync(
        Guid organizerId,
        Guid userId,
        bool isAdmin,
        UpdateBillingInfoRequest request,
        CancellationToken cancellationToken = default);
}
