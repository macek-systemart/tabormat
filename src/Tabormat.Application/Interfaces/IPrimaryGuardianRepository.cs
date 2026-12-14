using Tabormat.Domain.Entities;

namespace Tabormat.Application.Interfaces;

public interface IPrimaryGuardianRepository
{
    Task<PrimaryGuardian?> GetByApplicationIdAsync(Guid applicationId, CancellationToken cancellationToken = default);
    Task<List<PrimaryGuardian>> GetByApplicationIdsAsync(List<Guid> applicationIds, CancellationToken cancellationToken = default);
    Task<PrimaryGuardian> AddAsync(PrimaryGuardian guardian, CancellationToken cancellationToken = default);
    Task SaveChangesAsync(CancellationToken cancellationToken = default);
}
