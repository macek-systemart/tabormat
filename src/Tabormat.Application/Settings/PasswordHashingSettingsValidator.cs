using Microsoft.Extensions.Options;

namespace Tabormat.Application.Settings;

/// <summary>
/// The work factor of the password hashes is a number BCrypt accepts everywhere, and outside the local environments
/// (<see cref="StrictConfiguration"/>) at least the production value. A lower one would weaken new hashes, and it would also
/// make the check of an unknown account (a hash at the configured factor) answer faster than the check of a real one (a stored
/// hash at 12), which is the difference the dummy hash exists to remove (security#12).
/// </summary>
public sealed class PasswordHashingSettingsValidator(string environmentName) : IValidateOptions<PasswordHashingSettings>
{
    public ValidateOptionsResult Validate(string? name, PasswordHashingSettings options)
    {
        var factor = options.PasswordHashWorkFactor;
        if (factor is < PasswordHashingSettings.LowestWorkFactor or > PasswordHashingSettings.HighestWorkFactor)
        {
            return ValidateOptionsResult.Fail(
                $"Security:PasswordHashWorkFactor musí být číslo od {PasswordHashingSettings.LowestWorkFactor} do {PasswordHashingSettings.HighestWorkFactor}; " +
                $"je {factor}. Nastavte ho proměnnou prostředí Security__PasswordHashWorkFactor, nebo ji smažte (výchozí je {PasswordHashingSettings.ProductionWorkFactor}).");
        }

        return factor < PasswordHashingSettings.ProductionWorkFactor && StrictConfiguration.Applies(environmentName)
            ? ValidateOptionsResult.Fail(
                $"Security:PasswordHashWorkFactor je {factor} v prostředí '{environmentName}'. Nižší než {PasswordHashingSettings.ProductionWorkFactor} " +
                "smí být jen v prostředích Development, E2E a IntegrationTests (testy by jinak hashovaly tisíce hesel pomalu). " +
                "Smažte Security__PasswordHashWorkFactor.")
            : ValidateOptionsResult.Success;
    }
}
