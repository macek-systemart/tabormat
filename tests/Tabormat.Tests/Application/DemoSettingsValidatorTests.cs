using Microsoft.Extensions.Options;
using Tabormat.Application.Demo;
using Tabormat.Application.Settings;

namespace Tabormat.Tests.Application;

/// <summary>
/// The public demo is one organization with the demo accounts: <c>Demo:Enabled</c> never starts together with <c>Instance:AllowMultipleOrganizers</c>, in any
/// environment; and every account the demo publishes is in its reserved domain.
/// </summary>
[TestFixture]
public class DemoSettingsValidatorTests
{
    private static ValidateOptionsResult Validate(bool demo, bool allowMultipleOrganizers) =>
        new DemoSettingsValidator(Options.Create(new InstanceSettings { AllowMultipleOrganizers = allowMultipleOrganizers }))
            .Validate(null, new DemoSettings { Enabled = demo });

    [TestCase(false, false)]
    [TestCase(false, true, Description = "the tests open the registration of organizers without a demo")]
    [TestCase(true, false, Description = "a demo: one organization")]
    public void AnAllowedCombination_Passes(bool demo, bool allowMultipleOrganizers)
    {
        Assert.That(Validate(demo, allowMultipleOrganizers).Succeeded, Is.True);
    }

    [Test]
    public void ADemo_WithTheRegistrationOfMoreOrganizers_Fails_NamingBothVariables()
    {
        var result = Validate(demo: true, allowMultipleOrganizers: true);

        Assert.Multiple(() =>
        {
            Assert.That(result.Failed, Is.True);
            Assert.That(result.FailureMessage, Does.Contain("Demo__Enabled").And.Contain("Instance__AllowMultipleOrganizers"));
        });
    }

    [Test]
    public void TheDemoAccounts_AreAllInTheDemoDomain_OneOfThemAnOrganizer()
    {
        Assert.Multiple(() =>
        {
            Assert.That(DemoAccounts.Accounts.Select(a => a.Email), Has.All.EndsWith("@" + DemoAccounts.Domain));
            Assert.That(DemoAccounts.Accounts.Select(a => a.Email), Is.Unique);
            Assert.That(DemoAccounts.Accounts.Count(a => a.Role == Tabormat.Shared.Enums.UserRole.Organizer), Is.EqualTo(1));
            Assert.That(DemoAccounts.Accounts.Select(a => a.Email), Has.All.Matches<string>(DemoAccounts.IsDemoEmail));
        });
    }

    [TestCase("poradatel@tabormat.test", true)]
    [TestCase("Rodic9@TABORMAT.test", true, Description = "the case of an address does not matter")]
    [TestCase("rodic@example.org", false)]
    [TestCase("rodic@tabormat.test.example.org", false)]
    [TestCase("rodic@sub.tabormat.test", false, Description = "only the domain itself")]
    [TestCase("tabormat.test", false)]
    [TestCase("", false)]
    [TestCase(null, false)]
    public void IsDemoEmail_TellsTheDemoDomain(string? email, bool expected)
    {
        Assert.That(DemoAccounts.IsDemoEmail(email), Is.EqualTo(expected));
    }
}
