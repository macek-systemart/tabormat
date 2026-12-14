using System.ComponentModel.DataAnnotations;

namespace Tabormat.Shared.DTOs;

public class UpdateOrganizerPrivacyPolicyRequest
{
    [Required(ErrorMessage = "Text zásad je povinný.")]
    [MinLength(100, ErrorMessage = "Zásady musí mít alespoň 100 znaků.")]
    [MaxLength(50000, ErrorMessage = "Zásady mohou mít maximálně 50 000 znaků.")]
    public string Content { get; set; } = string.Empty;
}
