using System.ComponentModel.DataAnnotations;
using Tabormat.Shared.Enums;

namespace Tabormat.Shared.DTOs;

public class RegisterRequest : IValidatableObject
{
    [Required(ErrorMessage = "E-mail je povinný")]
    [ContactEmail(ErrorMessage = "Neplatný formát e-mailu")]
    [MaxLength(256, ErrorMessage = "E-mail může mít maximálně 256 znaků")]
    public string Email { get; set; } = string.Empty;

    [Required(ErrorMessage = "Heslo je povinné")]
    [MinLength(8, ErrorMessage = "Heslo musí mít alespoň 8 znaků")]
    public string Password { get; set; } = string.Empty;

    [Required(ErrorMessage = "Role je povinná")]
    [EnumDataType(typeof(UserRole), ErrorMessage = "Neplatná role. Musí být Organizer nebo Parent")]
    public UserRole Role { get; set; }

    public RegistrationConfirmation? Confirmation { get; set; }

    // Optional organizer profile fields (used only when Role == Organizer)
    [MaxLength(200, ErrorMessage = "Název organizace může mít maximálně 200 znaků")]
    public string? OrganizationName { get; set; }

    [MaxLength(50, ErrorMessage = "Zkrácený název může mít maximálně 50 znaků")]
    public string? ShortName { get; set; }

    private string? _website;

    [Url(ErrorMessage = "Neplatný formát URL")]
    [MaxLength(500, ErrorMessage = "URL webu může mít maximálně 500 znaků")]
    public string? Website
    {
        get => _website;
        set => _website = OptionalUrl.Normalize(value);
    }

    [EmailAddress(ErrorMessage = "Neplatný formát kontaktního e-mailu")]
    [MaxLength(200, ErrorMessage = "Kontaktní e-mail může mít maximálně 200 znaků")]
    public string? ContactEmail { get; set; }

    [MaxLength(20, ErrorMessage = "Telefonní číslo může mít maximálně 20 znaků")]
    public string? ContactPhone { get; set; }

    // Billing info fields (required for Organizer: BillingName, Street, City, PostalCode)
    [MaxLength(200, ErrorMessage = "Fakturační název může mít maximálně 200 znaků")]
    public string? BillingName { get; set; }

    [MaxLength(20, ErrorMessage = "IČO může mít maximálně 20 znaků")]
    public string? ICO { get; set; }

    [MaxLength(20, ErrorMessage = "DIČ může mít maximálně 20 znaků")]
    public string? DIC { get; set; }

    [MaxLength(200, ErrorMessage = "Ulice může mít maximálně 200 znaků")]
    public string? Street { get; set; }

    [MaxLength(100, ErrorMessage = "Město může mít maximálně 100 znaků")]
    public string? City { get; set; }

    [MaxLength(10, ErrorMessage = "PSČ může mít maximálně 10 znaků")]
    public string? PostalCode { get; set; }

    [MaxLength(5, ErrorMessage = "Kód země může mít maximálně 5 znaků")]
    public string? Country { get; set; }

    [MaxLength(50, ErrorMessage = "Číslo účtu může mít maximálně 50 znaků")]
    public string? BankAccount { get; set; }

    [MaxLength(50, ErrorMessage = "IBAN může mít maximálně 50 znaků")]
    public string? BankAccountIBAN { get; set; }

    public bool IsVatPayer { get; set; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (Role == UserRole.Organizer)
        {
            if (string.IsNullOrWhiteSpace(OrganizationName))
                yield return new ValidationResult("Název organizace je povinný pro pořadatele", new[] { nameof(OrganizationName) });

            if (string.IsNullOrWhiteSpace(BillingName))
                yield return new ValidationResult("Fakturační název je povinný pro pořadatele", new[] { nameof(BillingName) });

            if (string.IsNullOrWhiteSpace(Street))
                yield return new ValidationResult("Ulice je povinná pro pořadatele", new[] { nameof(Street) });

            if (string.IsNullOrWhiteSpace(City))
                yield return new ValidationResult("Město je povinné pro pořadatele", new[] { nameof(City) });

            if (string.IsNullOrWhiteSpace(PostalCode))
                yield return new ValidationResult("PSČ je povinné pro pořadatele", new[] { nameof(PostalCode) });

        }
    }
}
