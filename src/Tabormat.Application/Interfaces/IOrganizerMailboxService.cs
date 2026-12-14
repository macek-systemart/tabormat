using Tabormat.Shared.DTOs;

namespace Tabormat.Application.Interfaces;

/// <summary>
/// The own mailbox of an organizer that the platform downloads mail from (E5, D-100). Only the owner has access, the admin none (D-050 and the rule
/// of the mailbox that the admin does not read an organizer's mail or the data to reach it). The password is never returned.
/// </summary>
public interface IOrganizerMailboxService
{
    Task<(MailboxResponse? Response, string? Error, int StatusCode)> GetAsync(
        Guid organizerId, Guid userId, bool isAdmin, CancellationToken cancellationToken = default);

    /// <summary>
    /// Saves the mailbox. 400 for invalid values, a server the guard refuses, or a missing password after a change of the connection details; 409 when
    /// the platform has no key for the passwords. Anything that makes the starting point void (the protocol, host, port, security, login or folder,
    /// or enabling a mailbox the organizer had switched off) clears the verification and the starting point: the mailbox is tested again.
    /// </summary>
    Task<(MailboxResponse? Response, string? Error, int StatusCode)> UpdateAsync(
        Guid organizerId, Guid userId, bool isAdmin, UpdateMailboxRequest request, CancellationToken cancellationToken = default);

    /// <summary>Deletes the saved mailbox (nothing is downloaded any more; the mail that is stored stays in the mailbox of the application).</summary>
    Task<(string? Error, int StatusCode)> DeleteAsync(
        Guid organizerId, Guid userId, bool isAdmin, CancellationToken cancellationToken = default);

    /// <summary>
    /// Tests the saved mailbox (connection, login, folder, the number of messages) and verifies it on success; for an enabled mailbox without a starting point
    /// it records one. A test that ran and failed is a 200 with the category; 409 when there is nothing to test or the platform has no key.
    /// </summary>
    Task<(MailboxTestResponse? Response, string? Error, int StatusCode)> TestAsync(
        Guid organizerId, Guid userId, bool isAdmin, CancellationToken cancellationToken = default);

    /// <summary>Asks for the mailbox to be downloaded now instead of at the next round; 409 when there is nothing to download.</summary>
    Task<(MailboxResponse? Response, string? Error, int StatusCode)> PollNowAsync(
        Guid organizerId, Guid userId, bool isAdmin, CancellationToken cancellationToken = default);
}
