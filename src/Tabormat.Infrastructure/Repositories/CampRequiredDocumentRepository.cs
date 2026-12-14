using Tabormat.Application.Interfaces;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Tabormat.Infrastructure.Repositories;

public class CampRequiredDocumentRepository : ICampRequiredDocumentRepository
{
    private readonly TabormatDbContext _context;

    public CampRequiredDocumentRepository(TabormatDbContext context)
    {
        _context = context;
    }

    public async Task<CampRequiredDocument?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        return await _context.CampRequiredDocuments
            .FirstOrDefaultAsync(d => d.Id == id, cancellationToken);
    }

    public async Task<List<CampRequiredDocument>> GetByCampIdAsync(Guid campId, CancellationToken cancellationToken = default)
    {
        return await _context.CampRequiredDocuments
            .Where(d => d.CampId == campId)
            .OrderBy(d => d.CreatedAt)
            .ToListAsync(cancellationToken);
    }

    public async Task<List<CampRequiredDocument>> GetByCampIdsAsync(IReadOnlyCollection<Guid> campIds, CancellationToken cancellationToken = default)
    {
        return await _context.CampRequiredDocuments
            .Where(d => campIds.Contains(d.CampId))
            .OrderBy(d => d.CreatedAt)
            .ToListAsync(cancellationToken);
    }

    public async Task<bool> HasUploadedDocumentsAsync(Guid requiredDocumentId, CancellationToken cancellationToken = default)
    {
        return await _context.ApplicationDocuments
            .AnyAsync(d => d.RequiredDocumentId == requiredDocumentId, cancellationToken);
    }

    public async Task<CampRequiredDocument> AddAsync(CampRequiredDocument document, CancellationToken cancellationToken = default)
    {
        await _context.CampRequiredDocuments.AddAsync(document, cancellationToken);
        return document;
    }

    public async Task SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        await _context.SaveChangesAsync(cancellationToken);
    }

    public void Remove(CampRequiredDocument document)
    {
        _context.CampRequiredDocuments.Remove(document);
    }
}
