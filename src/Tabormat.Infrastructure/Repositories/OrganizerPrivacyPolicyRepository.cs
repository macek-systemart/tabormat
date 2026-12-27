using Tabormat.Application.Interfaces;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Tabormat.Infrastructure.Repositories;

public class OrganizerPrivacyPolicyRepository : IOrganizerPrivacyPolicyRepository
{
    private readonly TabormatDbContext _context;

    public OrganizerPrivacyPolicyRepository(TabormatDbContext context)
    {
        _context = context;
    }

    public async Task<OrganizerPrivacyPolicy?> GetByOrganizerIdAsync(Guid organizerId, CancellationToken cancellationToken = default)
    {
        return await _context.OrganizerPrivacyPolicies
            .FirstOrDefaultAsync(p => p.OrganizerId == organizerId, cancellationToken);
    }

    public async Task<OrganizerPrivacyPolicy> AddAsync(OrganizerPrivacyPolicy policy, CancellationToken cancellationToken = default)
    {
        await _context.OrganizerPrivacyPolicies.AddAsync(policy, cancellationToken);
        return policy;
    }

    public async Task AddRevisionAsync(OrganizerPrivacyPolicyRevision revision, CancellationToken cancellationToken = default)
    {
        await _context.OrganizerPrivacyPolicyRevisions.AddAsync(revision, cancellationToken);
    }

    public async Task<OrganizerPrivacyPolicyRevision?> GetRevisionAsync(Guid organizerId, int version, CancellationToken cancellationToken = default)
    {
        return await _context.OrganizerPrivacyPolicyRevisions
            .FirstOrDefaultAsync(r => r.OrganizerId == organizerId && r.Version == version, cancellationToken);
    }

    public Task<Dictionary<int, string>> GetRevisionTextsAsync(Guid organizerId, int[] versions, CancellationToken cancellationToken = default) =>
        _context.OrganizerPrivacyPolicyRevisions
            .Where(r => r.OrganizerId == organizerId && versions.Contains(r.Version))
            .Select(r => new { r.Version, r.Content })
            .ToDictionaryAsync(r => r.Version, r => r.Content, cancellationToken);

    public async Task<bool> TryUpdateNoticeAsync(Guid organizerId, int expectedVersion, string? text, CancellationToken cancellationToken = default) =>
        await _context.OrganizerPrivacyPolicies
            .Where(p => p.OrganizerId == organizerId && p.RegistrationNoticeVersion == expectedVersion)
            .ExecuteUpdateAsync(set => set
                .SetProperty(p => p.RegistrationNotice, text)
                .SetProperty(p => p.RegistrationNoticeVersion, expectedVersion + 1), cancellationToken) == 1;

    public async Task SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        await _context.SaveChangesAsync(cancellationToken);
    }
}
