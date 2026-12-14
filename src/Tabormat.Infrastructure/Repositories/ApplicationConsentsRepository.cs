using Tabormat.Application.Interfaces;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Tabormat.Infrastructure.Repositories;

public class ApplicationConsentsRepository : IApplicationConsentsRepository
{
    private readonly TabormatDbContext _context;

    public ApplicationConsentsRepository(TabormatDbContext context)
    {
        _context = context;
    }

    public async Task<ApplicationConsents?> GetByApplicationIdAsync(Guid applicationId, CancellationToken cancellationToken = default)
    {
        return await _context.ApplicationConsents
            .FirstOrDefaultAsync(c => c.ApplicationId == applicationId, cancellationToken);
    }

    public async Task<List<ApplicationConsents>> GetByApplicationIdsAsync(List<Guid> applicationIds, CancellationToken cancellationToken = default)
    {
        return await _context.ApplicationConsents
            .Where(c => applicationIds.Contains(c.ApplicationId))
            .ToListAsync(cancellationToken);
    }

    public async Task<ApplicationConsents> AddAsync(ApplicationConsents consents, CancellationToken cancellationToken = default)
    {
        await _context.ApplicationConsents.AddAsync(consents, cancellationToken);
        return consents;
    }

    public async Task SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        await _context.SaveChangesAsync(cancellationToken);
    }
}
