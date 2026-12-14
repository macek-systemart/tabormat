using System.ComponentModel.DataAnnotations;

namespace Tabormat.Shared.DTOs;

public class ResetPasswordRequest
{
    [Required]
    public string Token { get; set; } = string.Empty;

    [Required]
    [MinLength(8, ErrorMessage = "Heslo musí mít alespoň 8 znaků.")]
    public string NewPassword { get; set; } = string.Empty;
}
