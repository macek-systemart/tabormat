using Tabormat.Application.Models;

namespace Tabormat.Application.Interfaces;

public interface IDateOfBirthValidator
{
    ValidationResult ValidateDateOfBirth(DateTime? dateOfBirth);
    ValidationResult ValidateAgeRange(DateTime dateOfBirth, int? minAge, int? maxAge, DateTime campStartDate);
}
