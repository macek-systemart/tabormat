using Tabormat.Domain.Entities;

namespace Tabormat.Application.Interfaces;

/// <summary>Storage of the messages downloaded from the mailboxes of organizers (D-100).</summary>
public interface IInboundMailRepository
{
    Task AddMessageAsync(InboundMessage message, CancellationToken cancellationToken = default);

    Task SaveChangesAsync(CancellationToken cancellationToken = default);
}
