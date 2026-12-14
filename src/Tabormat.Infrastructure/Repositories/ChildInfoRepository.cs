using Tabormat.Application.Interfaces;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Tabormat.Infrastructure.Repositories;

public class ChildInfoRepository : IChildInfoRepository
{
    private readonly TabormatDbContext _context;

    public ChildInfoRepository(TabormatDbContext context)
    {
        _context = context;
    }

    public async Task<ChildInfo?> GetByApplicationIdAsync(Guid applicationId, CancellationToken cancellationToken = default)
    {
        return await _context.ChildInfos
            .FirstOrDefaultAsync(c => c.ApplicationId == applicationId, cancellationToken);
    }

    public async Task<List<ChildInfo>> GetByApplicationIdsAsync(List<Guid> applicationIds, CancellationToken cancellationToken = default)
    {
        return await _context.ChildInfos
            .Where(c => applicationIds.Contains(c.ApplicationId))
            .ToListAsync(cancellationToken);
    }

    public async Task<ChildInfo> AddAsync(ChildInfo childInfo, CancellationToken cancellationToken = default)
    {
        await _context.ChildInfos.AddAsync(childInfo, cancellationToken);
        return childInfo;
    }

    public async Task SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        await _context.SaveChangesAsync(cancellationToken);
    }
}
