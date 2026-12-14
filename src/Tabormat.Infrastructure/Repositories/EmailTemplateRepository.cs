using Tabormat.Application.Interfaces;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Tabormat.Infrastructure.Repositories;

public class EmailTemplateRepository : IEmailTemplateRepository
{
    private readonly TabormatDbContext _context;

    public EmailTemplateRepository(TabormatDbContext context)
    {
        _context = context;
    }

    public async Task<List<EmailTemplate>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        return await _context.EmailTemplates
            .OrderBy(t => t.Code)
            .ToListAsync(cancellationToken);
    }

    public async Task<EmailTemplate?> GetByCodeAsync(string code, CancellationToken cancellationToken = default)
    {
        return await _context.EmailTemplates
            .FirstOrDefaultAsync(t => t.Code == code, cancellationToken);
    }
}
