using Tabormat.Application.Interfaces;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Tabormat.Infrastructure.Repositories;

public class ApplicationEmailLogRepository : IApplicationEmailLogRepository
{
    private readonly TabormatDbContext _context;

    public ApplicationEmailLogRepository(TabormatDbContext context)
    {
        _context = context;
    }

    public async Task<List<ApplicationEmailLog>> GetByApplicationIdAsync(Guid applicationId, CancellationToken cancellationToken = default)
    {
        return await _context.ApplicationEmailLogs
            .Include(e => e.SentByUser)
            .Where(e => e.ApplicationId == applicationId)
            .OrderByDescending(e => e.SentAt)
            .ToListAsync(cancellationToken);
    }

    public async Task<ApplicationEmailLog> AddAsync(ApplicationEmailLog log, CancellationToken cancellationToken = default)
    {
        await _context.ApplicationEmailLogs.AddAsync(log, cancellationToken);
        return log;
    }

    public async Task SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        await _context.SaveChangesAsync(cancellationToken);
    }
}
