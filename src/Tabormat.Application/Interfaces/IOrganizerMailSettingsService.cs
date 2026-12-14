using Tabormat.Shared.DTOs;

namespace Tabormat.Application.Interfaces;

/// <summary>
/// How the e-mails of an organizer are sent and where the replies go (D-097): the platform's SMTP or the organizer's own, the Reply-To. The
/// owner reads and writes, the admin only reads (D-050). The password is never returned.
/// </summary>
public interface IOrganizerMailSettingsService
{
    Task<(MailSettingsResponse? Response, string? Error, int StatusCode)> GetAsync(
        Guid organizerId, Guid userId, bool isAdmin, CancellationToken cancellationToken = default);

    /// <summary>
    /// Saves the settings. 400 for invalid values or a server the guard refuses, a missing password after a change of the connection details, 409 when the
    /// platform has no key for the passwords. A change of the connection details or the sender address clears the verification.
    /// </summary>
    Task<(MailSettingsResponse? Response, string? Error, int StatusCode)> UpdateAsync(
        Guid organizerId, Guid userId, bool isAdmin, UpdateMailSettingsRequest request, CancellationToken cancellationToken = default);

    /// <summary>
    /// Tests the saved own SMTP (login and a test e-mail to the contact e-mail) and verifies it on success. A test that ran and failed is a
    /// 200 with the category; 409 when there is nothing to test or the platform has no key.
    /// </summary>
    Task<(SmtpTestResponse? Response, string? Error, int StatusCode)> TestSmtpAsync(
        Guid organizerId, Guid userId, bool isAdmin, CancellationToken cancellationToken = default);
}
