using Tabormat.Application.Models;
using Tabormat.Domain.Entities;

namespace Tabormat.Application.Interfaces;

public interface IOrganizerMailSettingsRepository
{
    /// <summary>The settings of the organizer, tracked (the caller changes and saves them); null when it never saved any.</summary>
    Task<OrganizerMailSettings?> GetByOrganizerIdAsync(Guid organizerId, CancellationToken cancellationToken = default);

    /// <summary>The same without tracking, for readers that change nothing (the sender of every e-mail asks).</summary>
    Task<OrganizerMailSettings?> GetReadOnlyByOrganizerIdAsync(Guid organizerId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Adds the first settings of the organizer and saves them. False when the organizer has a row already (the unique index of the organizer
    /// refused the insert): the claim of the notification about new mail creates the row of an organizer who never saved anything, so it can appear
    /// between the read that found none and this save. The row is not added then, and the caller reads the one that is there.
    /// </summary>
    Task<bool> TryAddAsync(OrganizerMailSettings settings, CancellationToken cancellationToken = default);

    Task SaveChangesAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Marks the connection as verified and clears the last failure, but only while the stored details still are <paramref name="tested"/>
    /// (one conditional update, so a save during the test cannot be verified untested). False = the settings changed meanwhile.
    /// </summary>
    Task<bool> MarkVerifiedAsync(Guid organizerId, OwnSmtpConnection tested, DateTime verifiedAt, CancellationToken cancellationToken = default);

    /// <summary>Records the failure of a test of <paramref name="tested"/> as the last failure, only while the stored details still are those.</summary>
    Task<bool> RecordTestFailureAsync(
        Guid organizerId, OwnSmtpConnection tested, string category, DateTime failedAt, CancellationToken cancellationToken = default);

    /// <summary>
    /// Claims the right to notify the organizer about new mail (E3a, D-098): sets <see cref="OrganizerMailSettings.LastNewMailNotifiedAt"/> to
    /// <paramref name="now"/> in one conditional statement, only while the notifications are on and the last one is older than
    /// <paramref name="minInterval"/> (or none was sent), so two API instances never both win. An organizer who never saved settings gets
    /// the row with the defaults. False = the organizer switched the notifications off or was notified lately.
    /// </summary>
    Task<bool> TryClaimNewMailNotificationAsync(Guid organizerId, DateTime now, TimeSpan minInterval, CancellationToken cancellationToken = default);

    /// <summary>Gives the claim made at <paramref name="claimedAt"/> back (the notification was not sent), unless a later one replaced it.</summary>
    Task ReleaseNewMailNotificationAsync(Guid organizerId, DateTime claimedAt, CancellationToken cancellationToken = default);

    /// <summary>How many e-mails of the organizer wait in the outbox for the mail to be set up (they have no way out yet), for the banner of the mail settings.</summary>
    Task<int> CountEmailsAwaitingSetupAsync(Guid organizerId, CancellationToken cancellationToken = default);
}
