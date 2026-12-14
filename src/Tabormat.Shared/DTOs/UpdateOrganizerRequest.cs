using System.ComponentModel.DataAnnotations;

namespace Tabormat.Shared.DTOs;

public class UpdateOrganizerRequest
{
    [Required(ErrorMessage = "Název organizace je povinný")]
    [StringLength(120, MinimumLength = 2, ErrorMessage = "Název organizace musí mít 2 až 120 znaků")]
    public string OrganizationName { get; set; } = string.Empty;

    [StringLength(60, ErrorMessage = "Zkrácený název smí mít nejvýše 60 znaků")]
    public string? ShortName { get; set; }

    private string? _website;

    [StringLength(500, ErrorMessage = "Web smí mít nejvýše 500 znaků")]
    [Url(ErrorMessage = "Web musí být platná URL adresa")]
    public string? Website
    {
        get => _website;
        set => _website = OptionalUrl.Normalize(value);
    }

    [Required(ErrorMessage = "Kontaktní e-mail je povinný")]
    [EmailAddress(ErrorMessage = "Neplatný formát kontaktního e-mailu")]
    [StringLength(256, ErrorMessage = "Kontaktní e-mail smí mít nejvýše 256 znaků")]
    public string ContactEmail { get; set; } = string.Empty;

    [StringLength(50, ErrorMessage = "Kontaktní telefon smí mít nejvýše 50 znaků")]
    public string? ContactPhone { get; set; }

    /// <summary>
    /// The brand color <c>#RRGGBB</c>. Null keeps the stored one (a form that does not know the color must not wipe it, as it overwrites every other field of
    /// the profile), an empty text clears it.
    /// </summary>
    [RegularExpression("^(#[0-9A-Fa-f]{6})?$", ErrorMessage = Tabormat.Shared.BrandColor.InvalidMessage)]
    public string? BrandColor { get; set; }
}
