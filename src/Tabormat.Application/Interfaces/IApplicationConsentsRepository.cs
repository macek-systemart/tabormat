using Tabormat.Domain.Entities;

namespace Tabormat.Application.Interfaces;

public interface IApplicationConsentsRepository
{
    /// <summary>In a transaction, before loading any application or wording: serialize edits and submissions, pin the event and the legal texts.</summary>
    Task LockForParentAsync(Guid applicationId, Guid parentId, CancellationToken cancellationToken);
    Task<ApplicationConsents?> GetByApplicationIdAsync(Guid applicationId, CancellationToken cancellationToken = default);
    Task<List<ApplicationConsents>> GetByApplicationIdsAsync(List<Guid> applicationIds, CancellationToken cancellationToken = default);
    Task<ApplicationConsents> AddAsync(ApplicationConsents consents, CancellationToken cancellationToken = default);
    Task SaveChangesAsync(CancellationToken cancellationToken = default);
}
