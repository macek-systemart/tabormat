using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Application.Interfaces;

/// <summary>
/// The consent of a signed-in user to an AI client (D-108), the part of the OAuth sign-in the SPA drives: the page <c>/pripojeni-ai#request=…</c> reads the
/// request, shows the client, the host it returns to, the role and the choice of the access, and approves or denies it. The id of the request is the only
/// tie to the authorization, so it is a secret (256 bits, ten minutes, decided once).
/// </summary>
public interface IOAuthConsentService
{
    /// <summary>
    /// What the consent page shows about an open request of this user's sign-in; 404 when it does not exist, has been decided or has expired.
    /// <paramref name="authenticatedAt"/> is when the user entered the password the session follows from (<see cref="ICurrentUserService.AuthenticatedAt"/>).
    /// </summary>
    Task<(OAuthRequestResponse? Response, string? Error, int StatusCode)> GetRequestAsync(
        Guid userId, string requestId, DateTime? authenticatedAt, CancellationToken cancellationToken);

    /// <summary>
    /// Approves the request with the access the user chose (never more than the application asked for); the answer is the address to send the browser to.
    /// A sign-in that is not a recent one (the password was entered more than 15 minutes ago, or the session was renewed since) approves only with the
    /// password of the account: 403 without it or with a wrong one, 429 when the counters of the login lock the attempt; the request stays open in all three.
    /// </summary>
    Task<(OAuthRedirectResponse? Response, string? Error, int StatusCode)> ApproveAsync(
        Guid userId, string requestId, McpAccess chosenAccess, string? password, DateTime? authenticatedAt, string clientNetwork, CancellationToken cancellationToken);

    /// <summary>Denies the request (<c>access_denied</c>); the answer is the address to send the browser to.</summary>
    Task<(OAuthRedirectResponse? Response, string? Error, int StatusCode)> DenyAsync(Guid userId, string requestId, CancellationToken cancellationToken);
}
