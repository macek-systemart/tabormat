using Tabormat.Application.Interfaces;
using Tabormat.Domain.Entities;
using Tabormat.Shared.Enums;
using Tabormat.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Tabormat.Infrastructure.Repositories;

public class ApplicationDocumentRepository : IApplicationDocumentRepository
{
    private readonly TabormatDbContext _context;

    public ApplicationDocumentRepository(TabormatDbContext context)
    {
        _context = context;
    }

    public async Task<ApplicationDocument?> GetByApplicationAndRequiredDocumentAsync(
        Guid applicationId,
        Guid requiredDocumentId,
        ApplicationDocumentStatus? status = null,
        CancellationToken cancellationToken = default)
    {
        var query = _context.ApplicationDocuments
            .Where(d => d.ApplicationId == applicationId && d.RequiredDocumentId == requiredDocumentId);

        if (status.HasValue)
        {
            query = query.Where(d => d.Status == status.Value);
        }

        return await query
            .OrderByDescending(d => d.UploadedAt)
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<ApplicationDocument?> GetByIdWithNavigationAsync(Guid documentId, CancellationToken cancellationToken = default)
    {
        return await _context.ApplicationDocuments
            .Include(d => d.Application)
                .ThenInclude(a => a.Camp)
                    .ThenInclude(c => c.Organizer)
            .Include(d => d.Application)
                .ThenInclude(a => a.Parent)
            .Include(d => d.RequiredDocument)
            .FirstOrDefaultAsync(d => d.Id == documentId, cancellationToken);
    }

    public async Task<List<ApplicationDocument>> GetByApplicationIdAsync(Guid applicationId, CancellationToken cancellationToken = default)
    {
        return await _context.ApplicationDocuments
            .Include(d => d.RequiredDocument)
            .Where(d => d.ApplicationId == applicationId)
            .OrderByDescending(d => d.UploadedAt)
            .ToListAsync(cancellationToken);
    }

    public async Task<List<ApplicationDocument>> GetReusableOfParentAsync(Guid parentId, Guid? exceptApplicationId, CancellationToken cancellationToken = default)
    {
        return await _context.ApplicationDocuments
            .Include(d => d.RequiredDocument)
            .Include(d => d.Application)
                .ThenInclude(a => a.Camp)
            .Where(d => d.Application.ParentId == parentId
                && d.Status != ApplicationDocumentStatus.Rejected
                && (exceptApplicationId == null || d.ApplicationId != exceptApplicationId))
            .OrderByDescending(d => d.UploadedAt)
            .ToListAsync(cancellationToken);
    }

    public async Task<List<ApplicationDocument>> GetByApplicationIdsAsync(IReadOnlyCollection<Guid> applicationIds, CancellationToken cancellationToken = default)
    {
        return await _context.ApplicationDocuments
            .Where(d => applicationIds.Contains(d.ApplicationId))
            .OrderByDescending(d => d.UploadedAt)
            .ToListAsync(cancellationToken);
    }

    public async Task<int> CountByOrganizerIdAndStatusAsync(Guid organizerId, ApplicationDocumentStatus status, CancellationToken cancellationToken = default)
    {
        return await OfOrganizer(organizerId, status).CountAsync(cancellationToken);
    }

    public async Task<(List<ApplicationDocument> Items, int TotalCount)> GetByOrganizerIdAndStatusAsync(
        Guid organizerId,
        ApplicationDocumentStatus status,
        Guid? campId,
        int page,
        int pageSize,
        string? sortBy,
        CancellationToken cancellationToken = default)
    {
        var query = OfOrganizer(organizerId, status);
        if (campId.HasValue)
        {
            query = query.Where(d => d.Application.CampId == campId.Value);
        }

        var totalCount = await query.CountAsync(cancellationToken);

        // The id breaks ties, so the pages and the order the detail's Previous / Next follow are stable.
        var sort = ListSort.Parse(sortBy);
        IOrderedQueryable<ApplicationDocument> ordered = (sort.Key, sort.Descending) switch
        {
            ("uploadedat", true) => query.OrderByDescending(d => d.UploadedAt),
            ("camp", false) => query.OrderBy(d => d.Application.Camp.StartDate).ThenBy(d => d.Application.Camp.Name).ThenBy(d => d.UploadedAt),
            ("camp", true) => query.OrderByDescending(d => d.Application.Camp.StartDate).ThenByDescending(d => d.Application.Camp.Name).ThenBy(d => d.UploadedAt),
            _ => query.OrderBy(d => d.UploadedAt)
        };

        var items = await ordered
            .ThenBy(d => d.Id)
            .Include(d => d.Application)
                .ThenInclude(a => a.Camp)
            .Include(d => d.RequiredDocument)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        return (items, totalCount);
    }

    // The dashboard tile and the review queue (B-032) count and list the same documents: those of the organizer's
    // camps in submitted applications (an unsubmitted draft does not exist for the organizer, D-019).
    private IQueryable<ApplicationDocument> OfOrganizer(Guid organizerId, ApplicationDocumentStatus status) =>
        _context.ApplicationDocuments
            .Where(d => d.Status == status)
            .Where(d => d.Application.Camp.OrganizerId == organizerId && d.Application.SubmittedAt != null);

    public async Task<ApplicationDocument> AddAsync(ApplicationDocument document, CancellationToken cancellationToken = default)
    {
        await _context.ApplicationDocuments.AddAsync(document, cancellationToken);
        return document;
    }

    public void Remove(ApplicationDocument document) => _context.ApplicationDocuments.Remove(document);

    public async Task SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        await _context.SaveChangesAsync(cancellationToken);
    }
}
