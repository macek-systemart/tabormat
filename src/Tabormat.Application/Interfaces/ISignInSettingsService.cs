using Tabormat.Shared.DTOs;

namespace Tabormat.Application.Interfaces;

/// <summary>
/// The page "Přihlášení rodičů": the owner of the instance enters the OAuth client of the organization's Google project, and the sign-in with Google is on.
/// Only an account with the profile of an organizer may read and change it (the administrator passes the policy and is refused here). The client secret is
/// stored encrypted (<c>ISecretProtector</c>) and never sent back; without the key of the secrets nothing can be saved. A save and the turning off go to the
/// audit of the instance.
/// </summary>
public interface ISignInSettingsService
{
    Task<(SignInSettingsResponse? Response, string? Error, int StatusCode)> GetAsync(Guid userId, CancellationToken cancellationToken = default);

    /// <summary>Saves the client ID and, when the request has one, a new secret (an empty one keeps the stored). 400 for a client ID that is not Google's or a missing secret, 409 without the key of the secrets.</summary>
    Task<(SignInSettingsResponse? Response, string? Error, int StatusCode)> UpdateAsync(
        Guid userId, UpdateSignInSettingsRequest request, string clientNetwork, CancellationToken cancellationToken = default);

    /// <summary>Turns the sign-in with Google off: the client ID and the secret are removed. The Google accounts tied to parents stay and work again once it is set up again.</summary>
    Task<(SignInSettingsResponse? Response, string? Error, int StatusCode)> TurnOffAsync(Guid userId, string clientNetwork, CancellationToken cancellationToken = default);

    /// <summary>Whether parents can sign in with Google now: both values are saved, the instance has the key of the secrets and it is not the public demo.</summary>
    Task<bool> IsGoogleOnAsync(CancellationToken cancellationToken = default);
}
