using Tabormat.Shared.DTOs;

namespace Tabormat.Application.Interfaces;

/// <summary>
/// The sign-in and the registration of parents with their Google account (OpenID Connect, the code flow with PKCE, a nonce and a state) and the linking of
/// a Google account to the account of a signed-in parent. The browser goes to Google and back to the callback of the API, which ends in a one-time ticket in
/// the fragment of a page of the SPA; the ticket opens the session only together with the binding the tab kept from the start. Accounts of organizers never
/// sign in this way.
/// </summary>
public interface IGoogleSignInService
{
    /// <summary>A sign-in or a registration: the address of Google's page and the binding of the tab. 409 while the sign-in with Google is off.</summary>
    Task<(GoogleSignInStartResponse? Response, string? Error, int StatusCode)> StartAsync(string? returnUrl, CancellationToken cancellationToken = default);

    /// <summary>The linking of a Google account to the signed-in parent; it needs a recent sign-in (403 otherwise).</summary>
    Task<(GoogleSignInStartResponse? Response, string? Error, int StatusCode)> StartLinkAsync(Guid userId, DateTime? authenticatedAt, CancellationToken cancellationToken = default);

    /// <summary>The ticket and the binding of a sign-in: the session (400 for a ticket that is gone, used, foreign or of a linking).</summary>
    Task<(GoogleSignInCompleteResponse? Response, string? Error, int StatusCode)> CompleteAsync(GoogleSignInCompleteRequest request, CancellationToken cancellationToken = default);

    /// <summary>The ticket and the binding of a linking of the signed-in parent: the Google account is linked (400 for a ticket that is not his, 409 for a Google account of somebody else).</summary>
    Task<(string? Error, int StatusCode)> CompleteLinkAsync(Guid userId, GoogleSignInCompleteRequest request, CancellationToken cancellationToken = default);

    /// <summary>Unlinks the Google account; an account without a password keeps it (409), it would have no way in.</summary>
    Task<(string? Error, int StatusCode)> UnlinkAsync(Guid userId, CancellationToken cancellationToken = default);

    /// <summary>How the user signs in (password, Google) and whether the session is recent.</summary>
    Task<SignInMethodsResponse?> GetSignInMethodsAsync(Guid userId, DateTime? authenticatedAt, CancellationToken cancellationToken = default);
}
