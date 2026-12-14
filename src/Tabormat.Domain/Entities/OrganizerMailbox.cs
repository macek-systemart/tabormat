using Tabormat.Shared.Enums;

namespace Tabormat.Domain.Entities;

/// <summary>
/// The own mailbox of an organizer (an IMAP or POP3 account) the platform downloads mail from into the mailbox of the application (E5, D-100). One row
/// per organizer. The download only reads (IMAP in a read-only folder, POP3 without ever deleting) and takes only the mail that comes after the
/// mailbox was enabled: <see cref="BaselineAt"/> is the moment the starting point was recorded (the next UID of the IMAP folder, the UIDLs POP3 holds
/// then), and everything up to it stays where it is. The password never leaves the API in plain text: <see cref="PasswordCipher"/> is the
/// <c>SecretProtector</c> text. Nothing here is the text of a server's answer: the failure is a short category.
/// </summary>
public class OrganizerMailbox
{
    public const string DefaultFolder = "INBOX";

    public Guid Id { get; set; }

    public Guid OrganizerId { get; set; }

    public MailboxProtocol Protocol { get; set; } = MailboxProtocol.Imap;

    public string Host { get; set; } = string.Empty;

    public int Port { get; set; }

    public OwnSmtpSecurity Security { get; set; } = OwnSmtpSecurity.SslOnConnect;

    public string Username { get; set; } = string.Empty;

    /// <summary>The password as <c>SecretProtector.Encrypt</c> wrote it; null = no password stored.</summary>
    public string? PasswordCipher { get; set; }

    /// <summary>The IMAP folder; <see cref="DefaultFolder"/> for POP3 (which has none).</summary>
    public string Folder { get; set; } = DefaultFolder;

    /// <summary>The organizer wants the mail downloaded (and the platform has not switched it off, <see cref="DisabledReason"/>).</summary>
    public bool Enabled { get; set; }

    /// <summary>When the organizer enabled the mailbox: only the mail that comes after this moment is downloaded.</summary>
    public DateTime? EnabledAt { get; set; }

    /// <summary>
    /// When the connection details (and the password) were last tested with success. Nothing is downloaded before: a typo in the password would
    /// otherwise be tried against the server again and again. Changing any detail, the password or enabling the mailbox again clears it.
    /// </summary>
    public DateTime? VerifiedAt { get; set; }

    /// <summary>
    /// When the starting point was recorded (the test that verified the enabled mailbox); null = not yet, nothing is downloaded. It is a marker of its
    /// own because an empty POP3 mailbox has no UIDL to tell a recorded starting point from none.
    /// </summary>
    public DateTime? BaselineAt { get; set; }

    /// <summary>IMAP: the UIDVALIDITY of the folder the <see cref="LastUid"/> belongs to; a changed value means the UIDs are void.</summary>
    public long? UidValidity { get; set; }

    /// <summary>IMAP: the last UID that was dealt with (stored, or left out as too big); the next round takes the UIDs above it.</summary>
    public long? LastUid { get; set; }

    /// <summary>
    /// IMAP: when the cursor was last restarted because the UIDVALIDITY of the folder changed. A server that changes it again within a day is
    /// unstable (the messages would be read again at every round), so the round fails instead (<c>UidValidityUnstable</c>).
    /// </summary>
    public DateTime? UidValidityResetAt { get; set; }

    public DateTime? LastPolledAt { get; set; }

    public DateTime? LastSuccessAt { get; set; }

    /// <summary>The cause of the last failure, a text of <c>MailboxFailureCategories</c>; null after a round that succeeded.</summary>
    public string? LastErrorCategory { get; set; }

    /// <summary>Rounds in a row that failed through the fault of the organizer's server or settings (reset by a round that succeeded).</summary>
    public int ConsecutiveFailures { get; set; }

    /// <summary>Why the platform switched the download off (<c>MailboxDisabledReasons</c>); null = it did not (the organizer did, or it is on).</summary>
    public string? DisabledReason { get; set; }

    /// <summary>The earliest time of the next round (the interval, longer after failures); null = due now.</summary>
    public DateTime? NextPollAt { get; set; }

    /// <summary>A round of one API instance holds the mailbox until this time, so two instances do not download it at once.</summary>
    public DateTime? LeaseUntil { get; set; }

    /// <summary>How many messages were left out because they were bigger than <c>MailboxPolling:MaxMessageSizeMB</c>.</summary>
    public int SkippedTooLargeCount { get; set; }

    public DateTime CreatedAt { get; set; }

    public DateTime UpdatedAt { get; set; }

    /// <summary>
    /// Concurrency token (PostgreSQL xmin): a save of the settings that read the row before a round claimed or wrote it does not overwrite what the
    /// round did (and does not leave the round holding its lease over the new settings); the save ends 409 and is repeated.
    /// </summary>
    public uint Version { get; set; }

    public Organizer Organizer { get; set; } = null!;

    /// <summary>POP3: the messages that were seen (stored or left out); a UIDL the server has not listed for a long time (<c>Pop3ForgetAfter</c>) is forgotten.</summary>
    public ICollection<OrganizerMailboxSeenUid> SeenUids { get; set; } = new List<OrganizerMailboxSeenUid>();
}
