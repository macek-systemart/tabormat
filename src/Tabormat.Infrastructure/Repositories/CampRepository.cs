using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Data;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;
using Microsoft.EntityFrameworkCore;

namespace Tabormat.Infrastructure.Repositories;

public class CampRepository : ICampRepository
{
    private readonly TabormatDbContext _context;
    private readonly TimeProvider _timeProvider;

    public CampRepository(TabormatDbContext context, TimeProvider? timeProvider = null)
    {
        _context = context;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async Task<bool> OwnsDistinctConsentRevisionsAsync(Guid organizerId, Guid[] revisionIds, CancellationToken cancellationToken) =>
        await _context.OrganizerConsentRevisions.Where(r => r.OrganizerId == organizerId && revisionIds.Contains(r.Id))
            .Select(r => r.TemplateId).Distinct().CountAsync(cancellationToken) == revisionIds.Length;

    public Task LoadPhotosAsync(Camp camp, CancellationToken cancellationToken) =>
        _context.Entry(camp).Collection(c => c.Photos).LoadAsync(cancellationToken);

    // Only read the current cover, poster and photo count AFTER taking the lock. Return only after commit:
    // the caller can then discard the previous file, or the new file if the transaction failed.
    public async Task ExecuteWithMediaLockAsync(Guid campId, Func<Camp?, Task> action, CancellationToken cancellationToken)
    {
        await using var transaction = await _context.Database.BeginTransactionAsync(cancellationToken);
        await _context.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT 1 FROM \"Camps\" WHERE \"Id\" = {campId} FOR UPDATE", cancellationToken);
        var camp = await GetByIdWithOrganizerAsync(campId, cancellationToken);
        if (camp is not null)
            await LoadPhotosAsync(camp, cancellationToken);
        await action(camp);
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task<Camp?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        return await _context.Camps
            .FirstOrDefaultAsync(c => c.Id == id && c.DeletedAt == null, cancellationToken);
    }

    public async Task<Camp?> GetByIdWithOrganizerAsync(Guid id, CancellationToken cancellationToken = default)
    {
        return await _context.Camps
            .Include(c => c.Organizer)
            .FirstOrDefaultAsync(c => c.Id == id && c.DeletedAt == null, cancellationToken);
    }

    public Task<List<CampParentInfoAttachment>> GetParentInfoAttachmentsAsync(Guid campId, CancellationToken cancellationToken = default) =>
        _context.CampParentInfoAttachments.AsNoTracking().Where(f => f.CampId == campId)
            .OrderBy(f => f.CreatedAt).ThenBy(f => f.Id).ToListAsync(cancellationToken);

    public Task<CampParentInfoAttachment?> GetParentInfoAttachmentAsync(Guid campId, Guid attachmentId, CancellationToken cancellationToken = default) =>
        _context.CampParentInfoAttachments.SingleOrDefaultAsync(f => f.CampId == campId && f.Id == attachmentId, cancellationToken);

    public void AddParentInfoAttachment(CampParentInfoAttachment attachment) => _context.CampParentInfoAttachments.Add(attachment);
    public void RemoveParentInfoAttachment(CampParentInfoAttachment attachment) => _context.CampParentInfoAttachments.Remove(attachment);

