using System.ComponentModel.DataAnnotations;

namespace Tabormat.Shared.DTOs;

public class ChangePasswordRequest
{
    [Required]
    public string CurrentPassword { get; set; } = string.Empty;

    [Required]
    [MinLength(8, ErrorMessage = "Heslo musí mít alespoň 8 znaků.")]
    public string NewPassword { get; set; } = string.Empty;
}
