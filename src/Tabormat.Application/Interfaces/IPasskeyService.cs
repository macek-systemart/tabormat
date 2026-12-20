using Tabormat.Shared.DTOs;

namespace Tabormat.Application.Interfaces;

/// <summary>
/// Passkeys of parents (WebAuthn, discoverable credentials, ES256 and RS256 only): a signed-in parent adds one to the account right after a sign-in, and anybody
/// signs in with one without typing the e-mail (the passkey says whose it is). The options of each ceremony stay on the server with a random id the browser
/// sends back with the answer; an answer is taken once and within five minutes. Accounts of organizers neither add passkeys nor sign in with one.
/// </summary>
public interface IPasskeyService
{
    /// <summary>The options of a registration of the signed-in parent; it needs a recent sign-in (403 otherwise), an organizer gets 403.</summary>
    Task<(PasskeyOptionsResponse? Response, string? Error, int StatusCode)> StartRegistrationAsync(
        Guid userId, DateTime? authenticatedAt, CancellationToken cancellationToken = default);

    /// <summary>The answer of the authenticator to the options of <see cref="StartRegistrationAsync"/>: the passkey is added (400 for an answer that fails, 409 for a passkey already added).</summary>
    Task<(PasskeyResponse? Response, string? Error, int StatusCode)> RegisterAsync(
        Guid userId, PasskeyRegisterRequest request, CancellationToken cancellationToken = default);

    /// <summary>Deletes a passkey of the user (404 for anything that is not his).</summary>
    Task<(string? Error, int StatusCode)> DeleteAsync(Guid userId, Guid passkeyId, CancellationToken cancellationToken = default);

    /// <summary>The passkeys of the user, the oldest first.</summary>
    Task<List<PasskeyResponse>> ListAsync(Guid userId, CancellationToken cancellationToken = default);

    /// <summary>The options of a sign-in, for no account in particular.</summary>
    Task<PasskeyOptionsResponse> StartSignInAsync(CancellationToken cancellationToken = default);

    /// <summary>The answer of the authenticator to the options of <see cref="StartSignInAsync"/>: the session (400 with one sentence for every failure).</summary>
    Task<(LoginResponse? Response, string? Error, int StatusCode)> CompleteSignInAsync(PasskeySignInRequest request, CancellationToken cancellationToken = default);
}
