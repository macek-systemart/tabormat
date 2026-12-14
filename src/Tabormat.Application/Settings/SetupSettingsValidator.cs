using Microsoft.Extensions.Options;

namespace Tabormat.Application.Settings;

/// <summary>A token that is configured must be long enough to be a secret; the message never contains it.</summary>
public sealed class SetupSettingsValidator : IValidateOptions<SetupSettings>
{
    public ValidateOptionsResult Validate(string? name, SetupSettings options) =>
        string.IsNullOrWhiteSpace(options.Token) || options.Token.Trim().Length >= SetupSettings.MinimumTokenLength
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail(
                $"Setup:Token (proměnná Setup__Token) musí mít aspoň {SetupSettings.MinimumTokenLength} znaků. Nechte ho prázdný, ať si instance vygeneruje vlastní, " +
                "nebo ho vytvořte příkazem `openssl rand -base64 24`.");
}
