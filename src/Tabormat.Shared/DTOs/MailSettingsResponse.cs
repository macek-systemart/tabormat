using Tabormat.Shared.Enums;

namespace Tabormat.Shared.DTOs;

/// <summary>
/// How the e-mails of an organizer are sent and where the replies go (D-097). The password is never sent, only whether one is stored
/// (<see cref="HasPassword"/>). An organizer that never saved anything has no own SMTP server: the e-mails go through the one of the instance, when it has one,
/// and the replies to the contact e-mail.
/// </summary>
public class MailSettingsResponse
{
    /// <summary>
    /// False when the platform has no key for the passwords (<c>MailSecrets:Key</c>): the own SMTP cannot be stored or used on this server,
    /// the form says so and the API refuses to save it.
    /// </summary>
    public bool OwnSmtpAvailable { get; set; }

    public string? Host { get; set; }

    public int? Port { get; set; }

    public OwnSmtpSecurity Security { get; set; }

    public string? Username { get; set; }

    public bool HasPassword { get; set; }

    public string? OwnFromEmail { get; set; }

    public string? OwnFromName { get; set; }

    public MailReplyMode ReplyMode { get; set; }

    /// <summary>The address the replies go to with <see cref="MailReplyMode.OwnMailbox"/>: the sender address of the own server, otherwise the contact e-mail.</summary>
    public string OwnMailboxAddress { get; set; } = string.Empty;

    /// <summary>When the connection details were last tested with success; null = not tested (or changed since), so the own server is not used.</summary>
    public DateTime? VerifiedAt { get; set; }

    /// <summary>The own server is really used for the e-mails: a server is saved and verified and the instance can read the password.</summary>
    public bool OwnSmtpActive { get; set; }

    /// <summary>
    /// The e-mails of this organizer have no way out: the own server is not in use and the instance has no SMTP server of its own (<c>Smtp__*</c>).
    /// They are not lost, they wait in the outbox and go out once the mail is set up (<see cref="WaitingEmailCount"/>).
    /// </summary>
    public bool MailNotConfigured { get; set; }

    /// <summary>How many e-mails of the organizer wait for the mail to be set up; counted only while <see cref="MailNotConfigured"/>, otherwise 0.</summary>
    public int WaitingEmailCount { get; set; }

    public DateTime? LastFailureAt { get; set; }

    /// <summary>The cause of the last failure (a category, see <see cref="OwnSmtpFailureText"/>); never a text of the organizer's server.</summary>
    public string? LastFailureCategory { get; set; }

    /// <summary>
    /// The contact e-mail gets a short notice when new mail arrives in the mailbox (D-098): the number of unread messages and a link, never
    /// the message; at most one in 30 minutes, never for automatic messages. On by default.
    /// </summary>
    public bool NotifyOnNewMail { get; set; }

    /// <summary>How the contact e-mail is told that a parent changed a sent application or asked for a correction (D-144): a daily digest by default, at once, or not at all. Never a value of the change.</summary>
    public ChangeNotificationMode ChangeNotification { get; set; }
}
