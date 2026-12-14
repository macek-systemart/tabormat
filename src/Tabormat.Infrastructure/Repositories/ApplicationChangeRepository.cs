using Microsoft.EntityFrameworkCore;
using Tabormat.Application.Interfaces;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Data;
using Tabormat.Shared.Enums;

namespace Tabormat.Infrastructure.Repositories;

public class ApplicationChangeRepository(TabormatDbContext context) : IApplicationChangeRepository
{
    public Task AddLogsAsync(IEnumerable<ApplicationChangeLog> logs, CancellationToken cancellationToken = default) =>
        context.ApplicationChangeLogs.AddRangeAsync(logs, cancellationToken);

    public Task<List<ApplicationChangeLog>> GetLogsByApplicationIdAsync(Guid applicationId, CancellationToken cancellationToken = default) =>
        context.ApplicationChangeLogs
            .AsNoTracking()
            .Where(l => l.ApplicationId == applicationId)
            .OrderByDescending(l => l.ChangedAt)
            .ThenByDescending(l => l.Id)
            .ToListAsync(cancellationToken);

    public Task<List<ApplicationChangeLog>> GetUnnotifiedAsync(DateTime changedBefore, int take, CancellationToken cancellationToken = default) =>
        context.ApplicationChangeLogs
            .AsNoTracking()
            .Include(l => l.Application).ThenInclude(a => a.Camp).ThenInclude(c => c.Organizer)
            .Where(l => l.NotifiedAt == null && l.ChangedAt < changedBefore)
            .OrderBy(l => l.ChangedAt)
            .ThenBy(l => l.Id)
            .Take(take)
            .ToListAsync(cancellationToken);

    public Task<int> MarkNotifiedAsync(IReadOnlyCollection<Guid> ids, DateTime now, CancellationToken cancellationToken = default) =>
        context.ApplicationChangeLogs
            .Where(l => ids.Contains(l.Id) && l.NotifiedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(l => l.NotifiedAt, now), cancellationToken);

    public async Task AddRequestAsync(ApplicationChangeRequest request, CancellationToken cancellationToken = default) =>
        await context.ApplicationChangeRequests.AddAsync(request, cancellationToken);

    public Task<ApplicationChangeRequest?> GetRequestByIdAsync(Guid requestId, CancellationToken cancellationToken = default) =>
        context.ApplicationChangeRequests
            .Include(r => r.Application).ThenInclude(a => a.Camp).ThenInclude(c => c.Organizer)
            .Include(r => r.Application).ThenInclude(a => a.Parent)
            .FirstOrDefaultAsync(r => r.Id == requestId, cancellationToken);

    public Task<List<ApplicationChangeRequest>> GetRequestsByApplicationIdAsync(Guid applicationId, CancellationToken cancellationToken = default) =>
        context.ApplicationChangeRequests
            .AsNoTracking()
            .Where(r => r.ApplicationId == applicationId)
            .OrderByDescending(r => r.CreatedAt)
            .ThenByDescending(r => r.Id)
            .ToListAsync(cancellationToken);

    public Task<bool> HasPendingRequestAsync(Guid applicationId, CancellationToken cancellationToken = default) =>
        context.ApplicationChangeRequests.AnyAsync(r => r.ApplicationId == applicationId && r.Status == ChangeRequestStatus.Pending, cancellationToken);

    public async Task<(List<ApplicationChangeRequest> Items, int TotalCount)> GetRequestsByCampIdAsync(
        Guid campId, ChangeRequestStatus? status, int page, int pageSize, CancellationToken cancellationToken = default)
    {
        var query = context.ApplicationChangeRequests
            .AsNoTracking()
            .Include(r => r.Application)
            .Where(r => r.Application.CampId == campId && r.Application.SubmittedAt != null);
        if (status is { } wanted)
        {
            query = query.Where(r => r.Status == wanted);
        }

        var total = await query.CountAsync(cancellationToken);
        var ordered = status == ChangeRequestStatus.Pending
            ? query.OrderBy(r => r.CreatedAt).ThenBy(r => r.Id)
            : query.OrderByDescending(r => r.CreatedAt).ThenByDescending(r => r.Id);
        var items = await ordered.Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(cancellationToken);
        return (items, total);
    }

    public async Task<(List<ApplicationChangeRequest> Items, int TotalCount)> GetPendingByOrganizerIdAsync(
        Guid organizerId, Guid? campId, int page, int pageSize, CancellationToken cancellationToken = default)
    {
        var query = context.ApplicationChangeRequests
            .AsNoTracking()
            .Include(r => r.Application).ThenInclude(a => a.Camp)
            .Where(r => r.Status == ChangeRequestStatus.Pending && r.Application.Camp.OrganizerId == organizerId && r.Application.SubmittedAt != null);
        if (campId is { } camp)
        {
            query = query.Where(r => r.Application.CampId == camp);
        }

        var total = await query.CountAsync(cancellationToken);
        var items = await query.OrderBy(r => r.CreatedAt).ThenBy(r => r.Id).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(cancellationToken);
        return (items, total);
    }

    public async Task<int> CountPendingByOrganizerIdAsync(Guid organizerId, CancellationToken cancellationToken = default) =>
        await context.ApplicationChangeRequests
            .AsNoTracking()
            .CountAsync(r => r.Status == ChangeRequestStatus.Pending && r.Application.Camp.OrganizerId == organizerId && r.Application.SubmittedAt != null, cancellationToken);

    public async Task<Dictionary<Guid, int>> CountPendingByCampIdsAsync(IReadOnlyCollection<Guid> campIds, CancellationToken cancellationToken = default) =>
        await context.ApplicationChangeRequests
            .AsNoTracking()
            .Where(r => r.Status == ChangeRequestStatus.Pending && campIds.Contains(r.Application.CampId))
            .GroupBy(r => r.Application.CampId)
            .Select(g => new { CampId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.CampId, x => x.Count, cancellationToken);

    public Task SaveChangesAsync(CancellationToken cancellationToken = default) => context.SaveChangesAsync(cancellationToken);
}
