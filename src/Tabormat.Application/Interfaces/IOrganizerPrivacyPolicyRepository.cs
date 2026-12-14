using Tabormat.Domain.Entities;

namespace Tabormat.Application.Interfaces;

public interface IOrganizerPrivacyPolicyRepository
{
    Task<OrganizerPrivacyPolicy?> GetByOrganizerIdAsync(Guid organizerId, CancellationToken cancellationToken = default);
    Task<OrganizerPrivacyPolicy> AddAsync(OrganizerPrivacyPolicy policy, CancellationToken cancellationToken = default);
    /// <summary>Uloží neměnnou kopii znění dané verze zásad (důkaz, s jakým textem rodič souhlasil).</summary>
    Task AddRevisionAsync(OrganizerPrivacyPolicyRevision revision, CancellationToken cancellationToken = default);
    Task<OrganizerPrivacyPolicyRevision?> GetRevisionAsync(Guid organizerId, int version, CancellationToken cancellationToken = default);
    Task SaveChangesAsync(CancellationToken cancellationToken = default);
}
