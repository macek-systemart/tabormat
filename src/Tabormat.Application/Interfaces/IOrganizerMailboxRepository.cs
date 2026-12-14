using Tabormat.Application.Models;
using Tabormat.Domain.Entities;

namespace Tabormat.Application.Interfaces;

/// <summary>The saved own mailbox of an organizer (E5, D-100) and the writes that must not race with a test or a download.</summary>
public interface IOrganizerMailboxRepository
{
    /// <summary>The mailbox of the organizer, tracked (the caller changes and saves it); null when there is none.</summary>
    Task<OrganizerMailbox?> GetByOrganizerIdAsync(Guid organizerId, CancellationToken cancellationToken = default);

    /// <summary>The same without tracking, for readers that change nothing.</summary>
    Task<OrganizerMailbox?> GetReadOnlyByOrganizerIdAsync(Guid organizerId, CancellationToken cancellationToken = default);

    Task AddAsync(OrganizerMailbox mailbox, CancellationToken cancellationToken = default);

    /// <summary>
    /// Deletes the mailbox of the organizer and, by the foreign key, the UIDLs it has seen; false = there was none. One statement, so a round that writes
    /// to the mailbox at that moment cannot make the delete fail (the settings are saved against a concurrency token, a delete is not).
    /// </summary>
    Task<bool> DeleteByOrganizerIdAsync(Guid organizerId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Saves the changes (against the concurrency token of the mailbox: a mailbox a round wrote to since it was read is a
    /// <c>DbUpdateConcurrencyException</c>, nothing is saved) of a mailbox that starts over and forgets the UIDLs it has seen, in one transaction: a save
    /// that fails must not have forgotten them.
    /// </summary>
    Task SaveChangesClearingSeenUidsAsync(Guid mailboxId, CancellationToken cancellationToken = default);

    Task SaveChangesAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Marks the details as verified, clears the failures, and for a mailbox that is enabled and has no starting point yet records
    /// <paramref name="baseline"/> as one (IMAP: UIDVALIDITY and last UID; POP3: the UIDLs as seen) — but only while the stored details still are
    /// <paramref name="tested"/> (one conditional update, so a save during the test cannot be verified untested). False = the settings changed meanwhile.
    /// </summary>
    Task<bool> MarkVerifiedAsync(
        Guid organizerId, MailboxTestedDetails tested, DateTime verifiedAt, MailboxBaseline? baseline, CancellationToken cancellationToken = default);

    /// <summary>Records the failure of a test of <paramref name="tested"/> as the last error, only while the stored details still are those.</summary>
    Task<bool> RecordTestFailureAsync(
        Guid organizerId, MailboxTestedDetails tested, string category, CancellationToken cancellationToken = default);

    /// <summary>Makes a mailbox that is downloaded due at once (the organizer asked for a check). False = nothing to download.</summary>
    Task<bool> RequestPollAsync(Guid organizerId, DateTime now, CancellationToken cancellationToken = default);
}
