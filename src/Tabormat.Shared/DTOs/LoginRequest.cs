using System.ComponentModel.DataAnnotations;

namespace Tabormat.Shared.DTOs;

public class LoginRequest
{
    [Required(ErrorMessage = "E-mail je povinný")]
    [EmailAddress(ErrorMessage = "Neplatný formát e-mailu")]
    public string Email { get; set; } = string.Empty;

    [Required(ErrorMessage = "Heslo je povinné")]
    public string Password { get; set; } = string.Empty;
}
