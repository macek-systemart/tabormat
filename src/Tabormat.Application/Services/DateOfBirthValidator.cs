using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Shared;

namespace Tabormat.Application.Services;

public class DateOfBirthValidator : IDateOfBirthValidator
{
    private readonly TimeProvider _timeProvider;

    public DateOfBirthValidator(TimeProvider timeProvider)
    {
        _timeProvider = timeProvider;
    }

    public ValidationResult ValidateDateOfBirth(DateTime? dateOfBirth)
    {
        if (dateOfBirth is null)
        {
            return ValidationResult.Failure("Datum narození je povinné.");
        }

        // The date of birth is a calendar date: "in the past" means before today in Prague, not before the UTC date
        // (which still shows yesterday until 01:00/02:00 Prague time).
        var pragueToday = PragueTime.ToPragueDate(_timeProvider.GetUtcNow().UtcDateTime);
        if (dateOfBirth.Value.Date >= pragueToday)
        {
            return ValidationResult.Failure("Datum narození musí být v minulosti.");
        }

        return ValidationResult.Success();
    }

    public ValidationResult ValidateAgeRange(DateTime dateOfBirth, int? minAge, int? maxAge, DateTime campStartDate)
    {
        if (minAge is null && maxAge is null)
        {
            return ValidationResult.Success();
        }

        var age = CalculateAge(dateOfBirth, campStartDate);

        if (minAge is not null && age < minAge.Value)
        {
            return ValidationResult.Failure($"Věk účastníka ({PluralForms.Years(age)}) je pod minimální hranicí {minAge.Value} let.");
        }

        if (maxAge is not null && age > maxAge.Value)
        {
            return ValidationResult.Failure($"Věk účastníka ({PluralForms.Years(age)}) je nad maximální hranicí {maxAge.Value} let.");
        }

        return ValidationResult.Success();
    }

    private static int CalculateAge(DateTime dateOfBirth, DateTime referenceDate)
    {
        var age = referenceDate.Year - dateOfBirth.Year;
        if (dateOfBirth.Date > referenceDate.AddYears(-age))
        {
            age--;
        }
        return age;
    }
}
