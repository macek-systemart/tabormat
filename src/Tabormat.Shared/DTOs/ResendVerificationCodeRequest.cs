using System.ComponentModel.DataAnnotations;

namespace Tabormat.Shared.DTOs;

/// <summary>„Poslat nový kód“ (D-059): the answer is the same whether the e-mail has an account waiting for verification.</summary>
public class ResendVerificationCodeRequest
{
    [Required(ErrorMessage = "E-mail je povinný")]
    [MaxLength(256, ErrorMessage = "E-mail může mít maximálně 256 znaků")]
    public string Email { get; set; } = string.Empty;
}
