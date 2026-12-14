using System.ComponentModel.DataAnnotations;
using Tabormat.Shared.Enums;

namespace Tabormat.Shared.DTOs;

/// <summary>
/// Everything the first-run wizard collected before the owner's account exists (the organization, the owner, the own SMTP) and the setup token
/// that opens the setup. The server tests the SMTP by sending the owner a code through it; nothing is stored until the code comes back
/// (<see cref="SetupCompleteRequest"/>). The token is a secret of the operator, so it is in the body, never in the address.
/// </summary>
public class SetupSendCodeRequest
{
    [Required(ErrorMessage = "Zadejte setup token.")]
    [MaxLength(256, ErrorMessage = "Setup token může mít nejvýš 256 znaků.")]
    public string SetupToken { get; set; } = string.Empty;

    // The organization
    // The limits are those of the columns they are stored in (Organizers.OrganizationName, the billing details): a longer value would pass the code and fail on the insert.
    [Required(ErrorMessage = "Název organizace je povinný.")]
    [StringLength(120, MinimumLength = 2, ErrorMessage = "Název organizace musí mít 2 až 120 znaků.")]
    public string OrganizationName { get; set; } = string.Empty;

    [MaxLength(20, ErrorMessage = "IČO může mít maximálně 20 znaků.")]
    public string? ICO { get; set; }

    [MaxLength(120, ErrorMessage = "Ulice může mít maximálně 120 znaků.")]
    public string? Street { get; set; }

    [MaxLength(60, ErrorMessage = "Město může mít maximálně 60 znaků.")]
    public string? City { get; set; }

    [MaxLength(20, ErrorMessage = "PSČ může mít maximálně 20 znaků.")]
    public string? PostalCode { get; set; }

    // The owner's account
    [Required(ErrorMessage = "E-mail je povinný.")]
    [ContactEmail(ErrorMessage = "Neplatný formát e-mailu.")]
    [MaxLength(256, ErrorMessage = "E-mail může mít maximálně 256 znaků.")]
    public string OwnerEmail { get; set; } = string.Empty;

    [Required(ErrorMessage = "Heslo je povinné.")]
    [MaxLength(256, ErrorMessage = "Heslo může mít maximálně 256 znaků.")]
    public string Password { get; set; } = string.Empty;

    // The own SMTP server the instance sends from
    [Required(ErrorMessage = "Vyplňte adresu serveru.")]
    [MaxLength(253, ErrorMessage = "Adresa serveru může mít nejvýš 253 znaků.")]
    public string SmtpHost { get; set; } = string.Empty;

    [Range(1, 65535, ErrorMessage = "Port musí být číslo od 1 do 65535.")]
    public int SmtpPort { get; set; }

    public OwnSmtpSecurity SmtpSecurity { get; set; }

    [MaxLength(256, ErrorMessage = "Uživatelské jméno může mít nejvýš 256 znaků.")]
    public string? SmtpUsername { get; set; }

    [MaxLength(256, ErrorMessage = "Heslo může mít nejvýš 256 znaků.")]
    public string? SmtpPassword { get; set; }

    [Required(ErrorMessage = "Vyplňte e-mailovou adresu odesílatele.")]
    [ContactEmail(ErrorMessage = "E-mailová adresa odesílatele nemá platný tvar.")]
    [MaxLength(254, ErrorMessage = "E-mail může mít nejvýš 254 znaků.")]
    public string FromEmail { get; set; } = string.Empty;

    [MaxLength(120, ErrorMessage = "Jméno odesílatele může mít nejvýš 120 znaků.")]
    public string? FromName { get; set; }
}
