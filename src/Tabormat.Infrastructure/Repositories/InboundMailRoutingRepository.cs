using Microsoft.EntityFrameworkCore;
using Tabormat.Application.Interfaces;
using Tabormat.Infrastructure.Data;

namespace Tabormat.Infrastructure.Repositories;

/// <summary>
/// The lookups that assign a stored inbound message to a camp and an application (E2c, D-096). Every query is bound to the organizer
/// through the camp (<c>Camp.OrganizerId</c>), and a deleted camp is never matched.
/// </summary>
public class InboundMailRoutingRepository : IInboundMailRoutingRepository
{
    private readonly TabormatDbContext _context;

    public InboundMailRoutingRepository(TabormatDbContext context)
    {
        _context = context;
    }

    public async Task<IReadOnlyList<InboundApplicationRef>> FindApplicationsBySentMessagesAsync(
        Guid organizerId,
        IReadOnlyCollection<Guid> emailMessageIds,
        IReadOnlyCollection<string> providerMessageIds,
        CancellationToken cancellationToken = default) =>
        await _context.ApplicationEmailLogs
            .AsNoTracking()
            .Where(log => ((log.EmailMessageId != null && emailMessageIds.Contains(log.EmailMessageId.Value))
                    || (log.ProviderMessageId != null && providerMessageIds.Contains(log.ProviderMessageId)))
                && log.Application.Camp.OrganizerId == organizerId && log.Application.Camp.DeletedAt == null)
            .Select(log => new InboundApplicationRef(log.ApplicationId, log.Application.CampId))
            .Distinct()
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlySet<Guid>> FindLiveCampIdsAsync(
        Guid organizerId, IReadOnlyCollection<Guid> campIds, CancellationToken cancellationToken = default) =>
        (await _context.Camps
            .AsNoTracking()
            .Where(c => campIds.Contains(c.Id) && c.OrganizerId == organizerId && c.DeletedAt == null)
            .Select(c => c.Id)
            .ToListAsync(cancellationToken))
        .ToHashSet();
}
