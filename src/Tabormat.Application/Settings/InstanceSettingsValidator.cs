using Microsoft.Extensions.Options;

namespace Tabormat.Application.Settings;

/// <summary>
/// <c>Instance:AllowMultipleOrganizers</c> is allowed only where throw-away settings are (<see cref="StrictConfiguration"/>): in
/// Development, E2E and IntegrationTests. Any other environment, an unknown name included, does not start with it on, because
/// anybody could then register an organizer on a public instance.
/// </summary>
public sealed class InstanceSettingsValidator(string environmentName) : IValidateOptions<InstanceSettings>
{
    public ValidateOptionsResult Validate(string? name, InstanceSettings options) =>
        options.AllowMultipleOrganizers && StrictConfiguration.Applies(environmentName)
            ? ValidateOptionsResult.Fail(
                $"Instance:AllowMultipleOrganizers je zapnuté v prostředí '{environmentName}'. Dovoluje komukoli zaregistrovat dalšího pořadatele " +
                "a smí být zapnuté jen v prostředích Development, E2E a IntegrationTests. Vypněte Instance__AllowMultipleOrganizers.")
            : ValidateOptionsResult.Success;
}
