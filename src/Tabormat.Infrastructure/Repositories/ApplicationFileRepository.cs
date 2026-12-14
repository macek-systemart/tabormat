using Microsoft.EntityFrameworkCore;
using Tabormat.Application.Interfaces;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Data;
using Tabormat.Shared.Enums;

namespace Tabormat.Infrastructure.Repositories;

public class ApplicationFileRepository : IApplicationFileRepository
{
    private readonly TabormatDbContext _context;

    public ApplicationFileRepository(TabormatDbContext context)
    {
        _context = context;
    }

    public Task<List<ApplicationFile>> GetByApplicationIdAsync(Guid applicationId, CancellationToken cancellationToken = default) =>
        _context.ApplicationFiles
            .Where(f => f.ApplicationId == applicationId)
            .OrderBy(f => f.CreatedAt)
            .ThenBy(f => f.Id)
            .ToListAsync(cancellationToken);

    public Task<ApplicationFile?> GetByIdAsync(Guid fileId, CancellationToken cancellationToken = default) =>
        _context.ApplicationFiles.FirstOrDefaultAsync(f => f.Id == fileId, cancellationToken);

    public Task<int> CountBySourceAsync(Guid applicationId, ApplicationFileSource source, CancellationToken cancellationToken = default) =>
        _context.ApplicationFiles.CountAsync(f => f.ApplicationId == applicationId && f.Source == source, cancellationToken);

    public async Task AddAsync(ApplicationFile file, CancellationToken cancellationToken = default) =>
        await _context.ApplicationFiles.AddAsync(file, cancellationToken);

    public void Remove(ApplicationFile file) => _context.ApplicationFiles.Remove(file);

    public Task SaveChangesAsync(CancellationToken cancellationToken = default) => _context.SaveChangesAsync(cancellationToken);
}
