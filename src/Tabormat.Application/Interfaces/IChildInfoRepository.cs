using Tabormat.Domain.Entities;

namespace Tabormat.Application.Interfaces;

public interface IChildInfoRepository
{
    Task<ChildInfo?> GetByApplicationIdAsync(Guid applicationId, CancellationToken cancellationToken = default);
    Task<List<ChildInfo>> GetByApplicationIdsAsync(List<Guid> applicationIds, CancellationToken cancellationToken = default);
    Task<ChildInfo> AddAsync(ChildInfo childInfo, CancellationToken cancellationToken = default);
    Task SaveChangesAsync(CancellationToken cancellationToken = default);
}
