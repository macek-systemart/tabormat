using Tabormat.Shared.DTOs;

namespace Tabormat.Application.Interfaces;

/// <summary>
/// The summary of the mailbox and of the sending of an organizer (E3, D-098): counts and states, never a subject, an address or a name of an
/// attachment. The organizer sees it on the page of the mail settings.
/// </summary>
public interface IOrganizerMailStatusService
{
    /// <summary>
    /// The summary for the organizer it belongs to (the ownership is checked here): 403 for another organizer, 404 for an organizer that does
    /// not exist. The admin reads it too (D-050).
    /// </summary>
    Task<(OrganizerMailStatusResponse? Response, string? Error, int StatusCode)> GetForCallerAsync(
        Guid organizerId, Guid userId, bool isAdmin, CancellationToken cancellationToken = default);
}
