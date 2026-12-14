using System.ComponentModel.DataAnnotations;

namespace Tabormat.Shared.DTOs;

public class UpsertCampEmailTemplateRequest
{
    [Required(ErrorMessage = "Předmět je povinný.")]
    [StringLength(200, MinimumLength = 1, ErrorMessage = "Předmět musí mít 1 až 200 znaků.")]
    public string Subject { get; set; } = string.Empty;

    [Required(ErrorMessage = "Text e-mailu je povinný.")]
    [StringLength(10000, MinimumLength = 1, ErrorMessage = "Text e-mailu musí mít 1 až 10 000 znaků.")]
    public string Body { get; set; } = string.Empty;

    public bool IsHtmlMode { get; set; }
}
