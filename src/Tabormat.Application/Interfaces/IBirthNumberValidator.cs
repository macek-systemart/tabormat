using Tabormat.Application.Models;

namespace Tabormat.Application.Interfaces;

public interface IBirthNumberValidator
{
    ValidationResult ValidateBirthNumber(string? birthNumber);
    DateTime? ExtractDateOfBirth(string birthNumber);
}
