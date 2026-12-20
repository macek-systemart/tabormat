using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Shared.Enums;
using Tabormat.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

using CampApplication = Tabormat.Domain.Entities.Application;

namespace Tabormat.Infrastructure.Repositories;

public class ApplicationRepository : IApplicationRepository
{
    private readonly TabormatDbContext _context;
    private readonly TimeProvider _timeProvider;

    public ApplicationRepository(TabormatDbContext context, TimeProvider? timeProvider = null)
    {
        _context = context;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public Task<Dictionary<Guid, ParentMailPreference>> GetParentMailPreferencesAsync(List<Guid> parentIds, CancellationToken cancellationToken) =>
        _context.ParentProfiles.AsNoTracking()
            .Where(p => parentIds.Contains(p.UserId) && p.ContactEmail != null)
            .Select(p => new { p.UserId, p.ContactEmail, p.CopyToAccount })
            .ToDictionaryAsync(p => p.UserId, p => new ParentMailPreference(p.ContactEmail!, p.CopyToAccount), cancellationToken);

    public async Task LockForInvoiceChangesAsync(IReadOnlyCollection<Guid> ids, Guid? campId = null, CancellationToken cancellationToken = default)
    {
        if (ids.Count == 0) return;
        var applicationIds = ids.ToArray();
        if (campId is { } camp)
        {
            await _context.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT 1 FROM \"Applications\" WHERE \"CampId\" = {camp} AND \"Id\" = ANY({applicationIds}) ORDER BY \"Id\" FOR NO KEY UPDATE", cancellationToken);
            return;
        }

        await _context.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT 1 FROM \"Applications\" WHERE \"Id\" = ANY({applicationIds}) ORDER BY \"Id\" FOR NO KEY UPDATE", cancellationToken);
    }

    public Task<ApplicationStatus?> GetCurrentStatusAsync(Guid id, CancellationToken cancellationToken = default) =>
        _context.Applications.AsNoTracking().Where(a => a.Id == id)
            .Select(a => (ApplicationStatus?)a.Status).SingleOrDefaultAsync(cancellationToken);

    public async Task<CampApplication?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        return await _context.Applications
            .FirstOrDefaultAsync(a => a.Id == id, cancellationToken);
    }

    public async Task<CampApplication?> GetByIdWithCampAsync(Guid id, CancellationToken cancellationToken = default)
    {
        return await _context.Applications
            .Include(a => a.Camp)
            .Include(a => a.Parent)
            .FirstOrDefaultAsync(a => a.Id == id, cancellationToken);
    }

    public async Task<CampApplication?> GetByIdWithCampAndOrganizerAsync(Guid id, CancellationToken cancellationToken = default)
    {
        return await _context.Applications
            .Include(a => a.Camp)
                .ThenInclude(c => c.Organizer)
            .Include(a => a.Parent)
            .FirstOrDefaultAsync(a => a.Id == id, cancellationToken);
    }

    public async Task<bool> ExistsForParentAsync(Guid campId, Guid parentId, CancellationToken cancellationToken = default)
    {
        return await _context.Applications.AnyAsync(a => a.CampId == campId && a.ParentId == parentId, cancellationToken);
    }

    public async Task<bool> ExistsLiveSubmittedForParentAsync(Guid campId, Guid parentId, CancellationToken cancellationToken = default)
    {
        return await _context.Applications.AnyAsync(a => a.CampId == campId && a.ParentId == parentId && a.SubmittedAt != null
            && (a.Status == ApplicationStatus.New || a.Status == ApplicationStatus.PendingCompletion || a.Status == ApplicationStatus.Approved), cancellationToken);
    }

    public async Task<int> CountOpenDraftsAsync(Guid campId, Guid parentId, CancellationToken cancellationToken = default)
    {
        return await _context.Applications
            .CountAsync(a => a.CampId == campId &&
                             a.ParentId == parentId &&
                             a.SubmittedAt == null &&
                             a.Status == ApplicationStatus.New, cancellationToken);
    }

    public async Task<(List<CampApplication> Items, int TotalCount)> GetByCampIdAsync(
        Guid campId,
        ApplicationStatus? status,
        DateTime? submittedFrom,
        DateTime? submittedTo,
        int page,
        int pageSize,
        string sortBy,
        CancellationToken cancellationToken = default)
    {
        var query = _context.Applications.Include(a => a.Parent).Where(a => a.CampId == campId).Submitted();

        if (status.HasValue)
        {
            query = query.Where(a => a.Status == status.Value);
        }

        if (submittedFrom.HasValue)
        {
            query = query.Where(a => a.SubmittedAt >= submittedFrom.Value);
        }

        if (submittedTo.HasValue)
        {
            query = query.Where(a => a.SubmittedAt <= submittedTo.Value);
        }

        var rawSortKey = sortBy?.ToLowerInvariant() ?? "";
        var descending = rawSortKey.EndsWith("_desc");
        var sortKey = descending ? rawSortKey[..^5] : rawSortKey;

        // For child-related sort keys, use a left join with ChildInfos
        if (sortKey is "childfirstname" or "childlastname" or "age" or "gender")
        {
            var totalCount = await query.CountAsync(cancellationToken);

            var joinedQuery = query
                .GroupJoin(
                    _context.ChildInfos,
                    a => a.Id,
                    c => c.ApplicationId,
                    (a, children) => new { Application = a, Child = children.FirstOrDefault() });

            var orderedJoined = (sortKey, descending) switch
            {
                ("childfirstname", false) => joinedQuery.OrderBy(x => x.Child!.FirstName),
                ("childfirstname", true) => joinedQuery.OrderByDescending(x => x.Child!.FirstName),
                ("childlastname", false) => joinedQuery.OrderBy(x => x.Child!.LastName),
                ("childlastname", true) => joinedQuery.OrderByDescending(x => x.Child!.LastName),
                // A child without a date of birth has no age to sort by: last in both directions.
                ("age", false) => joinedQuery.OrderBy(x => x.Child!.DateOfBirth == null).ThenByDescending(x => x.Child!.DateOfBirth),
                ("age", true) => joinedQuery.OrderBy(x => x.Child!.DateOfBirth == null).ThenBy(x => x.Child!.DateOfBirth),
                ("gender", false) => joinedQuery.OrderBy(x => x.Child!.Gender),
                ("gender", true) => joinedQuery.OrderByDescending(x => x.Child!.Gender),
                _ => joinedQuery.OrderByDescending(x => x.Application.CreatedAt)
            };

            // The id breaks ties, so the pages of a list that is read page by page (the MCP tools) neither repeat nor skip a row.
            var items = await orderedJoined
                .ThenBy(x => x.Application.Id)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .Select(x => x.Application)
                .ToListAsync(cancellationToken);

            return (items, totalCount);
        }
        else
        {
            IOrderedQueryable<CampApplication> ordered = (sortKey, descending) switch
            {
                ("submittedat", false) => query.OrderByDescending(a => a.SubmittedAt),
                ("submittedat", true) => query.OrderBy(a => a.SubmittedAt),
                ("status", false) => query.OrderBy(a => a.Status),
                ("status", true) => query.OrderByDescending(a => a.Status),
                _ => query.OrderByDescending(a => a.CreatedAt)
            };

            var totalCount = await query.CountAsync(cancellationToken);

            var items = await ordered
                .ThenBy(a => a.Id)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .ToListAsync(cancellationToken);

            return (items, totalCount);
        }
    }

    public async Task<List<CampApplication>> GetAllByCampIdAsync(
        Guid campId,
        ApplicationStatus? status,
        DateTime? submittedFrom,
        DateTime? submittedTo,
        string sortBy,
        CancellationToken cancellationToken = default)
    {
        var query = _context.Applications
            .Include(a => a.Parent)
            .Where(a => a.CampId == campId)
            .Submitted();

        if (status.HasValue)
        {
            query = query.Where(a => a.Status == status.Value);
        }

        if (submittedFrom.HasValue)
        {
            query = query.Where(a => a.SubmittedAt >= submittedFrom.Value);
        }

        if (submittedTo.HasValue)
        {
            query = query.Where(a => a.SubmittedAt <= submittedTo.Value);
        }

        var rawSortKey = sortBy?.ToLowerInvariant() ?? "";
        var descending = rawSortKey.EndsWith("_desc");
        var sortKey = descending ? rawSortKey[..^5] : rawSortKey;

        // For child-related sort keys, use a left join with ChildInfos
        if (sortKey is "childfirstname" or "childlastname" or "age" or "gender")
        {
            var joinedQuery = query
                .GroupJoin(
                    _context.ChildInfos,
                    a => a.Id,
                    c => c.ApplicationId,
                    (a, children) => new { Application = a, Child = children.FirstOrDefault() });

            var orderedJoined = (sortKey, descending) switch
            {
                ("childfirstname", false) => joinedQuery.OrderBy(x => x.Child!.FirstName),
                ("childfirstname", true) => joinedQuery.OrderByDescending(x => x.Child!.FirstName),
                ("childlastname", false) => joinedQuery.OrderBy(x => x.Child!.LastName),
                ("childlastname", true) => joinedQuery.OrderByDescending(x => x.Child!.LastName),
                // A child without a date of birth has no age to sort by: last in both directions.
                ("age", false) => joinedQuery.OrderBy(x => x.Child!.DateOfBirth == null).ThenByDescending(x => x.Child!.DateOfBirth),
                ("age", true) => joinedQuery.OrderBy(x => x.Child!.DateOfBirth == null).ThenBy(x => x.Child!.DateOfBirth),
                ("gender", false) => joinedQuery.OrderBy(x => x.Child!.Gender),
                ("gender", true) => joinedQuery.OrderByDescending(x => x.Child!.Gender),
                _ => joinedQuery.OrderByDescending(x => x.Application.CreatedAt)
            };

            return await orderedJoined
                .ThenBy(x => x.Application.Id)
                .Select(x => x.Application)
                .ToListAsync(cancellationToken);
        }

        IOrderedQueryable<CampApplication> ordered = (sortKey, descending) switch
        {
            ("submittedat", false) => query.OrderByDescending(a => a.SubmittedAt),
            ("submittedat", true) => query.OrderBy(a => a.SubmittedAt),
            ("status", false) => query.OrderBy(a => a.Status),
            ("status", true) => query.OrderByDescending(a => a.Status),
            _ => query.OrderByDescending(a => a.CreatedAt)
        };

        return await ordered.ThenBy(a => a.Id).ToListAsync(cancellationToken);
    }

    public async Task<(List<CampApplication> Items, int TotalCount)> GetByParentIdAsync(
        Guid parentId,
        ApplicationStatus? status,
        Guid? campId,
        DateTime? submittedFrom,
        DateTime? submittedTo,
        int page,
        int pageSize,
        string sortBy,
        CancellationToken cancellationToken = default)
    {
        var query = _context.Applications
            .Include(a => a.Camp)
            .Where(a => a.ParentId == parentId);

        if (status.HasValue)
        {
            query = query.Where(a => a.Status == status.Value);
        }

        if (campId.HasValue)
        {
            query = query.Where(a => a.CampId == campId.Value);
        }

        if (submittedFrom.HasValue)
        {
            query = query.Where(a => a.SubmittedAt >= submittedFrom.Value);
        }

        if (submittedTo.HasValue)
        {
            query = query.Where(a => a.SubmittedAt <= submittedTo.Value);
        }

        IOrderedQueryable<CampApplication> ordered = sortBy?.ToLowerInvariant() switch
        {
            "submittedat" => query.OrderByDescending(a => a.SubmittedAt),
            "campname" => query.OrderBy(a => a.Camp.Name),
            "status" => query.OrderBy(a => a.Status),
            // Newest first: how the camp detail and the wizard read the parent's applications of a camp (B-020, B-023).
            "createdat" => query.OrderByDescending(a => a.CreatedAt),
            _ => query.OrderByDescending(a => a.CreatedAt)
        };

        var totalCount = await query.CountAsync(cancellationToken);

        var items = await ordered
            .ThenBy(a => a.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        return (items, totalCount);
    }

    public async Task<(List<CampApplication> Items, int TotalCount)> GetByOrganizerIdAsync(
        Guid organizerId,
        IReadOnlyCollection<ApplicationStatus> statuses,
        Guid? campId,
        int page,
        int pageSize,
        string? sortBy,
        CancellationToken cancellationToken = default)
    {
        // The organizer's own camps always: a camp filter only narrows them, it never reaches a camp of another organizer.
        var query = _context.Applications
            .Include(a => a.Camp)
            .Where(a => a.Camp.OrganizerId == organizerId)
            .Submitted();

        if (campId.HasValue)
        {
            query = query.Where(a => a.CampId == campId.Value);
        }

        if (statuses.Count > 0)
        {
            var wanted = statuses.ToList();
            query = query.Where(a => wanted.Contains(a.Status));
        }

        var totalCount = await query.CountAsync(cancellationToken);

        // The id breaks ties, so the pages and the order the detail's Previous / Next follow are stable.
        var sort = ListSort.Parse(sortBy);
        IOrderedQueryable<CampApplication> ordered = (sort.Key, sort.Descending) switch
        {
            ("submittedat", false) => query.OrderBy(a => a.SubmittedAt),
            ("camp", false) => query.OrderBy(a => a.Camp.StartDate).ThenBy(a => a.Camp.Name).ThenByDescending(a => a.SubmittedAt),
            ("camp", true) => query.OrderByDescending(a => a.Camp.StartDate).ThenByDescending(a => a.Camp.Name).ThenByDescending(a => a.SubmittedAt),
            _ => query.OrderByDescending(a => a.SubmittedAt)
        };

        var items = await ordered
            .ThenBy(a => a.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        return (items, totalCount);
    }

    public async Task<List<CampApplication>> GetByIdsAndCampIdAsync(List<Guid> ids, Guid campId, CancellationToken cancellationToken = default)
    {
        return await _context.Applications
            .Include(a => a.Parent)
            .Where(a => ids.Contains(a.Id) && a.CampId == campId)
            .Submitted()
            .ToListAsync(cancellationToken);
    }

    public async Task<List<CampApplication>> GetSubmittedLiveByCampIdsAsync(IReadOnlyCollection<Guid> campIds, CancellationToken cancellationToken = default)
    {
        return await _context.Applications
            .Where(a => campIds.Contains(a.CampId) && a.Status != ApplicationStatus.Rejected && a.Status != ApplicationStatus.Cancelled)
            .Submitted()
            .OrderBy(a => a.CreatedAt).ThenBy(a => a.Id)
            .ToListAsync(cancellationToken);
    }

    public async Task<List<CampApplication>> GetWaitlistedByCampIdAsync(Guid campId, CancellationToken cancellationToken = default)
    {
        return await _context.Applications
            .Include(a => a.Parent)
            .Where(a => a.CampId == campId && a.Status == ApplicationStatus.Waitlisted)
            .Submitted()
            .OrderBy(a => a.SubmittedAt)
            .ThenBy(a => a.Id)
            .ToListAsync(cancellationToken);
    }

    public async Task<List<WaitlistSubmission>> GetWaitlistSubmissionsAsync(IReadOnlyCollection<Guid> campIds, CancellationToken cancellationToken = default)
    {
        if (campIds.Count == 0)
        {
            return [];
        }

        var ids = campIds.ToList();
        var submissions = await _context.Applications
            .Where(a => ids.Contains(a.CampId) && a.Status == ApplicationStatus.Waitlisted)
            .Submitted()
            .Select(a => new { a.CampId, ApplicationId = a.Id, SubmittedAt = a.SubmittedAt!.Value })
            .ToListAsync(cancellationToken);
        return [.. submissions.Select(s => new WaitlistSubmission(s.CampId, s.ApplicationId, s.SubmittedAt))];
    }

    public async Task<List<WaitlistCampCount>> GetWaitlistCountsByOrganizerIdAsync(Guid organizerId, CancellationToken cancellationToken = default)
    {
        // An offer is open only until its time (D-129): a pending one whose time has passed holds no place (CountOccupiedPlacesAsync) and so is no offer here either,
        // however soon the background service gets to closing it (D-133).
        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var counts = await _context.Applications
            .Where(a => a.Camp.OrganizerId == organizerId && a.Camp.DeletedAt == null && a.Status == ApplicationStatus.Waitlisted)
            .Submitted()
            .Select(a => new
            {
                a.CampId,
                a.Camp.Capacity,
                HasOpenOffer = _context.WaitlistOffers.Any(o => o.ApplicationId == a.Id && o.Status == WaitlistOfferStatus.Pending && o.ExpiresAt > now)
            })
            .GroupBy(a => new { a.CampId, a.Capacity })
            .Select(g => new
            {
                g.Key.CampId,
                g.Key.Capacity,
                Waiting = g.Count(),
                WithoutOffer = g.Count(a => !a.HasOpenOffer)
            })
            .ToListAsync(cancellationToken);
        return [.. counts.Select(c => new WaitlistCampCount(c.CampId, c.Capacity, c.Waiting, c.WithoutOffer))];
    }

    public async Task<int> CountByCampIdAndStatusAsync(Guid campId, ApplicationStatus status, CancellationToken cancellationToken = default)
    {
        return await _context.Applications
            .Submitted()
            .CountAsync(a => a.CampId == campId && a.Status == status, cancellationToken);
    }

    public async Task<int> CountByOrganizerIdAndStatusAsync(Guid organizerId, ApplicationStatus status, CancellationToken cancellationToken = default)
    {
        return await _context.Applications
            .Submitted()
            .CountAsync(a => a.Camp.OrganizerId == organizerId && a.Status == status, cancellationToken);
    }

    public async Task<int> CountByOrganizerIdAsync(Guid organizerId, CancellationToken cancellationToken = default)
    {
        return await _context.Applications
            .Submitted()
            .CountAsync(a => a.Camp.OrganizerId == organizerId, cancellationToken);
    }

    public async Task<int> CountAllAsync(CancellationToken cancellationToken = default)
    {
        return await _context.Applications.Submitted().CountAsync(cancellationToken);
    }

    public async Task<CampApplication> AddAsync(CampApplication application, CancellationToken cancellationToken = default)
    {
        await _context.Applications.AddAsync(application, cancellationToken);
        return application;
    }

    public void Remove(CampApplication application) => _context.Applications.Remove(application);

    public async Task SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        await _context.SaveChangesAsync(cancellationToken);
    }
}
