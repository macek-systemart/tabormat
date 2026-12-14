using Tabormat.Application.Interfaces;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Tabormat.Infrastructure.Repositories;

public class CampEmailTemplateRepository : ICampEmailTemplateRepository
{
    private readonly TabormatDbContext _context;

    public CampEmailTemplateRepository(TabormatDbContext context)
    {
        _context = context;
    }

    public async Task<List<CampEmailTemplate>> GetByCampIdAsync(Guid campId, CancellationToken cancellationToken = default)
    {
        return await _context.CampEmailTemplates
            .Include(t => t.EmailTemplate)
            .Where(t => t.CampId == campId)
            .OrderBy(t => t.CreatedAt)
            .ToListAsync(cancellationToken);
    }

    public async Task<CampEmailTemplate?> GetByCampIdAndTemplateIdAsync(Guid campId, Guid emailTemplateId, CancellationToken cancellationToken = default)
    {
        return await _context.CampEmailTemplates
            .Include(t => t.EmailTemplate)
            .FirstOrDefaultAsync(t => t.CampId == campId && t.EmailTemplateId == emailTemplateId, cancellationToken);
    }

    public async Task<CampEmailTemplate> AddAsync(CampEmailTemplate campEmailTemplate, CancellationToken cancellationToken = default)
    {
        await _context.CampEmailTemplates.AddAsync(campEmailTemplate, cancellationToken);
        return campEmailTemplate;
    }

    public async Task SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        await _context.SaveChangesAsync(cancellationToken);
    }

    public void Remove(CampEmailTemplate campEmailTemplate)
    {
        _context.CampEmailTemplates.Remove(campEmailTemplate);
    }
}
