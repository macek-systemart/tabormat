using System.ComponentModel.DataAnnotations;
using Tabormat.Shared.Enums;

namespace Tabormat.Shared.DTOs;

/// <summary>
/// The whole mail settings of an organizer, as the form has them (D-097). A <see cref="Host"/> is the own SMTP server of the organizer (it is used once it is
/// tested); an empty one means no own server. An empty <see cref="Password"/> keeps the stored one, but only while
/// host, port, security and login stay as they are: with any of them changed the password must be sent again (otherwise the stored password
/// could be tested against a server the caller chose). A change of the connection details or of the sender address clears the verification.
/// </summary>
public class UpdateMailSettingsRequest
{
    [MaxLength(253, ErrorMessage = "Adresa serveru může mít nejvýš 253 znaků.")]
    public string? Host { get; set; }

    [Range(1, 65535, ErrorMessage = "Port musí být číslo od 1 do 65535.")]
    public int? Port { get; set; }

    public OwnSmtpSecurity Security { get; set; }

    [MaxLength(256, ErrorMessage = "Uživatelské jméno může mít nejvýš 256 znaků.")]
    public string? Username { get; set; }

    [MaxLength(256, ErrorMessage = "Heslo může mít nejvýš 256 znaků.")]
    public string? Password { get; set; }

    [ContactEmail]
    [MaxLength(254, ErrorMessage = "E-mail může mít nejvýš 254 znaků.")]
    public string? OwnFromEmail { get; set; }

    [MaxLength(120, ErrorMessage = "Jméno odesílatele může mít nejvýš 120 znaků.")]
    public string? OwnFromName { get; set; }

    public MailReplyMode ReplyMode { get; set; }

    /// <summary>
    /// A notification to the contact e-mail about new mail in the mailbox (D-098). Null keeps what is stored (a form that does not know the
    /// switch must not turn it off), so a new organizer who sends nothing keeps the default, on.
    /// </summary>
    public bool? NotifyOnNewMail { get; set; }

    /// <summary>How changes of sent applications are notified (D-144). Null keeps what is stored, like <see cref="NotifyOnNewMail"/>.</summary>
    public ChangeNotificationMode? ChangeNotification { get; set; }
}
