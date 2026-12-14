using System.ComponentModel.DataAnnotations;
using Tabormat.Shared.Enums;

namespace Tabormat.Shared.DTOs;

/// <summary>
/// The whole settings of the organizer's own mailbox, as the form has them (E5, D-100). An empty <see cref="Password"/> keeps the stored one, but
/// only while protocol, host, port, security and login stay as they are: with any of them changed the password must be sent again (otherwise the
/// stored password could be tested against a server the caller chose). A change of the protocol, host, port, security, login or folder starts the
/// download over from the mail that comes after the change; enabling a mailbox that was switched off by the organizer does the same.
/// </summary>
public class UpdateMailboxRequest
{
    public MailboxProtocol Protocol { get; set; }

    [Required(ErrorMessage = "Vyplňte adresu serveru.")]
    [MaxLength(253, ErrorMessage = "Adresa serveru může mít nejvýš 253 znaků.")]
    public string Host { get; set; } = string.Empty;

    [Range(1, 65535, ErrorMessage = "Port musí být číslo od 1 do 65535.")]
    public int Port { get; set; }

    public OwnSmtpSecurity Security { get; set; }

    [Required(ErrorMessage = "Vyplňte uživatelské jméno.")]
    [MaxLength(256, ErrorMessage = "Uživatelské jméno může mít nejvýš 256 znaků.")]
    public string Username { get; set; } = string.Empty;

    [MaxLength(256, ErrorMessage = "Heslo může mít nejvýš 256 znaků.")]
    public string? Password { get; set; }

    /// <summary>The IMAP folder; empty = <c>INBOX</c>. Ignored for POP3.</summary>
    [MaxLength(200, ErrorMessage = "Název složky může mít nejvýš 200 znaků.")]
    public string? Folder { get; set; }

    public bool Enabled { get; set; }
}
