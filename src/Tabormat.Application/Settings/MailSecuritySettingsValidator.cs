using Microsoft.Extensions.Options;

namespace Tabormat.Application.Settings;

/// <summary>
/// <c>MailSecurity:AllowPrivateHosts</c> is allowed only where throw-away settings are (<see cref="StrictConfiguration"/>): in
/// Development, E2E and IntegrationTests. Any other environment, an unknown name included, does not start with it on.
/// </summary>
public sealed class MailSecuritySettingsValidator(string environmentName) : IValidateOptions<MailSecuritySettings>
{
    public ValidateOptionsResult Validate(string? name, MailSecuritySettings options) =>
        options.AllowPrivateHosts && StrictConfiguration.Applies(environmentName)
            ? ValidateOptionsResult.Fail(
                $"MailSecurity:AllowPrivateHosts je zapnuté v prostředí '{environmentName}'. Uvolňuje ochranu před připojením na interní síť " +
                "a smí být zapnuté jen v prostředích Development, E2E a IntegrationTests. Vypněte MailSecurity__AllowPrivateHosts.")
            : ValidateOptionsResult.Success;
}
