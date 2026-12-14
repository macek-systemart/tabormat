using Tabormat.Shared.Enums;

namespace Tabormat.Shared.DTOs;

/// <summary>
/// The organizer's own mailbox the platform downloads mail from (E5, D-100). The password is never sent, only whether one is stored
/// (<see cref="HasPassword"/>). An organizer that never saved a mailbox gets <see cref="Exists"/> false and the defaults.
/// </summary>
public class MailboxResponse
{
    /// <summary>False when the platform has no key for the passwords (<c>MailSecrets:Key</c>): a mailbox cannot be stored or downloaded on this server.</summary>
    public bool Available { get; set; }

    /// <summary>A mailbox is saved (the other fields are its settings); false = none, the fields hold the defaults.</summary>
    public bool Exists { get; set; }

    public MailboxProtocol Protocol { get; set; }

    public string? Host { get; set; }

    public int? Port { get; set; }

    public OwnSmtpSecurity Security { get; set; }

    public string? Username { get; set; }

    public bool HasPassword { get; set; }

    /// <summary>The IMAP folder; always <c>INBOX</c> for POP3, which has no folders.</summary>
    public string Folder { get; set; } = "INBOX";

    /// <summary>The organizer wants the mail downloaded. It is downloaded only once the connection details are also tested (<see cref="VerifiedAt"/>).</summary>
    public bool Enabled { get; set; }

    /// <summary>When the connection details were last tested with success; null = not tested (or changed since): nothing is downloaded yet.</summary>
    public DateTime? VerifiedAt { get; set; }

    /// <summary>The mail that came to the mailbox from this moment on is downloaded, the older one never is; null until the mailbox is enabled and tested.</summary>
    public DateTime? EnabledAt { get; set; }

    /// <summary>The download runs: enabled, tested, the starting point recorded.</summary>
    public bool Active { get; set; }

    public DateTime? LastPolledAt { get; set; }

    public DateTime? LastSuccessAt { get; set; }

    /// <summary>The cause of the last failure (a category, see <see cref="MailboxFailureText"/>); never a text of the organizer's server.</summary>
    public string? LastErrorCategory { get; set; }

    public int ConsecutiveFailures { get; set; }

    /// <summary>Why the platform switched the download off (<see cref="MailboxDisabledReasons"/>); null = it did not.</summary>
    public string? DisabledReason { get; set; }

    /// <summary>How many messages were left out because they were bigger than the limit of the platform.</summary>
    public int SkippedTooLargeCount { get; set; }

    /// <summary>The biggest message the platform takes, in megabytes.</summary>
    public int MaxMessageSizeMb { get; set; }
}
