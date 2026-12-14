using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Shared;

namespace Tabormat.Application.Services;

public class TextFieldValidator : ITextFieldValidator
{
    public string Trim(string? value)
    {
        return value?.Trim() ?? string.Empty;
    }

    public ValidationResult ValidateRequired(string? value, string fieldName)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return ValidationResult.Failure($"Pole '{fieldName}' je povinné.");
        }

        return ValidationResult.Success();
    }

    public ValidationResult ValidateLength(string? value, int minLength, int maxLength, string fieldName)
    {
        if (value is null)
        {
            return ValidationResult.Success();
        }

        if (value.Length < minLength)
        {
            return ValidationResult.Failure($"Pole '{fieldName}' musí mít alespoň {PluralForms.Characters(minLength)}.");
        }

        if (value.Length > maxLength)
        {
            return ValidationResult.Failure($"Pole '{fieldName}' může mít maximálně {PluralForms.Characters(maxLength)}.");
        }

        return ValidationResult.Success();
    }
}
