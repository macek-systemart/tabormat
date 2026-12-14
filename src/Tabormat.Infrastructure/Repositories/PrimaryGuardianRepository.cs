using Tabormat.Application.Interfaces;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Tabormat.Infrastructure.Repositories;

public class PrimaryGuardianRepository : IPrimaryGuardianRepository
{
    private readonly TabormatDbContext _context;

    public PrimaryGuardianRepository(TabormatDbContext context)
    {
        _context = context;
    }

    public async Task<PrimaryGuardian?> GetByApplicationIdAsync(Guid applicationId, CancellationToken cancellationToken = default)
    {
        return await _context.PrimaryGuardians
            .FirstOrDefaultAsync(g => g.ApplicationId == applicationId, cancellationToken);
    }

    public async Task<List<PrimaryGuardian>> GetByApplicationIdsAsync(List<Guid> applicationIds, CancellationToken cancellationToken = default)
    {
        return await _context.PrimaryGuardians
            .Where(g => applicationIds.Contains(g.ApplicationId))
            .ToListAsync(cancellationToken);
    }

    public async Task<PrimaryGuardian> AddAsync(PrimaryGuardian guardian, CancellationToken cancellationToken = default)
    {
        await _context.PrimaryGuardians.AddAsync(guardian, cancellationToken);
        return guardian;
    }

    public async Task SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        await _context.SaveChangesAsync(cancellationToken);
    }
}
