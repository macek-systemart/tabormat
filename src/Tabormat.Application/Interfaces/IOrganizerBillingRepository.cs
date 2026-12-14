using Tabormat.Domain.Entities;

namespace Tabormat.Application.Interfaces;

public interface IOrganizerBillingRepository
{
    Task<OrganizerBillingInfo?> GetByOrganizerIdAsync(Guid organizerId, CancellationToken cancellationToken = default);
    Task<OrganizerBillingInfo> AddAsync(OrganizerBillingInfo billingInfo, CancellationToken cancellationToken = default);
    Task SaveChangesAsync(CancellationToken cancellationToken = default);
}
