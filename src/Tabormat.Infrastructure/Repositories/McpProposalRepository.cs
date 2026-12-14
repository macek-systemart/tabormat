using Microsoft.EntityFrameworkCore;
using Tabormat.Application.Interfaces;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Data;
using Tabormat.Shared.Enums;

namespace Tabormat.Infrastructure.Repositories;

public class McpProposalRepository(TabormatDbContext context) : IMcpProposalRepository
{
    public async Task AddAsync(McpProposal proposal, CancellationToken cancellationToken = default)
    {
        context.McpProposals.Add(proposal);
        await context.SaveChangesAsync(cancellationToken);
    }

    public Task<McpProposal?> GetOwnAsync(Guid id, Guid userId, CancellationToken cancellationToken = default) =>
        context.McpProposals.AsNoTracking().FirstOrDefaultAsync(p => p.Id == id && p.UserId == userId, cancellationToken);

    public Task<List<McpProposal>> ListOwnAsync(
        Guid userId, McpProposalStatus? status, string? kind, Guid? targetId, int take, CancellationToken cancellationToken = default) =>
        context.McpProposals.AsNoTracking()
            .Where(p => p.UserId == userId
                && (status == null || p.Status == status)
                && (kind == null || p.Kind == kind)
                && (targetId == null || p.TargetId == targetId))
            .OrderByDescending(p => p.CreatedAt)
            .Take(take)
            .ToListAsync(cancellationToken);

    public Task<int> CountPendingAsync(Guid userId, CancellationToken cancellationToken = default) =>
        context.McpProposals.CountAsync(p => p.UserId == userId && p.Status == McpProposalStatus.Pending, cancellationToken);

    public async Task<bool> TryClaimAsync(Guid id, Guid userId, DateTime now, bool automatic = false, CancellationToken cancellationToken = default) =>
        await context.McpProposals
            .Where(p => p.Id == id && p.UserId == userId && p.Status == McpProposalStatus.Pending)
            .ExecuteUpdateAsync(set => set
                .SetProperty(p => p.Status, McpProposalStatus.Applied)
                .SetProperty(p => p.DecidedAt, now)
                .SetProperty(p => p.AppliedAutomatically, automatic), cancellationToken) == 1;

    public async Task ReleaseAsync(Guid id, CancellationToken cancellationToken = default) =>
        await context.McpProposals
            .Where(p => p.Id == id && p.Status == McpProposalStatus.Applied)
            .ExecuteUpdateAsync(set => set
                .SetProperty(p => p.Status, McpProposalStatus.Pending)
                .SetProperty(p => p.DecidedAt, (DateTime?)null)
                .SetProperty(p => p.AppliedAutomatically, false), cancellationToken);

    public async Task<bool> TryDiscardAsync(Guid id, Guid userId, DateTime now, CancellationToken cancellationToken = default) =>
        await context.McpProposals
            .Where(p => p.Id == id && p.UserId == userId && p.Status == McpProposalStatus.Pending)
            .ExecuteUpdateAsync(set => set.SetProperty(p => p.Status, McpProposalStatus.Discarded).SetProperty(p => p.DecidedAt, now), cancellationToken) == 1;

    public async Task<bool> TryClaimNotificationAsync(Guid userId, Guid proposalId, DateTime now, TimeSpan window, CancellationToken cancellationToken = default)
    {
        var since = now - window;
        // One statement decides: no proposal of the user was notified within the window. Two proposals made at once may both pass; the e-mail then goes twice at worst, never zero times.
        var recent = await context.McpProposals.AnyAsync(p => p.UserId == userId && p.NotifiedAt != null && p.NotifiedAt > since, cancellationToken);
        if (recent)
        {
            return false;
        }

        await context.McpProposals.Where(p => p.Id == proposalId).ExecuteUpdateAsync(set => set.SetProperty(p => p.NotifiedAt, now), cancellationToken);
        return true;
    }

    public Task<int> PurgeAsync(DateTime before, CancellationToken cancellationToken = default) =>
        context.McpProposals.Where(p => p.CreatedAt < before || p.User.DeletedAt != null).ExecuteDeleteAsync(cancellationToken);
}
