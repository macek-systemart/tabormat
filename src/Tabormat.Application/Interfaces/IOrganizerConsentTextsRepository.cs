using Tabormat.Domain.Entities;

namespace Tabormat.Application.Interfaces;

public interface IOrganizerConsentTextsRepository
{
    Task LockOrganizerAsync(Guid organizerId, CancellationToken cancellationToken);
    Task<OrganizerConsentTexts?> GetByOrganizerIdAsync(Guid organizerId, CancellationToken cancellationToken = default);
    Task<List<OrganizerConsentRevision>> GetRevisionsAsync(Guid organizerId, Guid[]? revisionIds, CancellationToken cancellationToken);
    Task<bool> TryAddRevisionAsync(OrganizerConsentRevision revision, CancellationToken cancellationToken);
    Task AddAsync(OrganizerConsentTexts texts, CancellationToken cancellationToken = default);
    Task SaveChangesAsync(CancellationToken cancellationToken = default);
}
