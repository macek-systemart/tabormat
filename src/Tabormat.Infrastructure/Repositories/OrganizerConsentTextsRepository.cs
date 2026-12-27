using Tabormat.Application.Interfaces;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Tabormat.Infrastructure.Repositories;

public class OrganizerConsentTextsRepository : IOrganizerConsentTextsRepository
{
    private readonly TabormatDbContext _context;

    public OrganizerConsentTextsRepository(TabormatDbContext context)
    {
        _context = context;
    }

    // Serialize the first insert too; otherwise two writers can assign the same version to different texts.
    public Task LockOrganizerAsync(Guid organizerId, CancellationToken cancellationToken) =>
        _context.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM \"Organizers\" WHERE \"Id\" = {organizerId} FOR UPDATE", cancellationToken);

    public Task<OrganizerConsentTexts?> GetByOrganizerIdAsync(Guid organizerId, CancellationToken cancellationToken = default) =>
        _context.OrganizerConsentTexts.FirstOrDefaultAsync(t => t.OrganizerId == organizerId, cancellationToken);

    public Task<List<OrganizerConsentRevision>> GetRevisionsAsync(Guid organizerId, Guid[]? revisionIds, CancellationToken cancellationToken)
    {
        var query = _context.OrganizerConsentRevisions.AsNoTracking().Where(r => r.OrganizerId == organizerId);
        if (revisionIds is not null)
            query = query.Where(r => revisionIds.Contains(r.Id));
        return query.OrderBy(r => r.TemplateId).ThenByDescending(r => r.Version).ToListAsync(cancellationToken);
    }

    public async Task<bool> TryAddRevisionAsync(OrganizerConsentRevision revision, CancellationToken cancellationToken)
    {
        _context.OrganizerConsentRevisions.Add(revision);
        try
        {
            await _context.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Two editors chose the same predecessor. Never silently fork the template or rebase a stale edit.
            _context.Entry(revision).State = EntityState.Detached;
            return false;
        }
    }

    public async Task AddAsync(OrganizerConsentTexts texts, CancellationToken cancellationToken = default) =>
        await _context.OrganizerConsentTexts.AddAsync(texts, cancellationToken);

    public Task SaveChangesAsync(CancellationToken cancellationToken = default) => _context.SaveChangesAsync(cancellationToken);
}
