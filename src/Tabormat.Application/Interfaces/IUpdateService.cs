using Tabormat.Shared.DTOs;

namespace Tabormat.Application.Interfaces;

/// <summary>
/// The update of the instance for its owner: what the last check of a new version found (never a request to the network of its own) and the deploy
/// hook of Render, which the owner starts at most once in 10 minutes.
/// </summary>
public interface IUpdateService
{
    /// <summary>The state of the update as the server knows it now; the admin may read it, it carries nothing of a tenant.</summary>
    UpdateStatusResponse GetStatus();

    /// <summary>
    /// Starts the deploy hook of Render for the owner <paramref name="userId"/>: the admin is refused (403) before anything else, then the demo (403),
    /// an instance without a hook (409) and a second start within 10 minutes (429). The hook that does not take the request is 502. Every call that
    /// reached the hook is recorded in the audit of the instance with the network of the client.
    /// </summary>
    Task<(bool Started, string? Error, int StatusCode)> TriggerDeployHookAsync(Guid userId, bool isAdmin, string? clientNetwork, CancellationToken cancellationToken = default);
}
