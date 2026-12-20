using System.ComponentModel.DataAnnotations;
using Tabormat.Shared.Enums;

namespace Tabormat.Shared.DTOs;

/// <summary>Optional defaults for the first guardian, independent of the verified mail settings.</summary>
public sealed class ParentProfileRequest : IValidatableObject
{
    public string? FirstName { get; set; }
    public string? LastName { get; set; }
    public string? Phone { get; set; }
    public string? Address { get; set; }
    public Relationship? Relationship { get; set; }
    public bool PrefillGuardian { get; set; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (FirstName?.Trim().Length is 1 or > 50)
            yield return new("Jméno musí mít 2 až 50 znaků.", [nameof(FirstName)]);
        if (LastName?.Trim().Length is 1 or > 50)
            yield return new("Příjmení musí mít 2 až 50 znaků.", [nameof(LastName)]);
        if (Phone?.Trim() is { Length: > 0 } phone && (phone.Length > 20 || ContactRules.CheckPhone(phone) != PhoneNumberProblem.None))
            yield return new("Zadejte devítimístný telefon nebo číslo s mezinárodní předvolbou.", [nameof(Phone)]);
        if (Address?.Trim().Length > 200)
            yield return new("Adresa může mít nejvýše 200 znaků.", [nameof(Address)]);
        if (Relationship is { } relationship && !Enum.IsDefined(relationship))
            yield return new("Vyberte platný vztah k dítěti.", [nameof(Relationship)]);
    }
}

public sealed class ParentProfileResponse
{
    public ParentProfileRequest Profile { get; set; } = new();
    public string AccountEmail { get; set; } = string.Empty;
    public string? ContactEmail { get; set; }
    public bool CopyToAccount { get; set; }
}

public sealed class ParentContactCodeRequest
{
    [Required(ErrorMessage = "Zadejte kontaktní e-mail.")]
    [MaxLength(254, ErrorMessage = "Kontaktní e-mail může mít nejvýše 254 znaků.")]
    public string Email { get; set; } = string.Empty;
}

public sealed class ParentContactRequest
{
    [Required(ErrorMessage = "Zadejte kontaktní e-mail.")]
    [MaxLength(254, ErrorMessage = "Kontaktní e-mail může mít nejvýše 254 znaků.")]
    public string Email { get; set; } = string.Empty;

    [MaxLength(32, ErrorMessage = "Zadejte šestimístný ověřovací kód.")]
    public string? Code { get; set; }

    /// <summary>May only be changed for the already verified contact address.</summary>
    public bool CopyToAccount { get; set; }
}
