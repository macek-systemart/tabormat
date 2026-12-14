using Tabormat.Shared.Enums;

namespace Tabormat.Domain.Entities;

/// <summary>
/// How the e-mails of an organizer are sent and where the replies go (D-097): the organizer's own server (when there is a <see cref="Host"/>), and the
/// Reply-To of the e-mails. One row per organizer; no row means the defaults (no own server, replies to the contact e-mail, notifications on).
/// The own server is used only with a <see cref="VerifiedAt"/> (a successful test of exactly these connection details). The password never leaves the API in plain text: <see cref="PasswordCipher"/> is the
/// <c>SecretProtector</c> text.
/// </summary>
public class OrganizerMailSettings
{
    public Guid Id { get; set; }

    public Guid OrganizerId { get; set; }

    public string? Host { get; set; }

    public int? Port { get; set; }

    public OwnSmtpSecurity Security { get; set; } = OwnSmtpSecurity.StartTls;

    /// <summary>Login name; empty = the server needs no login.</summary>
    public string? Username { get; set; }

    /// <summary>The password as <c>SecretProtector.Encrypt</c> wrote it; null = no password stored.</summary>
    public string? PasswordCipher { get; set; }

    /// <summary>The sender address on the organizer's server (From of the e-mail and the envelope sender).</summary>
    public string? OwnFromEmail { get; set; }

    public string? OwnFromName { get; set; }

    public MailReplyMode ReplyMode { get; set; } = MailReplyMode.ContactEmail;

    /// <summary>When the connection details were last tested with success; changing host, port, security, login, password or sender clears it.</summary>
    public DateTime? VerifiedAt { get; set; }

    /// <summary>When the own server last failed (a failed test or an e-mail that went through the platform instead).</summary>
    public DateTime? LastFailureAt { get; set; }

    /// <summary>The cause of the last failure, a text of <c>EmailEventCategories</c>.</summary>
    public string? LastFailureCategory { get; set; }

    /// <summary>A notification to the contact e-mail about new mail in the mailbox (E3; default on).</summary>
    public bool NotifyOnNewMail { get; set; } = true;

    /// <summary>
    /// When the last notification about new mail was sent (D-098); the next one waits for the minimum interval after it. Claimed with a
    /// conditional UPDATE, so two API instances do not both send one. Setting it creates the row of an organizer who has none.
    /// </summary>
    public DateTime? LastNewMailNotifiedAt { get; set; }

    /// <summary>
    /// How the organizer is told that a parent changed a sent application or asked for a correction (D-144): in a daily digest (the default; also for an organizer who has no row), at once, or never.
    /// </summary>
    public ChangeNotificationMode ChangeNotification { get; set; } = ChangeNotificationMode.Digest;

    /// <summary>
    /// The signature of the e-mails to parents (D-107) as sanitized HTML, at most <c>EmailSignatureLimits.MaxLength</c> characters. Null = the default one built from the
    /// profile and the billing details of the organizer; an empty text = no signature.
    /// </summary>
    public string? SignatureHtml { get; set; }

    /// <summary>The block of the event (name, term, place, the address of the event and a phone number) above the signature of an e-mail that belongs to an event (D-107; default on).</summary>
    public bool IncludeEventBlock { get; set; } = true;

    public DateTime UpdatedAt { get; set; }

    public Organizer Organizer { get; set; } = null!;
}
