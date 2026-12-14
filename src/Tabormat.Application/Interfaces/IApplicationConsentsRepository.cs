using Tabormat.Domain.Entities;

namespace Tabormat.Application.Interfaces;

public interface IApplicationConsentsRepository
{
    Task<ApplicationConsents?> GetByApplicationIdAsync(Guid applicationId, CancellationToken cancellationToken = default);
    Task<List<ApplicationConsents>> GetByApplicationIdsAsync(List<Guid> applicationIds, CancellationToken cancellationToken = default);
    Task<ApplicationConsents> AddAsync(ApplicationConsents consents, CancellationToken cancellationToken = default);
    Task SaveChangesAsync(CancellationToken cancellationToken = default);
}
