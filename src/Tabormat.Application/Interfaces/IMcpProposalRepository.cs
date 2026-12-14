using Tabormat.Domain.Entities;
using Tabormat.Shared.Enums;

namespace Tabormat.Application.Interfaces;

/// <summary>The proposals of AI assistants (D-123): saved by a tool, decided by the user in the app. A user reaches only the own proposals.</summary>
public interface IMcpProposalRepository
{
    Task AddAsync(McpProposal proposal, CancellationToken cancellationToken = default);

    /// <summary>The proposal of the user, or null when it does not exist or is somebody else's.</summary>
    Task<McpProposal?> GetOwnAsync(Guid id, Guid userId, CancellationToken cancellationToken = default);

    /// <summary>The proposals of the user, the newest first; <paramref name="status"/> narrows them, <paramref name="kind"/> and <paramref name="targetId"/> narrow them to one kind and one target.</summary>
    Task<List<McpProposal>> ListOwnAsync(Guid userId, McpProposalStatus? status, string? kind, Guid? targetId, int take, CancellationToken cancellationToken = default);

    /// <summary>The proposals of the user that wait for a decision.</summary>
    Task<int> CountPendingAsync(Guid userId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Takes a waiting proposal for applying, atomically: true for exactly one of any number of simultaneous calls, false when it is no longer waiting. Its status is Applied from then on; a
    /// failed application gives it back with <see cref="ReleaseAsync"/>. <paramref name="automatic"/> marks a proposal taken by the automatic use of proposals, with no click
    /// (<see cref="McpProposal.AppliedAutomatically"/>).
    /// </summary>
    Task<bool> TryClaimAsync(Guid id, Guid userId, DateTime now, bool automatic = false, CancellationToken cancellationToken = default);

    /// <summary>Gives a claimed proposal back to waiting (the application of its change failed, so nothing was changed); it is no longer marked as applied automatically.</summary>
    Task ReleaseAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary>Throws a waiting proposal away, atomically; false when it is no longer waiting.</summary>
    Task<bool> TryDiscardAsync(Guid id, Guid userId, DateTime now, CancellationToken cancellationToken = default);

    /// <summary>
    /// Claims the right to e-mail the user about the waiting proposals: true when no e-mail was sent in the last <paramref name="window"/> (and marks <paramref name="proposalId"/> as the one it
    /// was sent for), false when one went out recently, so the proposals of one batch share one e-mail.
    /// </summary>
    Task<bool> TryClaimNotificationAsync(Guid userId, Guid proposalId, DateTime now, TimeSpan window, CancellationToken cancellationToken = default);

    /// <summary>Removes the proposals made before <paramref name="before"/> and those of deleted accounts.</summary>
    Task<int> PurgeAsync(DateTime before, CancellationToken cancellationToken = default);
}
