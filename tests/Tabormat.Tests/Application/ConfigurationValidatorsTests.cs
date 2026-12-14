using Tabormat.Application.Settings;

namespace Tabormat.Tests.Application;

/// <summary>C7: fail-fast checks of Frontend:BaseUrl outside the local environments.</summary>
[TestFixture]
public class ConfigurationValidatorsTests
{
    [TestCase("Development", false)]
    [TestCase("E2E", false)]
    [TestCase("IntegrationTests", false)]
    [TestCase("development", false)]
    [TestCase("Staging", true)]
    [TestCase("Production", true)]
    [TestCase("Beta", true, Description = "a stage under any other name is strict")]
    [TestCase("", true)]
    public void StrictConfiguration_AppliesOutsideTheLocalEnvironments(string environment, bool expected)
    {
        Assert.That(StrictConfiguration.Applies(environment), Is.EqualTo(expected));
    }

    // === Frontend:BaseUrl ===

    [TestCase("Production", "https://app.tabormat.cz", true)]
    [TestCase("Staging", "https://staging.tabormat.cz/", true)]
    [TestCase("Beta", "http://beta.internal:8080", true)]
    [TestCase("Production", "http://localhost:5269", false, Description = "the default of appsettings.json")]
    [TestCase("Production", "http://127.0.0.1:5081", false)]
    [TestCase("Production", "http://[::1]:5081", false)]
    [TestCase("Production", "app.tabormat.cz", false, Description = "not absolute")]
    [TestCase("Production", "/app", false)]
    [TestCase("Production", "", false)]
    [TestCase("Production", "ftp://app.tabormat.cz", false)]
    [TestCase("Development", "http://localhost:5081", true)]
    [TestCase("E2E", "http://localhost:15081", true)]
    [TestCase("IntegrationTests", "", true)]
    public void FrontendBaseUrl_MustBeARealUrlOutsideTheLocalEnvironments(string environment, string baseUrl, bool valid)
    {
        var result = new FrontendSettingsValidator(environment).Validate(null, new FrontendSettings { BaseUrl = baseUrl });

        Assert.That(result.Succeeded, Is.EqualTo(valid), result.FailureMessage);
        if (!valid)
        {
            Assert.That(result.FailureMessage, Does.Contain("Frontend:BaseUrl").And.Contain("Frontend__BaseUrl"));
        }
    }

    // === PublicUrls:Api (D-107) ===

    [TestCase("Production", "https://api.tabormat.cz", true)]
    [TestCase("Staging", "https://api.staging.tabormat.cz", true)]
    [TestCase("Beta", "https://api.beta.internal:8443", true)]
    [TestCase("Production", "http://api.tabormat.cz", false, Description = "outside the local environments the logo address is https")]
    [TestCase("Production", "http://localhost:5269", false, Description = "the default of appsettings.json")]
    [TestCase("Production", "https://localhost:5269", false)]
    [TestCase("Staging", "https://127.0.0.1", false)]
    [TestCase("Production", "api.tabormat.cz", false, Description = "not absolute")]
    [TestCase("Production", "", false)]
    [TestCase("Production", "ftp://api.tabormat.cz", false)]
    [TestCase("Production", "https://api.tabormat.cz/", false, Description = "the paths of the API are appended, so no closing slash")]
    [TestCase("Development", "http://localhost:5269/", false, Description = "the shape is checked everywhere")]
    [TestCase("Production", "https://user:pw@api.tabormat.cz", false)]
    [TestCase("Production", "https://api.tabormat.cz?x=1", false)]
    [TestCase("Production", " https://api.tabormat.cz", false)]
    [TestCase("Development", "http://localhost:5269", true)]
    [TestCase("E2E", "http://localhost:15269", true)]
    [TestCase("IntegrationTests", "http://localhost:15269", true)]
    [TestCase("Development", "", false)]
    public void PublicApiUrl_MustBeAnAddressOfTheApiItsPathsCanBeAppendedTo(string environment, string api, bool valid)
    {
        var result = new PublicUrlsSettingsValidator(environment).Validate(null, new PublicUrlsSettings { Api = api });

        Assert.That(result.Succeeded, Is.EqualTo(valid), result.FailureMessage);
        if (!valid)
        {
            Assert.That(result.FailureMessage, Does.Contain("PublicUrls:Api").And.Contain("PublicUrls__Api"));
        }
    }

