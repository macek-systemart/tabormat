using Microsoft.EntityFrameworkCore;
using Tabormat.Application.Interfaces;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Data;

namespace Tabormat.Infrastructure.Repositories;

public class ReplySnippetRepository(TabormatDbContext context) : IReplySnippetRepository
{
    public Task<List<OrganizerReplySnippet>> GetByOrganizerIdAsync(Guid organizerId, CancellationToken cancellationToken = default) =>
        context.OrganizerReplySnippets
            .Where(s => s.OrganizerId == organizerId)
            .OrderBy(s => s.SortOrder)
            .ThenBy(s => s.CreatedAt)
            .ThenBy(s => s.Id)
            .ToListAsync(cancellationToken);

    public Task<OrganizerReplySnippet?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
        context.OrganizerReplySnippets.FirstOrDefaultAsync(s => s.Id == id, cancellationToken);

    public async Task<OrganizerReplySnippet> AddAsync(OrganizerReplySnippet snippet, CancellationToken cancellationToken = default)
    {
        await context.OrganizerReplySnippets.AddAsync(snippet, cancellationToken);
        return snippet;
    }

    public void Remove(OrganizerReplySnippet snippet) => context.OrganizerReplySnippets.Remove(snippet);

    public Task SaveChangesAsync(CancellationToken cancellationToken = default) => context.SaveChangesAsync(cancellationToken);
}
