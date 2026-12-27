using Tabormat.Application.Interfaces;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Tabormat.Infrastructure.Repositories;

public class OrganizerRepository : IOrganizerRepository
{
    private readonly TabormatDbContext _context;

    public OrganizerRepository(TabormatDbContext context)
    {
        _context = context;
    }

    public async Task<Organizer?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        return await _context.Organizers
            .FirstOrDefaultAsync(o => o.Id == id, cancellationToken);
    }

    public async Task<Organizer?> GetByIdWithUserAsync(Guid id, CancellationToken cancellationToken = default)
    {
        return await _context.Organizers
            .Include(o => o.User)
            .FirstOrDefaultAsync(o => o.Id == id, cancellationToken);
    }

    public async Task<Organizer?> GetByIdWithLegalTextsAsync(Guid id, CancellationToken cancellationToken = default)
    {
        return await _context.Organizers
            .Include(o => o.PrivacyPolicy)
            .Include(o => o.ConsentTexts)
            .FirstOrDefaultAsync(o => o.Id == id, cancellationToken);
    }

    public async Task<Organizer?> GetByUserIdAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        return await _context.Organizers
            .FirstOrDefaultAsync(o => o.UserId == userId, cancellationToken);
    }

    public Task<OrganizerMember?> GetActiveMemberAsync(Guid userId, CancellationToken cancellationToken = default) =>
        _context.OrganizerMembers.AsNoTracking().SingleOrDefaultAsync(m => m.UserId == userId && m.IsActive, cancellationToken);

    public async Task<bool> ExistsByUserIdAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        return await _context.Organizers
            .AnyAsync(o => o.UserId == userId, cancellationToken);
    }

    public async Task<int> CountAllAsync(CancellationToken cancellationToken = default)
    {
        return await _context.Organizers.CountAsync(cancellationToken);
    }

    public async Task<Organizer?> GetInstanceOrganizerAsync(CancellationToken cancellationToken = default)
    {
        return await _context.Organizers
            .AsNoTracking()
            .OrderBy(o => o.CreatedAt)
            .ThenBy(o => o.Id)
            .FirstOrDefaultAsync(cancellationToken);
    }

    public Task<OrganizerPrivacyPolicy?> GetRegistrationPolicyAsync(CancellationToken cancellationToken = default) =>
        _context.OrganizerPrivacyPolicies.FromSqlRaw("""
            SELECT * FROM "OrganizerPrivacyPolicies"
            WHERE "OrganizerId" = (SELECT "Id" FROM "Organizers" ORDER BY "CreatedAt", "Id" LIMIT 1)
            FOR SHARE
            """).AsNoTracking().SingleOrDefaultAsync(cancellationToken);

    public async Task<Organizer?> GetOnlyAsync(CancellationToken cancellationToken = default)
    {
        // Two rows are enough to know that there is not exactly one.
        var organizers = await _context.Organizers
            .AsNoTracking()
            .OrderBy(o => o.CreatedAt)
            .ThenBy(o => o.Id)
            .Take(2)
            .ToListAsync(cancellationToken);
        return organizers.Count == 1 ? organizers[0] : null;
    }

    /// <summary>The name of the advisory lock of the first-run setup (the integration tests hold it to prove that the setup takes it).</summary>
    public const string SetupLockName = "tabormat-first-run-setup";

    public async Task LockForSetupAsync(CancellationToken cancellationToken = default)
    {
        const string name = SetupLockName;
        await _context.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtext({name}))", cancellationToken);
    }

    public async Task<Organizer> AddAsync(Organizer organizer, CancellationToken cancellationToken = default)
    {
        await _context.Organizers.AddAsync(organizer, cancellationToken);
        return organizer;
    }

    public void Remove(Organizer organizer) => _context.Organizers.Remove(organizer);

    public async Task SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        await _context.SaveChangesAsync(cancellationToken);
    }
}
