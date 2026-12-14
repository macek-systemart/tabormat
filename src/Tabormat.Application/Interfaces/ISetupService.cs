using Tabormat.Shared.DTOs;

namespace Tabormat.Application.Interfaces;

/// <summary>
/// The first-run setup of an instance: the one organization, its owner and the own SMTP server it sends from are created together, and only
/// once the owner has entered a code that came through that server. Open while the instance has no organizer (<c>Instance:AllowMultipleOrganizers</c>
/// keeps it open for the tests); a closed setup answers 404 and everything else needs the setup token (403).
/// </summary>
public interface ISetupService
{
    /// <summary>Whether the setup is open. Never fails and says nothing else.</summary>
    Task<SetupStatusResponse> GetStatusAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Checks everything the wizard collected, sends the owner a 6-digit code through the new SMTP server and holds the data until the code comes back.
    /// A server that did not deliver is a 200 with the category of the failure; nothing is stored then. 429 after too many codes for one e-mail.
    /// </summary>
    Task<(SetupSendCodeResponse? Response, string? Error, int StatusCode)> SendCodeAsync(
        SetupSendCodeRequest request, CancellationToken cancellationToken = default);

    /// <summary>
    /// With the right code, creates the organization, the verified owner (an organizer) and the verified own SMTP in one transaction and signs the
    /// owner in. Two setups that finish at once create one organization: the second one finds the setup closed.
    /// </summary>
    Task<(LoginResponse? Response, string? Error, int StatusCode)> CompleteAsync(
        SetupCompleteRequest request, CancellationToken cancellationToken = default);
}
