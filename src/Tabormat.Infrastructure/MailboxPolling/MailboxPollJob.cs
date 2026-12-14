using Tabormat.Application.Models;

namespace Tabormat.Infrastructure.MailboxPolling;

/// <summary>
/// One round of the download of one mailbox, as it was claimed (E5, D-100): the details the connection needs (the password still as the cipher text) and
/// the state the round goes on from. <see cref="LeaseUntil"/> is the fence: every write of the round is conditional on the mailbox still holding exactly
/// this lease, so a round that was overtaken (the organizer changed or deleted the mailbox, the lease ran out and another instance took it) writes nothing.
/// <see cref="ClaimedAt"/> is the moment the round took the mailbox (the clock of the steps); <see cref="UidValidityResetAt"/> is when the IMAP cursor was last
/// restarted because the UIDVALIDITY changed.
/// </summary>
internal sealed record MailboxPollJob(
    Guid MailboxId,
    Guid OrganizerId,
    MailboxTestedDetails Details,
    DateTime LeaseUntil,
    long? UidValidity,
    long? LastUid,
    DateTime BaselineAt,
    DateTime? LastSuccessAt,
    int ConsecutiveFailures,
    DateTime ClaimedAt,
    DateTime? UidValidityResetAt)
{
    public override string ToString() => $"MailboxPollJob {MailboxId}";
}

/// <summary>What one round did: the messages stored, the messages left out (bigger than the limit), and whether more are waiting (a full round).</summary>
internal sealed record MailboxPollProgress(int Stored, int SkippedTooLarge, bool HasMore)
{
    public static readonly MailboxPollProgress Nothing = new(0, 0, false);
}

/// <summary>The mailbox no longer holds the lease of the round (it was changed, deleted or taken by another instance): the round stops and writes nothing more.</summary>
internal sealed class MailboxRoundSupersededException : Exception
{
    public MailboxRoundSupersededException() : base("The mailbox is no longer held by this round.")
    {
    }
}

/// <summary>What the steps of a round write: the messages (with the cursor, in one commit) and the cursor of a message that is left out. Every method is fenced by the lease.</summary>
internal interface IMailboxPollSink
{
    /// <summary>IMAP: stores the message and moves the cursor to its UID.</summary>
    Task StoreImapAsync(MailboxPollJob job, long uid, byte[] raw, CancellationToken cancellationToken);

    /// <summary>IMAP: moves the cursor to the UID of a message that is left out and counts it (in the same write, so the count is not lost with a failing round).</summary>
    Task AdvanceImapAsync(MailboxPollJob job, long uid, CancellationToken cancellationToken);

    /// <summary>IMAP: the UIDs of the folder are not the ones the cursor knew (UIDVALIDITY changed): the new validity and the cursor to start from; notes the moment.</summary>
    Task ResetImapAsync(MailboxPollJob job, long uidValidity, long lastUid, CancellationToken cancellationToken);

    /// <summary>POP3: the UIDLs the mailbox has dealt with.</summary>
    Task<IReadOnlySet<string>> LoadSeenUidlsAsync(MailboxPollJob job, CancellationToken cancellationToken);

    /// <summary>
    /// POP3: the UIDLs the server lists now. A UIDL that was seen and is not listed gets the time since when it is missing, one that is listed again loses
    /// it, and one that has been missing for <c>Pop3ForgetAfter</c> is forgotten: a short listing does not make the messages new at once.
    /// </summary>
    Task ReconcileSeenUidlsAsync(MailboxPollJob job, IReadOnlyCollection<string> listed, CancellationToken cancellationToken);

    /// <summary>POP3: stores the message and marks its UIDL as seen.</summary>
    Task StorePop3Async(MailboxPollJob job, string uidl, byte[] raw, CancellationToken cancellationToken);

    /// <summary>POP3: marks the UIDL of a message that is left out as seen and counts it (in one transaction).</summary>
    Task MarkPop3SeenAsync(MailboxPollJob job, string uidl, CancellationToken cancellationToken);
}

/// <summary>Which mailboxes are due and how a round ends.</summary>
internal interface IMailboxPollStore
{
    /// <summary>Takes the lease of up to <paramref name="limit"/> mailboxes that are due; a mailbox another instance holds is not returned.</summary>
    Task<IReadOnlyList<MailboxPollJob>> ClaimDueAsync(int limit, CancellationToken cancellationToken);

    /// <summary>The round went through: the outcome is written, the lease released and the next round planned.</summary>
    Task CompleteSuccessAsync(MailboxPollJob job, MailboxPollProgress progress, CancellationToken cancellationToken);

    /// <summary>
    /// The round failed with <paramref name="category"/>. A failure of the organizer's server or settings counts and the wait grows; the tenth in a row
    /// switches the download off. A failure on the platform's side (<see cref="Tabormat.Shared.MailboxFailureCategories.CountsAsFailure"/> is false) neither counts nor
    /// grows the wait.
    /// </summary>
    /// <returns>
    /// True when this very call switched the download off (the change of the state, B-265): the update that did it is fenced by the lease of the round, so one call
    /// only can say it, and a mailbox that is off is never claimed again. False for every other failure, and for a round that was overtaken (nothing was written).
    /// </returns>
    Task<bool> CompleteFailureAsync(MailboxPollJob job, string category, CancellationToken cancellationToken);

    /// <summary>The round was overtaken or the host stopped: the lease goes so that the mailbox is not held until it runs out (a no-op for a lease that is not ours).</summary>
    Task ReleaseAsync(MailboxPollJob job, CancellationToken cancellationToken);
}
