using Tabormat.Shared.DTOs;

namespace Tabormat.Application.Interfaces;

/// <summary>
/// The signature of the e-mails of an organizer (D-107): reads and saves what the editor of „Nastavení pošty“ works with. Its own service and endpoints, because the
/// settings of the mail are saved whole by their own request. The owner reads and writes, the admin only reads (D-050).
/// </summary>
public interface IOrganizerSignatureService
{
    /// <summary>The saved signature, or the default one while none is saved, with the switch of the block of the event and the address of the logo.</summary>
    Task<(EmailSignatureResponse? Response, string? Error, int StatusCode)> GetAsync(
        Guid organizerId, Guid userId, bool isAdmin, CancellationToken cancellationToken = default);

    /// <summary>
    /// Saves the signature sanitized. 400 when the HTML (as sent, or after the cleaning) is longer than <c>EmailSignatureLimits.MaxLength</c>. The default
    /// signature saved as it stands is saved as „the default“ (it keeps following the profile); an empty text is a signature of nothing.
    /// </summary>
    Task<(EmailSignatureResponse? Response, string? Error, int StatusCode)> UpdateAsync(
        Guid organizerId, Guid userId, bool isAdmin, EmailSignatureRequest request, CancellationToken cancellationToken = default);

    /// <summary>The default signature as it is now built from the profile and the billing details.</summary>
    Task<(EmailSignatureHtmlResponse? Response, string? Error, int StatusCode)> GetDefaultAsync(
        Guid organizerId, Guid userId, bool isAdmin, CancellationToken cancellationToken = default);

    /// <summary>The sanitized HTML of the signature in the request with a block of a sample event, as the parent would see it; nothing is saved.</summary>
    Task<(EmailSignatureHtmlResponse? Response, string? Error, int StatusCode)> PreviewAsync(
        Guid organizerId, Guid userId, bool isAdmin, EmailSignatureRequest request, CancellationToken cancellationToken = default);
}
