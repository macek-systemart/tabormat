using Tabormat.Application.Models;

namespace Tabormat.Application.Interfaces;

public interface ITextFieldValidator
{
    string Trim(string? value);
    ValidationResult ValidateRequired(string? value, string fieldName);
    ValidationResult ValidateLength(string? value, int minLength, int maxLength, string fieldName);
}
