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

    public async Task SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        await _context.SaveChangesAsync(cancellationToken);
    }
}
