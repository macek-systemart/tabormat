using Microsoft.Extensions.Options;
using Tabormat.Application.Settings;

namespace Tabormat.Tests.Application;

// The endpoints of Google (GoogleSignIn__*) are for the fake Google of a local stack only: anywhere else any of them stops the start, because an instance would
// send its parents and its client secret elsewhere than to Google. Locally they must be absolute http(s) addresses. A message names the key, never the value.
[TestFixture]
public class GoogleSignInSettingsValidatorTests
{
    private static ValidateOptionsResult Validate(GoogleSignInSettings settings, string environment = "Production") =>
        new GoogleSignInSettingsValidator(environment).Validate(null, settings);

    private static GoogleSignInSettings Fake() => new()
    {
        AuthorizationEndpoint = "http://localhost:18090/authorize",
        TokenEndpoint = "http://fake-google:8080/token",
        Issuer = "http://fake-google:8080",
    };

    [Test]
    public void Defaults_AreValidEverywhere_AndAreGoogle()
    {
        var defaults = new GoogleSignInSettings();

        Assert.Multiple(() =>
        {
            Assert.That(Validate(defaults).Succeeded, Is.True);
            Assert.That(Validate(defaults, "Development").Succeeded, Is.True);
            Assert.That(defaults.AuthorizationEndpointOrGoogle, Is.EqualTo("https://accounts.google.com/o/oauth2/v2/auth"));
            Assert.That(defaults.TokenEndpointOrGoogle, Is.EqualTo("https://oauth2.googleapis.com/token"));
            Assert.That(defaults.IssuersOrGoogle, Is.EquivalentTo(new[] { "https://accounts.google.com", "accounts.google.com" }));
        });
    }

    [TestCase("Development")]
    [TestCase("E2E")]
    [TestCase("IntegrationTests")]
    public void AFakeGoogle_IsAllowedLocally_AndReplacesGoogle(string environment)
    {
        var fake = Fake();

        Assert.Multiple(() =>
        {
            Assert.That(Validate(fake, environment).Succeeded, Is.True);
            Assert.That(fake.AuthorizationEndpointOrGoogle, Is.EqualTo("http://localhost:18090/authorize"));
            Assert.That(fake.TokenEndpointOrGoogle, Is.EqualTo("http://fake-google:8080/token"));
            Assert.That(fake.IssuersOrGoogle, Is.EqualTo(new[] { "http://fake-google:8080" }));
        });
    }

    [TestCase("Production")]
    [TestCase("Staging")]
    [TestCase("Demo")]
    [TestCase("Anything")]
    public void AnyKey_StopsTheStartOutsideTheLocalEnvironments_NamingTheKeyAndNotTheValue(string environment)
    {
        foreach (var (settings, key) in new[]
                 {
                     (new GoogleSignInSettings { AuthorizationEndpoint = "https://evil.example/authorize" }, "GoogleSignIn:AuthorizationEndpoint"),
                     (new GoogleSignInSettings { TokenEndpoint = "https://evil.example/token" }, "GoogleSignIn:TokenEndpoint"),
                     (new GoogleSignInSettings { Issuer = "https://evil.example" }, "GoogleSignIn:Issuer"),
                 })
        {
            var result = Validate(settings, environment);

            Assert.Multiple(() =>
            {
                Assert.That(result.Failed, Is.True, key);
                Assert.That(result.FailureMessage, Does.Contain(key).And.Contain(key.Replace(":", "__", StringComparison.Ordinal)));
                Assert.That(result.FailureMessage, Does.Not.Contain("evil.example"));
            });
        }
    }

    [TestCase("localhost:18090/authorize")]
    [TestCase("/authorize")]
    [TestCase("ftp://fake-google/authorize")]
    public void ALocalEndpoint_MustBeAnAbsoluteHttpAddress(string endpoint)
    {
        var authorization = Validate(new GoogleSignInSettings { AuthorizationEndpoint = endpoint }, "E2E");
        var token = Validate(new GoogleSignInSettings { TokenEndpoint = endpoint }, "E2E");

        Assert.Multiple(() =>
        {
            Assert.That(authorization.FailureMessage, Is.EqualTo("GoogleSignIn:AuthorizationEndpoint musí být absolutní adresa http(s)."));
            Assert.That(token.FailureMessage, Is.EqualTo("GoogleSignIn:TokenEndpoint musí být absolutní adresa http(s)."));
        });
    }
}
