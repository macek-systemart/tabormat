using Tabormat.Application.Models;
using Tabormat.Domain.Entities;

namespace Tabormat.Application.Interfaces;

/// <summary>
/// The Reply-To of the e-mails an organizer sends to parents, in one place (D-097): the organizer's contact e-mail, or the sender address of the
/// organizer's own SMTP server when they chose their own mailbox for the replies. Account and system e-mails do not use it.
/// </summary>
public interface IOrganizerMailIdentityService
{
    /// <summary>The identity for an e-mail of <paramref name="camp"/> (with its organizer loaded).</summary>
    Task<OrganizerMailIdentity> GetAsync(Camp? camp, CancellationToken cancellationToken = default);

    /// <summary>
    /// The identity for an e-mail that is about no camp (a reply to a message of the mailbox that sits unassigned, D-098): the organizer's
    /// choices of D-097 apply as to every other e-mail.
    /// </summary>
    Task<OrganizerMailIdentity> GetForOrganizerAsync(Organizer organizer, CancellationToken cancellationToken = default);
}
