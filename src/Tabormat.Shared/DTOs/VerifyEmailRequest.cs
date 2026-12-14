using System.ComponentModel.DataAnnotations;

namespace Tabormat.Shared.DTOs;

/// <summary>
/// The 6-digit code from the registration e-mail with the password of the registration (D-059): the code proves the
/// mailbox, the password that the registration is the verifier's own. Both right verify the account and sign it in.
/// </summary>
public class VerifyEmailRequest
{
    [Required(ErrorMessage = "E-mail je povinný")]
    [MaxLength(256, ErrorMessage = "E-mail může mít maximálně 256 znaků")]
    public string Email { get; set; } = string.Empty;

    [Required(ErrorMessage = "Zadejte ověřovací kód z e-mailu")]
    [MaxLength(20, ErrorMessage = "Ověřovací kód má 6 číslic")]
    public string Code { get; set; } = string.Empty;

    [Required(ErrorMessage = "Heslo je povinné")]
    [MaxLength(256, ErrorMessage = "Heslo může mít maximálně 256 znaků")]
    public string Password { get; set; } = string.Empty;
}
