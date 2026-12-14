using Tabormat.Domain.Entities;

namespace Tabormat.Application.Interfaces;

public interface IOrganizerConsentTextsRepository
{
    Task<OrganizerConsentTexts?> GetByOrganizerIdAsync(Guid organizerId, CancellationToken cancellationToken = default);
    Task AddAsync(OrganizerConsentTexts texts, CancellationToken cancellationToken = default);
    Task SaveChangesAsync(CancellationToken cancellationToken = default);
}
