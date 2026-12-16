using System.ComponentModel.DataAnnotations;

namespace Tabormat.Shared.DTOs;

/// <summary>The trial organization a visitor of the public demo makes (<c>POST api/demo/organizers</c>): what it looks like, nothing about the visitor.</summary>
public class CreateDemoOrganizerRequest
{
    [Required(ErrorMessage = "Název organizace je povinný")]
    [StringLength(120, MinimumLength = 2, ErrorMessage = "Název organizace musí mít 2 až 120 znaků")]
    public string OrganizationName { get; set; } = string.Empty;

    [StringLength(60, ErrorMessage = "Zkrácený název smí mít nejvýše 60 znaků")]
    public string? ShortName { get; set; }

    /// <summary>The brand color <c>#RRGGBB</c>; null or empty = the default green.</summary>
    [RegularExpression("^(#[0-9A-Fa-f]{6})?$", ErrorMessage = Tabormat.Shared.BrandColor.InvalidMessage)]
    public string? BrandColor { get; set; }
}
