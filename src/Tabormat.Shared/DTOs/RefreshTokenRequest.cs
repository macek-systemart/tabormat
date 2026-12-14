using System.ComponentModel.DataAnnotations;

namespace Tabormat.Shared.DTOs;

public class RefreshTokenRequest
{
    [Required(ErrorMessage = "Refresh token je povinný")]
    public string RefreshToken { get; set; } = string.Empty;
}
