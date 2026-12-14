using Tabormat.Application.Interfaces;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Tabormat.Infrastructure.Repositories;

public class SecondaryGuardianRepository : ISecondaryGuardianRepository
{
    private readonly TabormatDbContext _context;

    public SecondaryGuardianRepository(TabormatDbContext context)
    {
        _context = context;
    }

    public async Task<SecondaryGuardian?> GetByApplicationIdAsync(Guid applicationId, CancellationToken cancellationToken = default)
    {
        return await _context.SecondaryGuardians
            .FirstOrDefaultAsync(g => g.ApplicationId == applicationId, cancellationToken);
    }

    public async Task<List<SecondaryGuardian>> GetByApplicationIdsAsync(List<Guid> applicationIds, CancellationToken cancellationToken = default)
    {
        return await _context.SecondaryGuardians
            .Where(g => applicationIds.Contains(g.ApplicationId))
            .ToListAsync(cancellationToken);
    }

    public async Task<SecondaryGuardian> AddAsync(SecondaryGuardian guardian, CancellationToken cancellationToken = default)
    {
        await _context.SecondaryGuardians.AddAsync(guardian, cancellationToken);
        return guardian;
    }

    public async Task SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        await _context.SaveChangesAsync(cancellationToken);
    }
}
