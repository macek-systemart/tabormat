using System.ComponentModel.DataAnnotations;

namespace Tabormat.Shared;

/// <summary>
/// An e-mail that passes <see cref="ContactRules.IsValidEmail"/> once its surrounding spaces are trimmed (the account
/// e-mail is stored trimmed, D-044). The registration on the server and its forms use it, so a form never accepts an
/// address the API rejects (D-066: the registration used the looser <c>[EmailAddress]</c>, which let „a@b“ through). An
/// empty value is left to <c>[Required]</c>.
/// </summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Parameter)]
public sealed class ContactEmailAttribute : ValidationAttribute
{
    public ContactEmailAttribute()
        : base("Neplatný formát e-mailu")
    {
    }

    public override bool IsValid(object? value) =>
        value is not string email || string.IsNullOrWhiteSpace(email) || ContactRules.IsValidEmail(email.Trim());
}
