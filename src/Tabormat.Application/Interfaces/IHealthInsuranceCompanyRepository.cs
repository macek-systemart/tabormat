using Tabormat.Domain.Entities;

namespace Tabormat.Application.Interfaces;

public interface IHealthInsuranceCompanyRepository
{
    Task<HealthInsuranceCompany?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);
    Task<List<HealthInsuranceCompany>> GetAllAsync(bool includeInactive = false, CancellationToken cancellationToken = default);
}
