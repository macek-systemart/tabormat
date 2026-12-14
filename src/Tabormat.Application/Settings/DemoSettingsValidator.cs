using Microsoft.Extensions.Options;

namespace Tabormat.Application.Settings;

/// <summary>
/// A demo is one organization with the demo accounts: <c>Demo:Enabled</c> together with <c>Instance:AllowMultipleOrganizers</c> would let any visitor
/// register an organizer of their own on it. Checked in every environment, the local ones included, because no stack of the tests needs both.
/// </summary>
public sealed class DemoSettingsValidator(IOptions<InstanceSettings> instance) : IValidateOptions<DemoSettings>
{
    public ValidateOptionsResult Validate(string? name, DemoSettings options) =>
        options.Enabled && instance.Value.AllowMultipleOrganizers
            ? ValidateOptionsResult.Fail(
                "Demo__Enabled nejde s Instance__AllowMultipleOrganizers: ukázka má jednu organizaci a v ní jen ukázkové účty. " +
                "Vypněte Instance__AllowMultipleOrganizers, nebo Demo__Enabled.")
            : ValidateOptionsResult.Success;
}
