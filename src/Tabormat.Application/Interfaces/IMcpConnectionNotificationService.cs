using Tabormat.Shared.Enums;

namespace Tabormat.Application.Interfaces;

/// <summary>
/// The e-mail to a user that an AI application has been connected to the account (D-112). A consent given in a stolen browser session is the way an attacker
/// gets a lasting access, and the user would otherwise never learn of it: the e-mail goes to the sign-in address after the application has exchanged its code
/// (when the connection became live), for every connection, and says which application, with which access and when, with the link to the list where it is
/// disconnected. It is a courtesy and a safeguard that must not fail what it follows: the caller catches whatever it throws.
/// </summary>
public interface IMcpConnectionNotificationService
{
    /// <summary>
    /// Queues the e-mail; false when there was nobody to send it to (an erased account) or the queue did not take it. <paramref name="details"/> (D-119, D-120) says who the
    /// application is (verified or not, where its data came from), where the code went and until when the connection lasts, so a user who did not connect it
    /// can tell a stranger from a known application; each is a variable of the template of its own.
    /// </summary>
    Task<bool> NotifyConnectedAsync(
        string email, string clientName, McpAccess access, DateTime connectedAtUtc, McpConnectionDetails details, CancellationToken cancellationToken = default);
}

/// <summary>
/// What the e-mail about a new connection tells about the application besides its name. It is the snapshot of the consent kept in the grant (D-120, B-370): what the user
/// approved, not what the client or the list of verified hosts says by the time the application has exchanged its code.
/// </summary>
/// <param name="Verified">The client is the one of a vendor Tabormat knows.</param>
/// <param name="ClientIdHost">The host of the metadata document the client became known by; null for a client that registered itself.</param>
/// <param name="ReturnHost">The host of the address the code was sent to.</param>
/// <param name="ReturnsToThisComputer">That address is on the computer of the user (a loopback address), not on a server somewhere.</param>
/// <param name="ValidUntilUtc">When the connection ends for good (<c>McpGrant.AbsoluteLifetime</c> after the consent).</param>
public sealed record McpConnectionDetails(bool Verified, string? ClientIdHost, string ReturnHost, bool ReturnsToThisComputer, DateTime ValidUntilUtc);
