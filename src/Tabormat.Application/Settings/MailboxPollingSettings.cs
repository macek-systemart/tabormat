namespace Tabormat.Application.Settings;

/// <summary>
/// The download of the organizers' own mailboxes (IMAP, POP3) into the mailbox of the application (E5, D-100), section <c>MailboxPolling</c>.
/// Environment variables <c>MailboxPolling__*</c> (docs/ARCHITECTURE.md §9); the defaults need no setting.
/// </summary>
public class MailboxPollingSettings
{
    public const string SectionName = "MailboxPolling";

    /// <summary>The upper limit of <see cref="MaxMessageSizeMB"/>; a stored file bigger than this is not a message of ours.</summary>
    public const int MaxMessageSizeMBLimit = 100;

    /// <summary>Is the background service started? There is nothing to do without a saved and tested mailbox, and the feature needs <c>MailSecrets:Key</c>.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>How often a mailbox is looked at (after a failure the wait grows, see <see cref="MaxBackoff"/>).</summary>
    public TimeSpan Interval { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>The longest a connection to a server may take to come up.</summary>
    public int ConnectTimeoutSeconds { get; set; } = 15;

    /// <summary>The longest a whole round of one mailbox may take; the mailbox is then left to the next round. Also the time the lease holds it.</summary>
    public int RoundTimeoutSeconds { get; set; } = 120;

    /// <summary>The most messages one round of one mailbox stores; the rest comes in the next round.</summary>
    public int MaxMessagesPerRound { get; set; } = 50;

    /// <summary>The failures of the organizer's server in a row after which the platform stops downloading the mailbox and says so.</summary>
    public int MaxConsecutiveFailures { get; set; } = 10;

    /// <summary>The longest wait between two rounds of a failing mailbox (it doubles from <see cref="Interval"/>).</summary>
    public TimeSpan MaxBackoff { get; set; } = TimeSpan.FromMinutes(30);

    /// <summary>How many mailboxes are downloaded at the same time.</summary>
    public int MaxConcurrency { get; set; } = 4;

    /// <summary>The largest message in megabytes; a bigger one is not downloaded. A message is held in memory whole, so this times <see cref="MaxConcurrency"/> is the worst case of the memory it takes.</summary>
    public int MaxMessageSizeMB { get; set; } = 25;

    public int MaxMessageSizeBytes => checked(MaxMessageSizeMB * 1024 * 1024);

    /// <summary>POP3 only: the most messages a mailbox may hold for the download to follow it (every UIDL is kept); a bigger one asks for IMAP or a cleaner mailbox.</summary>
    public int Pop3MaxMessages { get; set; } = 50_000;

    /// <summary>
    /// POP3 only: how long the server's listing has to lack a UIDL, in every round, before the platform forgets it (so the list does not grow without end).
    /// Not forgetting at once is what keeps a short or empty listing of a misbehaving server from making every message new again; a listing far shorter
    /// than what is known (under half of it) forgets only what has been missing twice as long.
    /// </summary>
    public TimeSpan Pop3ForgetAfter { get; set; } = TimeSpan.FromDays(7);

    /// <summary>The wait after a failure of the nth round in a row: <see cref="Interval"/> doubled with each failure, at most <see cref="MaxBackoff"/> (never shorter than the interval).</summary>
    public TimeSpan DelayAfter(int consecutiveFailures)
    {
        if (consecutiveFailures <= 0)
        {
            return Interval;
        }

        var cap = MaxBackoff > Interval ? MaxBackoff : Interval;
        var delay = Interval;
        for (var i = 1; i < consecutiveFailures && delay < cap; i++)
        {
            delay = TimeSpan.FromTicks(Math.Min(delay.Ticks * 2, cap.Ticks));
        }

        return delay;
    }

    /// <summary>How long the lease of a mailbox holds: the round plus a margin for the write of its outcome.</summary>
    public TimeSpan LeaseDuration => TimeSpan.FromSeconds(RoundTimeoutSeconds + 60);
}
