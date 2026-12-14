using System.Text.RegularExpressions;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Shared;

namespace Tabormat.Application.Services;

/// <summary>The rules live in <see cref="ContactRules"/> (shared with the application wizard); this maps them to the API's messages.</summary>
public class ContactValidator : IContactValidator
{
    // Phone regex: optional + followed by country code (1-3 digits), then 6-14 digits (with optional spaces/dashes)
    private static readonly Regex PhoneRegex = new(
        @"^\+?[0-9]{1,3}[\s-]?[0-9][\s-]?[0-9][\s-]?[0-9][\s-]?[0-9][\s-]?[0-9][\s-]?[0-9][\s-]?[0-9][\s-]?[0-9][\s-]?[0-9]?[\s-]?[0-9]?[\s-]?[0-9]?[\s-]?[0-9]?[\s-]?[0-9]?[\s-]?[0-9]?$",
        RegexOptions.Compiled);

    public ValidationResult ValidateEmail(string? email)
    {
        if (string.IsNullOrWhiteSpace(email))
        {
            return ValidationResult.Failure("E-mail je povinný.");
        }

        if (!ContactRules.IsValidEmail(email))
        {
            return ValidationResult.Failure("E-mail nemá platný formát.");
        }

        return ValidationResult.Success();
    }

    public ValidationResult ValidatePhone(string? phone)
    {
        if (string.IsNullOrWhiteSpace(phone))
        {
            return ValidationResult.Success();
        }

        return ContactRules.CheckPhone(phone) switch
        {
            PhoneNumberProblem.None => ValidationResult.Success(),
            PhoneNumberProblem.InvalidCharacters => ValidationResult.Failure("Telefonní číslo obsahuje neplatné znaky."),
            PhoneNumberProblem.TooShort => ValidationResult.Failure("Telefonní číslo je příliš krátké."),
            PhoneNumberProblem.TooLong => ValidationResult.Failure("Telefonní číslo je příliš dlouhé."),
            _ => ValidationResult.Failure("Telefonní číslo bez předvolby musí mít 9 číslic.")
        };
    }
}
