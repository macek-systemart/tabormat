using Tabormat.Application.Interfaces;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Tabormat.Infrastructure.Repositories;

public class ApplicationConsentsRepository : IApplicationConsentsRepository
{
    private readonly TabormatDbContext _context;

    public ApplicationConsentsRepository(TabormatDbContext context)
    {
        _context = context;
    }

    public async Task LockForParentAsync(Guid applicationId, Guid parentId, CancellationToken cancellationToken)
    {
        // Camp first (same order as capacity updates). The subsequent queries run after any competing writer committed.
        await _context.Database.ExecuteSqlInterpolatedAsync($"""
            SELECT 1 FROM "Camps" c JOIN "Applications" a ON a."CampId" = c."Id"
              WHERE a."Id" = {applicationId} AND a."ParentId" = {parentId} FOR UPDATE OF c, a;
            SELECT 1 FROM "OrganizerPrivacyPolicies" p JOIN "Camps" c ON p."OrganizerId" = c."OrganizerId"
              JOIN "Applications" a ON a."CampId" = c."Id"
              WHERE a."Id" = {applicationId} AND a."ParentId" = {parentId} FOR SHARE OF p;
            SELECT 1 FROM "OrganizerConsentTexts" t JOIN "Camps" c ON t."OrganizerId" = c."OrganizerId"
              JOIN "Applications" a ON a."CampId" = c."Id"
              WHERE a."Id" = {applicationId} AND a."ParentId" = {parentId} FOR SHARE OF t;
            """, cancellationToken);
    }

    public async Task<ApplicationConsents?> GetByApplicationIdAsync(Guid applicationId, CancellationToken cancellationToken = default)
    {
        return await _context.ApplicationConsents
            .FirstOrDefaultAsync(c => c.ApplicationId == applicationId, cancellationToken);
    }

    public async Task<List<ApplicationConsents>> GetByApplicationIdsAsync(List<Guid> applicationIds, CancellationToken cancellationToken = default)
    {
        return await _context.ApplicationConsents
            .Where(c => applicationIds.Contains(c.ApplicationId))
            .ToListAsync(cancellationToken);
    }

    public async Task<ApplicationConsents> AddAsync(ApplicationConsents consents, CancellationToken cancellationToken = default)
    {
        await _context.ApplicationConsents.AddAsync(consents, cancellationToken);
        return consents;
    }

    public async Task SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        await _context.SaveChangesAsync(cancellationToken);
    }
}
