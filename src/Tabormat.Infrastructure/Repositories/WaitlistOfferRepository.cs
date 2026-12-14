using Microsoft.EntityFrameworkCore;
using Tabormat.Application.Interfaces;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Data;
using Tabormat.Shared.Enums;

namespace Tabormat.Infrastructure.Repositories;

public class WaitlistOfferRepository : IWaitlistOfferRepository
{
    private readonly TabormatDbContext _context;

    public WaitlistOfferRepository(TabormatDbContext context)
    {
        _context = context;
    }

    public async Task AddAsync(WaitlistOffer offer, CancellationToken cancellationToken = default) =>
        await _context.WaitlistOffers.AddAsync(offer, cancellationToken);

    public async Task<List<WaitlistOffer>> GetPendingByApplicationIdsAsync(IReadOnlyCollection<Guid> applicationIds, CancellationToken cancellationToken = default)
    {
        if (applicationIds.Count == 0)
        {
            return [];
        }

        var ids = applicationIds.ToList();
        return await _context.WaitlistOffers
            .Where(o => ids.Contains(o.ApplicationId) && o.Status == WaitlistOfferStatus.Pending)
            .ToListAsync(cancellationToken);
    }

    public async Task<Dictionary<Guid, WaitlistOffer>> GetLatestByApplicationIdsAsync(IReadOnlyCollection<Guid> applicationIds, CancellationToken cancellationToken = default)
    {
        if (applicationIds.Count == 0)
        {
            return [];
        }

        var ids = applicationIds.ToList();
        var offers = await _context.WaitlistOffers
            .AsNoTracking()
            .Where(o => ids.Contains(o.ApplicationId))
            .ToListAsync(cancellationToken);
        // The newest by the time of the offer; the id only settles two offers made in the same instant (they cannot both be open).
        return offers
            .GroupBy(o => o.ApplicationId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(o => o.OfferedAt).ThenByDescending(o => o.Id).First());
    }

    public async Task<List<Guid>> GetDueIdsAsync(DateTime now, int take, CancellationToken cancellationToken = default)
    {
        return await _context.WaitlistOffers
            .AsNoTracking()
            .Where(o => o.Status == WaitlistOfferStatus.Pending && o.ExpiresAt <= now)
            .OrderBy(o => o.ExpiresAt)
            .ThenBy(o => o.Id)
            .Select(o => o.Id)
            .Take(take)
            .ToListAsync(cancellationToken);
    }

    public async Task<WaitlistOffer?> GetByIdWithContextAsync(Guid offerId, CancellationToken cancellationToken = default)
    {
        return await _context.WaitlistOffers
            .Include(o => o.Application).ThenInclude(a => a.Parent)
            .Include(o => o.Application).ThenInclude(a => a.Camp).ThenInclude(c => c.Organizer)
            .FirstOrDefaultAsync(o => o.Id == offerId, cancellationToken);
    }

    public async Task SaveChangesAsync(CancellationToken cancellationToken = default) =>
        await _context.SaveChangesAsync(cancellationToken);
}
