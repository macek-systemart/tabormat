using Tabormat.Domain.Entities;

namespace Tabormat.Application.Interfaces;

public interface ISecondaryGuardianRepository
{
    Task<SecondaryGuardian?> GetByApplicationIdAsync(Guid applicationId, CancellationToken cancellationToken = default);
    Task<List<SecondaryGuardian>> GetByApplicationIdsAsync(List<Guid> applicationIds, CancellationToken cancellationToken = default);
    Task<SecondaryGuardian> AddAsync(SecondaryGuardian guardian, CancellationToken cancellationToken = default);
    Task SaveChangesAsync(CancellationToken cancellationToken = default);
}
