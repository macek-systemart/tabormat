using Tabormat.Application.Models;

namespace Tabormat.Application.Interfaces;

public interface IContactValidator
{
    ValidationResult ValidateEmail(string? email);
    ValidationResult ValidatePhone(string? phone);
}
