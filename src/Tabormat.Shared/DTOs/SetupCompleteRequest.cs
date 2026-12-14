using System.ComponentModel.DataAnnotations;

namespace Tabormat.Shared.DTOs;

/// <summary>
/// The code that came to the owner's address through the new SMTP server. It proves the server works and the address is the owner's; the data of
/// the setup itself is the one the server holds since <see cref="SetupSendCodeRequest"/>.
/// </summary>
public class SetupCompleteRequest
{
    [Required(ErrorMessage = "Zadejte setup token.")]
    [MaxLength(256, ErrorMessage = "Setup token může mít nejvýš 256 znaků.")]
    public string SetupToken { get; set; } = string.Empty;

    [Required(ErrorMessage = "E-mail je povinný.")]
    [MaxLength(256, ErrorMessage = "E-mail může mít maximálně 256 znaků.")]
    public string OwnerEmail { get; set; } = string.Empty;

    [Required(ErrorMessage = "Zadejte ověřovací kód z e-mailu.")]
    [MaxLength(20, ErrorMessage = "Ověřovací kód má 6 číslic.")]
    public string Code { get; set; } = string.Empty;
}
