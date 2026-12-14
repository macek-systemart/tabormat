using Tabormat.Domain.Entities;

namespace Tabormat.Application.Interfaces;

public interface IReplySnippetRepository
{
    /// <summary>The quick replies of an organizer in the order he keeps them (by <see cref="OrganizerReplySnippet.SortOrder"/>, then by creation).</summary>
    Task<List<OrganizerReplySnippet>> GetByOrganizerIdAsync(Guid organizerId, CancellationToken cancellationToken = default);

    Task<OrganizerReplySnippet?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);

    Task<OrganizerReplySnippet> AddAsync(OrganizerReplySnippet snippet, CancellationToken cancellationToken = default);

    void Remove(OrganizerReplySnippet snippet);

    Task SaveChangesAsync(CancellationToken cancellationToken = default);
}
