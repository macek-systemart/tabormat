using System.ComponentModel.DataAnnotations;

namespace Tabormat.Shared.DTOs;

public class CustomFieldOptionDto
{
    [Required(ErrorMessage = "Možnost výběru nesmí být prázdná")]
    [StringLength(200, MinimumLength = 1, ErrorMessage = "Možnost výběru musí mít 1 až 200 znaků")]
    public string Value { get; set; } = string.Empty;

    [Required(ErrorMessage = "Možnost výběru nesmí být prázdná")]
    [StringLength(200, MinimumLength = 1, ErrorMessage = "Možnost výběru musí mít 1 až 200 znaků")]
    public string Label { get; set; } = string.Empty;

    public int SortOrder { get; set; } = 0;
}
