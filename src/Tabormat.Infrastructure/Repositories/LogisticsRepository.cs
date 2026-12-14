using Microsoft.EntityFrameworkCore;
using Tabormat.Application.Interfaces;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Data;

namespace Tabormat.Infrastructure.Repositories;

public class LogisticsRepository(TabormatDbContext context) : ILogisticsRepository
{
    public Task<List<CampTransportOption>> GetOptionsByCampIdAsync(Guid campId, CancellationToken cancellationToken = default) =>
        context.CampTransportOptions
            .AsNoTracking()
            .Where(o => o.CampId == campId)
            .OrderBy(o => o.Direction)
            .ThenBy(o => o.Time)
            .ThenBy(o => o.Name)
            .ThenBy(o => o.Id)
            .ToListAsync(cancellationToken);

    public Task<CampTransportOption?> GetOptionByIdAsync(Guid optionId, CancellationToken cancellationToken = default) =>
        context.CampTransportOptions.FirstOrDefaultAsync(o => o.Id == optionId, cancellationToken);

    public Task<int> CountOptionsAsync(Guid campId, CancellationToken cancellationToken = default) =>
        context.CampTransportOptions.CountAsync(o => o.CampId == campId, cancellationToken);

    public Task<bool> HasOptionsAsync(Guid campId, CancellationToken cancellationToken = default) =>
        context.CampTransportOptions.AnyAsync(o => o.CampId == campId, cancellationToken);

    public async Task<Dictionary<Guid, int>> CountChosenByOptionAsync(Guid campId, CancellationToken cancellationToken = default)
    {
        var chosen = context.ApplicationLogistics
            .AsNoTracking()
            .Where(l => l.Application.CampId == campId);
        var outbound = await chosen.Where(l => l.OutboundOptionId != null)
            .GroupBy(l => l.OutboundOptionId!.Value).Select(g => new { Id = g.Key, Count = g.Count() }).ToListAsync(cancellationToken);
        var back = await chosen.Where(l => l.ReturnOptionId != null)
            .GroupBy(l => l.ReturnOptionId!.Value).Select(g => new { Id = g.Key, Count = g.Count() }).ToListAsync(cancellationToken);

        // An option is for one direction only, so the two lists never share an id; the sum keeps the method right if that ever changes.
        return outbound.Concat(back).GroupBy(x => x.Id).ToDictionary(g => g.Key, g => g.Sum(x => x.Count));
    }

    public Task<bool> IsOptionChosenAsync(Guid optionId, CancellationToken cancellationToken = default) =>
        context.ApplicationLogistics.AnyAsync(l => l.OutboundOptionId == optionId || l.ReturnOptionId == optionId, cancellationToken);

    public async Task AddOptionAsync(CampTransportOption option, CancellationToken cancellationToken = default) =>
        await context.CampTransportOptions.AddAsync(option, cancellationToken);

    public void RemoveOption(CampTransportOption option) => context.CampTransportOptions.Remove(option);

    public Task<ApplicationLogistics?> GetByApplicationIdAsync(Guid applicationId, CancellationToken cancellationToken = default) =>
        context.ApplicationLogistics
            .Include(l => l.AuthorizedPersons)
            .FirstOrDefaultAsync(l => l.ApplicationId == applicationId, cancellationToken);

    public async Task<Dictionary<Guid, ApplicationLogistics>> GetByApplicationIdsAsync(IReadOnlyCollection<Guid> applicationIds, CancellationToken cancellationToken = default) =>
        applicationIds.Count == 0
            ? []
            : await context.ApplicationLogistics
                .AsNoTracking()
                .Where(l => applicationIds.Contains(l.ApplicationId))
                .ToDictionaryAsync(l => l.ApplicationId, cancellationToken);

    public async Task AddAsync(ApplicationLogistics logistics, CancellationToken cancellationToken = default) =>
        await context.ApplicationLogistics.AddAsync(logistics, cancellationToken);

    public void ReplacePersons(ApplicationLogistics logistics, IReadOnlyList<AuthorizedPickupPerson> persons)
    {
        // Added explicitly: a row with a key it already carries, found only through the navigation, would be tracked as modified and the save would update a row that is not there.
        context.AuthorizedPickupPersons.RemoveRange(logistics.AuthorizedPersons.ToList());
        foreach (var person in persons)
        {
            person.ApplicationLogisticsId = logistics.Id;
        }

        context.AuthorizedPickupPersons.AddRange(persons);
    }

    public Task SaveChangesAsync(CancellationToken cancellationToken = default) => context.SaveChangesAsync(cancellationToken);
}
