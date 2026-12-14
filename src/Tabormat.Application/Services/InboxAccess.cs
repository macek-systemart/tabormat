using Tabormat.Application.Authorization;
using Tabormat.Application.Interfaces;
using Tabormat.Domain.Entities;

namespace Tabormat.Application.Services;

/// <summary>The one gate of the mailbox of an organizer (D-098): every service that reads or changes it goes through it before it reads anything.</summary>
internal static class InboxAccess
{
    public const string OrganizerNotFound = "Pořadatel nenalezen.";

    /// <summary>Only the user of the organizer gets in; the admin is refused with the message of the mailbox, a foreign organizer with 403.</summary>
    public static async Task<(string? Error, int StatusCode)> AuthorizeAsync(
        IOrganizerRepository organizers, Guid organizerId, Guid userId, bool isAdmin, CancellationToken cancellationToken)
    {
        var (_, error, statusCode) = await OpenAsync(organizers, organizerId, userId, isAdmin, cancellationToken);
        return (error, statusCode);
    }

    /// <summary><see cref="AuthorizeAsync"/> for a caller that also needs the organizer (the sender of what he writes from the mailbox).</summary>
    public static async Task<(Organizer? Organizer, string? Error, int StatusCode)> OpenAsync(
        IOrganizerRepository organizers, Guid organizerId, Guid userId, bool isAdmin, CancellationToken cancellationToken)
    {
        var organizer = await organizers.GetByIdAsync(organizerId, cancellationToken);
        if (organizer is null)
        {
            return (null, OrganizerNotFound, 404);
        }

        var access = ResourceAccess.ForOrganizerMailbox(organizer, new Caller(userId, isAdmin));
        return access.IsDenied ? (null, access.Error, access.StatusCode) : (organizer, null, 200);
    }
}
