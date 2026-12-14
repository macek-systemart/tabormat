using Tabormat.Application.Interfaces;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Tabormat.Infrastructure.Repositories;

public class OrganizerBillingRepository : IOrganizerBillingRepository
{
    private readonly TabormatDbContext _context;

    public OrganizerBillingRepository(TabormatDbContext context)
    {
        _context = context;
    }

    public async Task<OrganizerBillingInfo?> GetByOrganizerIdAsync(Guid organizerId, CancellationToken cancellationToken = default)
    {
        return await _context.OrganizerBillingInfos
            .FirstOrDefaultAsync(b => b.OrganizerId == organizerId, cancellationToken);
    }

    public async Task<OrganizerBillingInfo> AddAsync(OrganizerBillingInfo billingInfo, CancellationToken cancellationToken = default)
    {
        await _context.OrganizerBillingInfos.AddAsync(billingInfo, cancellationToken);
        return billingInfo;
    }

    public async Task SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        await _context.SaveChangesAsync(cancellationToken);
    }
}
