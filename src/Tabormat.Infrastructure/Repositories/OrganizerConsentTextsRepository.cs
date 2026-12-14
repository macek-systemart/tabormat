using Tabormat.Application.Interfaces;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Tabormat.Infrastructure.Repositories;

public class OrganizerConsentTextsRepository : IOrganizerConsentTextsRepository
{
    private readonly TabormatDbContext _context;

    public OrganizerConsentTextsRepository(TabormatDbContext context)
    {
        _context = context;
    }

    public Task<OrganizerConsentTexts?> GetByOrganizerIdAsync(Guid organizerId, CancellationToken cancellationToken = default) =>
        _context.OrganizerConsentTexts.FirstOrDefaultAsync(t => t.OrganizerId == organizerId, cancellationToken);

    public async Task AddAsync(OrganizerConsentTexts texts, CancellationToken cancellationToken = default) =>
        await _context.OrganizerConsentTexts.AddAsync(texts, cancellationToken);

    public Task SaveChangesAsync(CancellationToken cancellationToken = default) => _context.SaveChangesAsync(cancellationToken);
}
