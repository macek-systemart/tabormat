using Microsoft.Extensions.Options;
using Tabormat.Application.Settings;
using Tabormat.Shared;

namespace Tabormat.Tests.Application;

// The check of a new version and the update (Updates__*): the address of latest.json is https outside the local environments, the deploy hook is a hook of
// Render or nothing (the button of the owner never sends the server elsewhere), a message never names the hook (its key is a secret), and the check is on
// by default only outside the local environments.
[TestFixture]
public class UpdatesSettingsValidatorTests
{
    private const string Hook = "https://api.render.com/deploy/srv-d0abc123?key=s3cr3t-k3y";

    private static ValidateOptionsResult Validate(UpdatesSettings settings, string environment = "Production") =>
        new UpdatesSettingsValidator(environment).Validate(null, settings);

    [Test]
    public void Defaults_AreValid_AndPointToTheProject()
    {
        var defaults = new UpdatesSettings();

        Assert.That(Validate(defaults).Succeeded, Is.True);
        Assert.Multiple(() =>
        {
            Assert.That(defaults.CheckEnabled, Is.Null, "unset = the default of the environment");
            Assert.That(defaults.LatestJsonUrl, Is.EqualTo(ProjectLinks.LatestJson));
            Assert.That(defaults.RenderDeployHookUrl, Is.Null);
        });
    }

    [TestCase("Production", true)]
    [TestCase("Staging", true)]
    [TestCase("Beta", true)]
    [TestCase("Development", false)]
    [TestCase("E2E", false)]
    [TestCase("IntegrationTests", false)]
    public void TheCheck_IsOnByDefaultOnlyOutsideTheLocalEnvironments(string environment, bool on)
    {
        Assert.Multiple(() =>
        {
            Assert.That(new UpdatesSettings().ChecksForUpdates(environment), Is.EqualTo(on));
            Assert.That(new UpdatesSettings { CheckEnabled = false }.ChecksForUpdates(environment), Is.False, "the setting wins");
            Assert.That(new UpdatesSettings { CheckEnabled = true }.ChecksForUpdates(environment), Is.True, "the setting wins");
        });
    }

    [TestCase("https://tabory.example.cz/latest.json")]
    [TestCase("https://example.com/a/b/latest.json?channel=stable")]
    public void AnHttpsAddressOfLatestJson_IsValidEverywhere(string url)
    {
        Assert.That(Validate(new UpdatesSettings { LatestJsonUrl = url }).Succeeded, Is.True);
        Assert.That(Validate(new UpdatesSettings { LatestJsonUrl = url }, "Development").Succeeded, Is.True);
    }

    [Test]
    public void AnHttpAddressOfLatestJson_IsValidOnlyLocally()
    {
        var settings = new UpdatesSettings { LatestJsonUrl = "http://localhost:8080/latest.json" };

        Assert.That(Validate(settings, "Development").Succeeded, Is.True);
        Assert.That(Validate(settings, "E2E").Succeeded, Is.True);
        var strict = Validate(settings, "Production");
        Assert.That(strict.Failed, Is.True);
        Assert.That(strict.FailureMessage, Does.Contain("Updates:LatestJsonUrl").And.Contain("https://").And.Contain("Updates__LatestJsonUrl"));
    }

    [TestCase("")]
    [TestCase("latest.json", TestName = "ARelativeAddress")]
    [TestCase("ftp://example.com/latest.json", TestName = "AnotherScheme")]
    [TestCase("https://user:pw@example.com/latest.json", TestName = "AUserName")]
    [TestCase("https://example.com/latest.json#x", TestName = "AFragment")]
    [TestCase(" https://example.com/latest.json", TestName = "ASpace")]
    public void AnAddressOfLatestJsonThatIsNoAddress_Fails_NamingTheKey(string url)
    {
        var result = Validate(new UpdatesSettings { LatestJsonUrl = url }, "Development");

        Assert.That(result.Failed, Is.True);
        Assert.That(result.FailureMessage, Does.Contain("Updates:LatestJsonUrl").And.Contain("Updates__LatestJsonUrl"));
        Assert.That(result.FailureMessage, Does.Not.Contain("pw@").And.Not.Contain("example.com"), "never the value: it may carry a password");
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("   ")]
    [TestCase(Hook)]
    [TestCase("https://api.render.com/deploy/srv-d0abc123")]
    [TestCase("https://API.render.com/deploy/srv-d0abc123?key=k", TestName = "TheHostInCapitals")]
    public void NoHookOrAHookOfRender_IsValid(string? hook) =>
        Assert.That(Validate(new UpdatesSettings { RenderDeployHookUrl = hook }).Succeeded, Is.True);

    [TestCase("http://api.render.com/deploy/srv-d0abc123?key=s3cr3t-k3y", TestName = "Http")]
    [TestCase("https://api.render.com.evil.example/deploy/srv-d0abc123?key=s3cr3t-k3y", TestName = "AHostThatStartsLikeRender")]
    [TestCase("https://evil.example/deploy/srv-d0abc123?key=s3cr3t-k3y", TestName = "AnotherHost")]
    [TestCase("https://render.com/deploy/srv-d0abc123?key=s3cr3t-k3y", TestName = "TheWebOfRender")]
    [TestCase("https://api.render.com:8443/deploy/srv-d0abc123?key=s3cr3t-k3y", TestName = "AnotherPort")]
    [TestCase("https://s3cr3t-k3y@api.render.com/deploy/srv-d0abc123", TestName = "AUserName")]
    [TestCase("https://api.render.com/v1/services?key=s3cr3t-k3y", TestName = "AnotherPath")]
    [TestCase("https://api.render.com/deploy/?key=s3cr3t-k3y", TestName = "NoService")]
    [TestCase("https://api.render.com/deploy/../v1/services?key=s3cr3t-k3y", TestName = "ADotSegmentOutOfDeploy")]
    [TestCase("https://api.render.com/deploy/srv-d0abc123?key=s3cr3t-k3y#x", TestName = "AFragment")]
    [TestCase(" https://api.render.com/deploy/srv-d0abc123?key=s3cr3t-k3y", TestName = "ASpace")]
    [TestCase("api.render.com/deploy/srv-d0abc123?key=s3cr3t-k3y", TestName = "NoScheme")]
    public void AnyOtherHook_Fails_NamingTheKeyButNeverItsValue(string hook)
    {
        // Also in the local environments: the hook is never anything but Render.
        foreach (var environment in new[] { "Production", "Development" })
        {
            var result = Validate(new UpdatesSettings { RenderDeployHookUrl = hook }, environment);

            Assert.That(result.Failed, Is.True, environment);
            Assert.That(result.FailureMessage, Does.Contain("Updates:RenderDeployHookUrl").And.Contain("Updates__RenderDeployHookUrl"));
            Assert.That(result.FailureMessage, Does.Not.Contain("s3cr3t-k3y").And.Not.Contain("srv-d0abc123"), "the hook is a secret");
        }
    }
}