    // === Instance:AllowMultipleOrganizers ===

    [TestCase("Development", true, true)]
    [TestCase("E2E", true, true)]
    [TestCase("IntegrationTests", true, true)]
    [TestCase("Production", false, true, Description = "the default: one organization")]
    [TestCase("Staging", false, true)]
    [TestCase("Production", true, false, Description = "anybody could register an organizer on a public instance")]
    [TestCase("production", true, false)]
    [TestCase("Staging", true, false)]
    [TestCase("Beta", true, false, Description = "a stage under any other name is strict")]
    [TestCase("", true, false)]
    public void Instance_AllowMultipleOrganizersIsRefusedOutsideTheLocalEnvironments(string environment, bool allowMultipleOrganizers, bool valid)
    {
        var result = new InstanceSettingsValidator(environment).Validate(null, new InstanceSettings { AllowMultipleOrganizers = allowMultipleOrganizers });

        Assert.That(result.Succeeded, Is.EqualTo(valid), result.FailureMessage);
        if (!valid)
        {
            Assert.That(result.FailureMessage, Does.Contain("Instance:AllowMultipleOrganizers").And.Contain("Instance__AllowMultipleOrganizers"));
        }
    }

    [Test]
    public void Instance_TheDefaultAllowsOneOrganizationOnly()
    {
        Assert.That(new InstanceSettings().AllowMultipleOrganizers, Is.False);
    }

    // === Security:PasswordHashWorkFactor (D-135) ===

    [Test]
    public void PasswordHashing_TheDefaultIsTheProductionWorkFactor()
    {
        Assert.Multiple(() =>
        {
            Assert.That(new PasswordHashingSettings().PasswordHashWorkFactor, Is.EqualTo(12));
            Assert.That(PasswordHashingSettings.ProductionWorkFactor, Is.EqualTo(12));
            Assert.That(new PasswordHashingSettingsValidator("Production").Validate(null, new PasswordHashingSettings()).Succeeded, Is.True);
        });
    }

    [TestCase("Production", 12, true)]
    [TestCase("Production", 13, true)]
    [TestCase("Staging", 12, true)]
    [TestCase("Beta", 14, true)]
    [TestCase("Production", 11, false, Description = "weaker than the stored hashes of the real accounts")]
    [TestCase("Production", 10, false)]
    [TestCase("Production", 4, false)]
    [TestCase("Staging", 4, false)]
    [TestCase("Beta", 4, false, Description = "a stage under any name is strict")]
    [TestCase("", 4, false)]
    [TestCase("Production", 3, false)]
    [TestCase("Production", 0, false)]
    [TestCase("Production", -1, false)]
    [TestCase("Production", 32, false)]
    [TestCase("Development", 4, true)]
    [TestCase("E2E", 4, true)]
    [TestCase("IntegrationTests", 4, true)]
    [TestCase("IntegrationTests", 12, true)]
    [TestCase("Development", 3, false, Description = "BCrypt itself refuses below 4, so a local environment fails at start, not at the first hash")]
    [TestCase("E2E", 32, false)]
    public void PasswordHashing_WorkFactorIsHeldAtProductionOutsideTheLocalEnvironments(string environment, int factor, bool valid)
    {
        var result = new PasswordHashingSettingsValidator(environment).Validate(null, new PasswordHashingSettings { PasswordHashWorkFactor = factor });

        Assert.That(result.Succeeded, Is.EqualTo(valid), result.FailureMessage);
        if (!valid)
        {
            Assert.That(result.FailureMessage, Does.Contain("Security:PasswordHashWorkFactor").And.Contain("Security__PasswordHashWorkFactor"));
        }
    }
}
