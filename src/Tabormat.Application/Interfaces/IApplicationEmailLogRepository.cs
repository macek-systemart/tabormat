using Tabormat.Domain.Entities;

namespace Tabormat.Application.Interfaces;

public interface IApplicationEmailLogRepository
{
    Task<List<ApplicationEmailLog>> GetByApplicationIdAsync(Guid applicationId, CancellationToken cancellationToken = default);
    Task<ApplicationEmailLog> AddAsync(ApplicationEmailLog log, CancellationToken cancellationToken = default);
    Task SaveChangesAsync(CancellationToken cancellationToken = default);
}
