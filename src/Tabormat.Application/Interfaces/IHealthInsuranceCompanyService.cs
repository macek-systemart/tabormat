using Tabormat.Shared.DTOs;

namespace Tabormat.Application.Interfaces;

public interface IHealthInsuranceCompanyService
{
    Task<(List<HealthInsuranceCompanyResponse>? Response, string? Error, int StatusCode)> GetAllAsync(
        bool includeInactive,
        bool isAdmin,
        CancellationToken cancellationToken = default);
}
