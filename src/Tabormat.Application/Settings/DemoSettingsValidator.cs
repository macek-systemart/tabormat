using Microsoft.Extensions.Options;

namespace Tabormat.Application.Settings;

/// <summary>
/// A demo never opens the registration of organizers: <c>Demo:Enabled</c> together with <c>Instance:AllowMultipleOrganizers</c> would let any visitor register
/// an account with an address of his own on it. The trial organizations of the demo need no such switch: they come only from <c>POST api/demo/organizers</c>,
/// with a made-up account. Checked in every environment, the local ones included, because no stack of the tests needs both.
/// </summary>
public sealed class DemoSettingsValidator(IOptions<InstanceSettings> instance) : IValidateOptions<DemoSettings>
{
    public ValidateOptionsResult Validate(string? name, DemoSettings options)
    {
        if (options.Enabled && instance.Value.AllowMultipleOrganizers)
        {
            return ValidateOptionsResult.Fail(
                "Demo__Enabled nejde s Instance__AllowMultipleOrganizers: v ukázce se nikdo neregistruje, zkušební organizaci si návštěvník " +
                "založí na stránce „Vlastní pořadatel“ bez svých údajů. Vypněte Instance__AllowMultipleOrganizers, nebo Demo__Enabled.");
        }

        return options.MaxTrialOrganizers < 1 || options.TrialOrganizersPerHour < 1
            ? ValidateOptionsResult.Fail("Demo__MaxTrialOrganizers a Demo__TrialOrganizersPerHour musí být aspoň 1.")
            : ValidateOptionsResult.Success;
    }
}
