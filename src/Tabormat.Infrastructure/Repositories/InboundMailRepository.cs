using Tabormat.Application.Interfaces;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Data;

namespace Tabormat.Infrastructure.Repositories;

public class InboundMailRepository : IInboundMailRepository
{
    private readonly TabormatDbContext _context;

    public InboundMailRepository(TabormatDbContext context)
    {
        _context = context;
    }

    public async Task AddMessageAsync(InboundMessage message, CancellationToken cancellationToken = default) =>
        await _context.InboundMessages.AddAsync(message, cancellationToken);

    public Task SaveChangesAsync(CancellationToken cancellationToken = default) =>
        _context.SaveChangesAsync(cancellationToken);
}
