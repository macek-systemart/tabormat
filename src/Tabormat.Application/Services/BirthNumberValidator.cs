using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Shared;

namespace Tabormat.Application.Services;

/// <summary>The rules live in <see cref="BirthNumber"/> (shared with the application wizard); this maps them to the API's messages.</summary>
public class BirthNumberValidator : IBirthNumberValidator
{
    public ValidationResult ValidateBirthNumber(string? birthNumber)
    {
        if (string.IsNullOrWhiteSpace(birthNumber))
        {
            return ValidationResult.Success();
        }

        return BirthNumber.Check(birthNumber.Trim()) switch
        {
            BirthNumberProblem.None => ValidationResult.Success(),
            BirthNumberProblem.Month => ValidationResult.Failure("Rodné číslo obsahuje neplatný měsíc."),
            BirthNumberProblem.Day => ValidationResult.Failure("Rodné číslo obsahuje neplatný den."),
            BirthNumberProblem.Checksum => ValidationResult.Failure("Rodné číslo nemá platný kontrolní součet (není dělitelné 11)."),
            _ => ValidationResult.Failure("Rodné číslo nemá platný formát (očekávaný formát: YYMMDD/XXXX).")
        };
    }

    public DateTime? ExtractDateOfBirth(string birthNumber)
    {
        if (string.IsNullOrWhiteSpace(birthNumber))
            return null;

        return BirthNumber.DateOfBirth(birthNumber.Trim())?.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
    }
}