    public async Task<(List<Camp> Items, int TotalCount)> GetByOrganizerIdAsync(
        Guid organizerId, int page, int pageSize, string sortBy, CancellationToken cancellationToken = default)
    {
        var query = _context.Camps.Where(c => c.OrganizerId == organizerId && c.DeletedAt == null);

        IOrderedQueryable<Camp> ordered = sortBy?.ToLowerInvariant() switch
        {
            "name" => query.OrderBy(c => c.Name),
            "startdate" => query.OrderBy(c => c.StartDate),
            _ => query.OrderByDescending(c => c.CreatedAt)
        };

        var totalCount = await query.CountAsync(cancellationToken);

        // The id breaks ties, so the pages of a list that is read page by page (the MCP tools) neither repeat nor skip a row.
        var items = await ordered
            .ThenBy(c => c.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        return (items, totalCount);
    }

    public async Task<int> CountByOrganizerIdAsync(Guid organizerId, CancellationToken cancellationToken = default)
    {
        return await _context.Camps
            .CountAsync(c => c.OrganizerId == organizerId && c.DeletedAt == null, cancellationToken);
    }

    public async Task<List<Camp>> GetStartingBetweenAsync(Guid organizerId, DateTime from, DateTime to, CancellationToken cancellationToken = default)
    {
        return await _context.Camps
            .Where(c => c.OrganizerId == organizerId && c.DeletedAt == null && c.StartDate >= from && c.StartDate <= to)
            .OrderBy(c => c.StartDate).ThenBy(c => c.Id)
            .ToListAsync(cancellationToken);
    }

    public async Task<int> CountActiveCampsByOrganizerIdAsync(Guid organizerId, CancellationToken cancellationToken = default)
    {
        return await _context.Camps
            .CountAsync(c => c.OrganizerId == organizerId && c.IsRegistrationOpen && c.DeletedAt == null, cancellationToken);
    }

    public async Task<int> CountOccupiedPlacesAsync(Guid campId, CancellationToken cancellationToken = default)
    {
        var heldByApplications = await _context.Applications
            .Where(a => a.CampId == campId)
            .OccupyingPlace()
            .CountAsync(cancellationToken);
        return heldByApplications + await CountPlacesHeldByOffersAsync(campId, cancellationToken);
    }

    // An open offer holds its place only until its time: a moment after ExpiresAt the place is free again, whenever the background service gets to close
    // the offer (a count that depended on the service having run would let the answer to a request depend on the clock of a job). D-129.
    public async Task<int> CountPlacesHeldByOffersAsync(Guid campId, CancellationToken cancellationToken = default)
    {
        var now = _timeProvider.GetUtcNow().UtcDateTime;
        return await _context.WaitlistOffers
            .Where(o => o.Status == WaitlistOfferStatus.Pending && o.ExpiresAt > now && o.Application.CampId == campId)
            .CountAsync(cancellationToken);
    }

    public async Task<bool> HasSubmittedApplicationsAsync(Guid campId, CancellationToken cancellationToken = default)
    {
        return await _context.Applications
            .Where(a => a.CampId == campId)
            .Submitted()
            .AnyAsync(cancellationToken);
    }

    public async Task<int> CountWaitingWithoutOfferAsync(Guid campId, CancellationToken cancellationToken = default)
    {
        var now = _timeProvider.GetUtcNow().UtcDateTime;
        return await _context.Applications
            .Where(a => a.CampId == campId && a.Status == ApplicationStatus.Waitlisted)
            .Submitted()
            .CountAsync(a => !_context.WaitlistOffers.Any(o => o.ApplicationId == a.Id && o.Status == WaitlistOfferStatus.Pending && o.ExpiresAt > now), cancellationToken);
    }

    public async Task ExecuteWithCampLockAsync(Guid campId, Func<CampLockState, Task> action, CancellationToken cancellationToken = default)
    {
        async Task LockAndRunAsync()
        {
            await _context.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT 1 FROM \"Camps\" WHERE \"Id\" = {campId} FOR UPDATE", cancellationToken);

            // Read once the lock is held (a separate statement, so it sees what the one who held the lock before committed): the entity the caller loaded
            // earlier may carry a capacity that has been changed since (D-133). Not tracked, so it does not touch the entity the caller works with.
            var state = await _context.Camps.AsNoTracking()
                .Where(c => c.Id == campId)
                .Select(c => new CampLockState(c.Capacity, c.AllowWaitlist, c.WaitlistOfferDays))
                .SingleOrDefaultAsync(cancellationToken)
                ?? throw new InvalidOperationException($"The event {campId} does not exist any more.");
            await action(state);
        }

        if (_context.Database.CurrentTransaction is not null)
        {
            // Joins the caller's transaction (e.g. a status change committed together with its e-mail, D-023): the
            // lock is held until that transaction ends.
            await LockAndRunAsync();
            return;
        }

        await using var transaction = await _context.Database.BeginTransactionAsync(cancellationToken);
        await LockAndRunAsync();
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task<(bool HasCustomFields, bool HasRequiredDocuments)> GetApplicationStepsAsync(
        Guid campId, CancellationToken cancellationToken = default)
    {
        var hasCustomFields = await _context.CustomFields.AnyAsync(f => f.CampId == campId, cancellationToken);
        var hasRequiredDocuments = await _context.CampRequiredDocuments.AnyAsync(d => d.CampId == campId, cancellationToken);
        return (hasCustomFields, hasRequiredDocuments);
    }

    public Task<bool> HasTransportOptionsAsync(Guid campId, CancellationToken cancellationToken = default) =>
        _context.CampTransportOptions.AnyAsync(o => o.CampId == campId, cancellationToken);

    public async Task<GenderBreakdownResponse> GetGenderBreakdownByCampIdAsync(Guid campId, CancellationToken cancellationToken = default)
    {
        var genderCounts = await _context.Applications
            .Where(a => a.CampId == campId)
            .OccupyingPlace()
            .Join(
                _context.ChildInfos,
                a => a.Id,
                ci => ci.ApplicationId,
                (a, ci) => ci.Gender)
            .GroupBy(g => g)
            .Select(g => new { Gender = g.Key, Count = g.Count() })
            .ToListAsync(cancellationToken);

        return new GenderBreakdownResponse
        {
            MaleCount = genderCounts.FirstOrDefault(g => g.Gender == Gender.Male)?.Count ?? 0,
            FemaleCount = genderCounts.FirstOrDefault(g => g.Gender == Gender.Female)?.Count ?? 0,
            OtherCount = genderCounts.FirstOrDefault(g => g.Gender == Gender.Other)?.Count ?? 0
        };
    }

    public async Task<Dictionary<Guid, CampApplicationStats>> GetApplicationStatsAsync(List<Guid> campIds, CancellationToken cancellationToken = default)
    {
        if (campIds.Count == 0)
        {
            return new Dictionary<Guid, CampApplicationStats>();
        }

        var occupying = _context.Applications.Where(a => campIds.Contains(a.CampId)).OccupyingPlace();

        var statusCounts = await occupying
            .GroupBy(a => new { a.CampId, a.Status })
            .Select(g => new { g.Key.CampId, g.Key.Status, Count = g.Count() })
            .ToListAsync(cancellationToken);

        var genderCounts = await occupying
            .Join(_context.ChildInfos, a => a.Id, c => c.ApplicationId, (a, c) => new { a.CampId, c.Gender })
            .GroupBy(x => new { x.CampId, x.Gender })
            .Select(g => new { g.Key.CampId, g.Key.Gender, Count = g.Count() })
            .ToListAsync(cancellationToken);

        // The places an open offer holds count as taken as well (D-129), the same as CountOccupiedPlacesAsync does.
        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var heldByOffers = await _context.WaitlistOffers
            .Where(o => o.Status == WaitlistOfferStatus.Pending && o.ExpiresAt > now && campIds.Contains(o.Application.CampId))
            .GroupBy(o => o.Application.CampId)
            .Select(g => new { CampId = g.Key, Count = g.Count() })
            .ToListAsync(cancellationToken);

        // The waiting applications that no open offer holds a place for (a pending offer whose time has passed is no offer): who a free place can still be offered to (D-133).
        var waitingWithoutOffer = await _context.Applications
            .Where(a => campIds.Contains(a.CampId) && a.Status == ApplicationStatus.Waitlisted)
            .Submitted()
            .Where(a => !_context.WaitlistOffers.Any(o => o.ApplicationId == a.Id && o.Status == WaitlistOfferStatus.Pending && o.ExpiresAt > now))
            .GroupBy(a => a.CampId)
            .Select(g => new { CampId = g.Key, Count = g.Count() })
            .ToListAsync(cancellationToken);

        return campIds.Distinct().ToDictionary(id => id, id =>
        {
            var genders = genderCounts.Where(g => g.CampId == id).ToList();
            return new CampApplicationStats(
                statusCounts.Where(s => s.CampId == id).Sum(s => s.Count) + heldByOffers.Where(h => h.CampId == id).Sum(h => h.Count),
                statusCounts.Where(s => s.CampId == id && s.Status == ApplicationStatus.New).Sum(s => s.Count),
                new GenderBreakdownResponse
                {
                    MaleCount = genders.Where(g => g.Gender == Gender.Male).Sum(g => g.Count),
                    FemaleCount = genders.Where(g => g.Gender == Gender.Female).Sum(g => g.Count),
                    OtherCount = genders.Where(g => g.Gender == Gender.Other).Sum(g => g.Count)
                },
                waitingWithoutOffer.Where(w => w.CampId == id).Sum(w => w.Count));
        });
    }

    public async Task<List<Camp>> GetCampsWithScheduledRegistrationAsync(CancellationToken cancellationToken = default)
    {
        return await _context.Camps
            .Include(c => c.Organizer)
            .Where(c => c.DeletedAt == null && (c.RegistrationOpenFrom != null || c.RegistrationOpenTo != null))
            .ToListAsync(cancellationToken);
    }

    public Task<(List<Camp> Items, int TotalCount)> GetPublicCampsAsync(
        string? search, int? minAge, int? maxAge, DateTime? dateFrom, DateTime? dateTo, string? location,
        int page, int pageSize, string sortBy, Guid? organizerId, CancellationToken cancellationToken = default) =>
        GetCatalogCampsAsync(null, false, search, minAge, maxAge, dateFrom, dateTo, location, page, pageSize, sortBy, organizerId, cancellationToken);

    public Task<(List<Camp> Items, int TotalCount)> GetParentCampsAsync(
        Guid parentId, bool reserved, string? search, int? minAge, int? maxAge, DateTime? dateFrom, DateTime? dateTo, string? location,
        int page, int pageSize, string sortBy, CancellationToken cancellationToken = default) =>
        GetCatalogCampsAsync(parentId, reserved, search, minAge, maxAge, dateFrom, dateTo, location, page, pageSize, sortBy, null, cancellationToken);

    private async Task<(List<Camp> Items, int TotalCount)> GetCatalogCampsAsync(
        Guid? parentId, bool reserved, string? search, int? minAge, int? maxAge, DateTime? dateFrom, DateTime? dateTo, string? location,
        int page, int pageSize, string sortBy, Guid? organizerId, CancellationToken cancellationToken)
    {
        var query = _context.Camps.Include(c => c.Organizer).Where(c => c.DeletedAt == null);
        if (parentId is { } parent)
        {
            var now = _timeProvider.GetUtcNow().UtcDateTime;
            query = reserved
                ? query.Where(c => _context.WaitlistOffers.Any(o => o.Application.CampId == c.Id && o.Application.ParentId == parent &&
                    o.Application.SubmittedAt != null && o.Application.Status == ApplicationStatus.Waitlisted &&
                    o.Status == WaitlistOfferStatus.Pending && o.ExpiresAt > now))
                : query.Where(c => _context.Applications.Any(a => a.CampId == c.Id && a.ParentId == parent && a.SubmittedAt != null &&
                    (a.Status == ApplicationStatus.New || a.Status == ApplicationStatus.PendingCompletion || a.Status == ApplicationStatus.Approved)));
        }
        else
        {
            query = query.Where(c => c.IsRegistrationOpen);
        }

        if (organizerId is { } id)
        {
            query = query.Where(c => c.OrganizerId == id);
        }

        // The search text and the place ignore case, diacritics and surrounding spaces ("sumava " finds "Šumava", D-047).
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            query = query.Where(c => SearchDbFunctions.Unaccent(c.Name).ToLower().Contains(SearchDbFunctions.Unaccent(term).ToLower()) ||
                (c.Description != null && SearchDbFunctions.Unaccent(c.Description).ToLower().Contains(SearchDbFunctions.Unaccent(term).ToLower())));
        }

        if (minAge.HasValue)
        {
            query = query.Where(c => c.MaxAge == null || c.MaxAge >= minAge.Value);
        }

        if (maxAge.HasValue)
        {
            query = query.Where(c => c.MinAge == null || c.MinAge <= maxAge.Value);
        }

        if (dateFrom.HasValue)
        {
            query = query.Where(c => c.EndDate >= dateFrom.Value);
        }

        if (dateTo.HasValue)
        {
            query = query.Where(c => c.StartDate <= dateTo.Value);
        }

        if (!string.IsNullOrWhiteSpace(location))
        {
            var place = location.Trim();
            query = query.Where(c => c.Location != null &&
                SearchDbFunctions.Unaccent(c.Location).ToLower().Contains(SearchDbFunctions.Unaccent(place).ToLower()));
        }

        IOrderedQueryable<Camp> ordered = sortBy?.ToLowerInvariant() switch
        {
            "name" => query.OrderBy(c => c.Name),
            "startdate" => query.OrderBy(c => c.StartDate),
            "price" => query.OrderBy(c => c.Price),
            _ => query.OrderByDescending(c => c.CreatedAt)
        };

        var totalCount = await query.CountAsync(cancellationToken);

        var items = await ordered
            .ThenBy(c => c.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        return (items, totalCount);
    }

    public async Task<Camp?> GetSingleEventAsync(Guid organizerId, DateTime today, CancellationToken cancellationToken = default)
    {
        return await _context.Camps
            .AsNoTracking()
            .Include(c => c.Organizer)
            .Where(c => c.OrganizerId == organizerId && c.DeletedAt == null && c.EndDate >= today)
            .OrderBy(c => c.StartDate)
            .ThenBy(c => c.CreatedAt)
            .ThenBy(c => c.Id)
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<int> CountAllAsync(CancellationToken cancellationToken = default)
    {
        return await _context.Camps.CountAsync(c => c.DeletedAt == null, cancellationToken);
    }

    public async Task<List<EventType>> GetEventTypesAsync(Guid? organizerId, CancellationToken cancellationToken = default)
    {
        var query = _context.Camps.AsNoTracking().Where(c => c.DeletedAt == null);
        if (organizerId is { } id)
        {
            query = query.Where(c => c.OrganizerId == id);
        }

        return await query.Select(c => c.EventType).Distinct().ToListAsync(cancellationToken);
    }

    public async Task<List<EventType>> GetPublicEventTypesAsync(Guid? organizerId, CancellationToken cancellationToken = default)
    {
        return await _context.Camps.AsNoTracking()
            .Where(c => c.DeletedAt == null && c.IsRegistrationOpen && (organizerId == null || c.OrganizerId == organizerId))
            .Select(c => c.EventType)
            .Distinct()
            .ToListAsync(cancellationToken);
    }

    public async Task<Camp> AddAsync(Camp camp, CancellationToken cancellationToken = default)
    {
        await _context.Camps.AddAsync(camp, cancellationToken);
        return camp;
    }

    public async Task SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        await _context.SaveChangesAsync(cancellationToken);
    }
}
