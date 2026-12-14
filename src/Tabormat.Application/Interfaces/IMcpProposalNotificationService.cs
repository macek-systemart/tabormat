using Tabormat.Domain.Entities;

namespace Tabormat.Application.Interfaces;

/// <summary>
/// The e-mail to a user that an AI application proposed a change (D-123). It says which application and how many proposals wait, and links to the page where they are decided; it never says what
/// a proposal contains. One e-mail covers the proposals of a quarter of an hour. A courtesy that must not fail what it follows: the caller catches whatever it throws.
/// </summary>
public interface IMcpProposalNotificationService
{
    /// <summary>Queues the e-mail unless one went out within the window; false when none was queued (one went out recently, nobody to send it to, or the queue did not take it).</summary>
    Task<bool> NotifyAsync(McpProposal proposal, CancellationToken cancellationToken = default);
}
