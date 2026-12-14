using System.ComponentModel.DataAnnotations;

namespace Tabormat.Shared.DTOs;

public class ForgotPasswordRequest
{
    [Required(ErrorMessage = "E-mail je povinný")]
    [EmailAddress(ErrorMessage = "Neplatný formát e-mailu")]
    [MaxLength(256, ErrorMessage = "E-mail může mít maximálně 256 znaků")]
    public string Email { get; set; } = string.Empty;
}
