using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using MimeKit;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Models;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests;

// C7: outside the local environments (Development, E2E, IntegrationTests) the API refuses to start with the development
// defaults, instead of sending localhost links or opening the registration of organizers. The checks themselves are unit
// tested; these tests prove they are wired into the real host and that a correct configuration still starts.
public class ConfigurationValidationTests
{
    [Test]
    public void Startup_InProductionWithLocalhostFrontend_Fails()
    {
        using var factory = new TabormatApiFactory(new Dictionary<string, string?>
        {
            ["Frontend:BaseUrl"] = "http://localhost:5081",
        }, environment: "Production");

        var failure = Assert.Catch(() => factory.CreateClient());

        Assert.That(failure!.ToString(), Does.Contain("Frontend:BaseUrl"));
    }

    // The image runs as Production on every instance, so appsettings.Production.json carries no address of the SaaS: an instance
    // that is not given its own addresses does not start, instead of sending links to somebody else's host.
    // A null override takes the key of the test factory away, so the host reads the real appsettings of the environment.
    [Test]
    public void Startup_InProductionWithoutTheAddressesOfTheInstance_FailsNamingThem()
    {
        using var factory = new TabormatApiFactory(new Dictionary<string, string?>
        {
            ["Frontend:BaseUrl"] = null,
            ["PublicUrls:Api"] = null,
        }, environment: "Production");

        var failure = Assert.Catch(() => factory.CreateClient());

        Assert.That(failure!.ToString(), Does.Contain("Frontend:BaseUrl").And.Contain("PublicUrls:Api"));
    }

    // A Production given its two addresses starts and answers; there is nothing else to configure for it.
    [Test]
    public async Task Startup_InProductionWithTheAddressesOfTheInstance_Works()
    {
        using var factory = new TabormatApiFactory(new Dictionary<string, string?>
        {
            ["Frontend:BaseUrl"] = "https://app.tabormat.test",
            ["PublicUrls:Api"] = "https://api.tabormat.test",
        }, environment: "Production");

        var response = await factory.CreateClient().GetAsync("/api/system/version");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
    }

    // Instance:AllowMultipleOrganizers lets anybody register another organizer: it is refused outside the local
    // environments, Production and any stage alike, so it cannot be left on by mistake on a public instance.
    [TestCase("Production")]
    [TestCase("Staging")]
    public void Startup_WithMultipleOrganizersAllowedOutsideALocalEnvironment_Fails(string environment)
    {
        using var factory = new TabormatApiFactory(new Dictionary<string, string?>
        {
            ["Frontend:BaseUrl"] = "https://app.tabormat.test",
            ["PublicUrls:Api"] = "https://api.tabormat.test",
            ["Instance:AllowMultipleOrganizers"] = "true",
        }, environment: environment);

        var failure = Assert.Catch(() => factory.CreateClient());

        Assert.That(failure!.ToString(), Does.Contain("Instance:AllowMultipleOrganizers"));
    }

    // The endpoints of a fake Google are for the local stacks: a Production given one does not start, instead of sending its parents and the client secret elsewhere.
    [Test]
    public void Startup_InProductionWithAFakeGoogle_FailsNamingTheKey()
    {
        using var factory = new TabormatApiFactory(new Dictionary<string, string?>
        {
            ["Frontend:BaseUrl"] = "https://app.tabormat.test",
            ["PublicUrls:Api"] = "https://api.tabormat.test",
            ["GoogleSignIn:TokenEndpoint"] = "https://fake-google.example/token",
        }, environment: "Production");

        var failure = Assert.Catch(() => factory.CreateClient());

        Assert.That(failure!.ToString(), Does.Contain("GoogleSignIn:TokenEndpoint").And.Not.Contain("fake-google.example"));
    }

    // An organizer of the public demo is the sample one or a trial one made on its page: it does not start with the registration of more organizers open, in a
    // local environment either (the hosts of these tests open it by default).
    [Test]
    public void Startup_WithTheDemoAndMultipleOrganizersAllowed_Fails()
    {
        using var factory = new TabormatApiFactory(new Dictionary<string, string?>
        {
            ["Demo:Enabled"] = "true",
            ["Instance:AllowMultipleOrganizers"] = "true",
        });

        var failure = Assert.Catch(() => factory.CreateClient());

        Assert.That(failure!.ToString(), Does.Contain("Demo__Enabled nejde s Instance__AllowMultipleOrganizers"));
    }

    [Test]
    public async Task Startup_InProductionWithTheDefault_RefusesTheRegistrationOfAnOrganizer()
    {
        using var factory = new TabormatApiFactory(new Dictionary<string, string?>
        {
            ["Frontend:BaseUrl"] = "https://app.tabormat.test",
            ["PublicUrls:Api"] = "https://api.tabormat.test",
        }, environment: "Production");

        var response = await factory.CreateClient().PostAsJsonAsync("/api/auth/register", new RegisterRequest
        {
            Email = Sessions.UniqueEmail("organizer"),
            Password = Sessions.Password,
            Role = UserRole.Organizer,
            OrganizationName = "IT Tábory z.s.",
        });

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
    }

    [Test]
    public async Task Startup_InAStageWithExplicitConfiguration_Works()
    {
        using var factory = new TabormatApiFactory(new Dictionary<string, string?>
        {
            ["Frontend:BaseUrl"] = "https://staging.tabormat.test",
            ["PublicUrls:Api"] = "https://api.staging.tabormat.test",
        }, environment: "Staging");

        var response = await factory.CreateClient().GetAsync("/api/system/version");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
    }

    // D-107: the public address of the API (the logo in the signature of e-mails) is checked by the real host too: a stage that kept the
    // development default would put a localhost address into the signature of every e-mail.
    [Test]
    public void Startup_InAStageWithTheLocalhostPublicApiAddress_Fails()
    {
        using var factory = new TabormatApiFactory(new Dictionary<string, string?>
        {
            ["Frontend:BaseUrl"] = "https://staging.tabormat.test",
            ["PublicUrls:Api"] = "http://localhost:5269",
        }, environment: "Staging");

        var failure = Assert.Catch(() => factory.CreateClient());

        Assert.That(failure!.ToString(), Does.Contain("PublicUrls:Api").And.Contain("PublicUrls__Api"));
    }

    // The check of the Backups section is wired into the real host: a retention of the dumps before migrations out of 1–50 stops the start, naming the key.
    // The redirect addresses of the OAuth clients come from the configuration (D-108): an entry that is not an https address in its canonical form stops the start.
    [Test]
    public void Startup_WithARedirectAddressThatIsNotHttps_FailsNamingTheKey()
    {
        using var factory = new TabormatApiFactory(new Dictionary<string, string?>
        {
            ["Mcp:RedirectUris:0"] = "http://client.example/cb",
        });

        var failure = Assert.Catch(() => factory.CreateClient());

        Assert.That(failure!.ToString(), Does.Contain("Mcp:RedirectUris"));
    }

    [Test]
    public void Startup_WithABackupRetentionOutOfRange_FailsNamingTheKey()
    {
        using var factory = new TabormatApiFactory(new Dictionary<string, string?>
        {
            ["Backups:RetainBeforeMigrations"] = "0",
        });

        var failure = Assert.Catch(() => factory.CreateClient());

        Assert.That(failure!.ToString(), Does.Contain("Backups:RetainBeforeMigrations").And.Contain("Backups__RetainBeforeMigrations"));
    }

    // The check of the Updates section is wired into the real host: a deploy hook that is not one of Render stops the start, naming the key and never the
    // address (its key is a secret).
    [Test]
    public void Startup_WithADeployHookThatIsNotOneOfRender_FailsNamingTheKeyOnly()
    {
        using var factory = new TabormatApiFactory(new Dictionary<string, string?>
        {
            ["Updates:RenderDeployHookUrl"] = "https://hooks.example.com/deploy/srv-x?key=it-hook-s3cr3t",
        });

        var failure = Assert.Catch(() => factory.CreateClient());

        Assert.That(failure!.ToString(), Does.Contain("Updates:RenderDeployHookUrl").And.Contain("Updates__RenderDeployHookUrl"));
        Assert.That(failure.ToString(), Does.Not.Contain("it-hook-s3cr3t").And.Not.Contain("hooks.example.com"));
    }

    // D-094: the check of the MailVerification section is wired into the real host (a typo in a DNS server must not surface
    // only with the first incoming message), and the verifier is registered and honours the switch.
    [Test]
    public void Startup_WithAMailVerificationDnsServerThatIsNotAnIpAddress_Fails()
    {
        using var factory = new TabormatApiFactory(new Dictionary<string, string?>
        {
            ["MailVerification:DnsServers:0"] = "dns.example.com",
        });

        var failure = Assert.Catch(() => factory.CreateClient());

        Assert.That(failure!.ToString(), Does.Contain("MailVerification:DnsServers:0"));
    }

    [Test]
    public async Task Startup_WithMailVerificationOff_TheVerifierAnswersUnknownWithoutAskingDns()
    {
        using var factory = new TabormatApiFactory(new Dictionary<string, string?> { ["MailVerification:Enabled"] = "false" });
        factory.CreateClient();

        var verifier = factory.Services.GetRequiredService<ISenderVerifier>();
        var result = await verifier.VerifyAsync(new MimeMessage(), null);

        Assert.Multiple(() =>
        {
            Assert.That(factory.Services.GetRequiredService<ISenderVerifier>(), Is.SameAs(verifier));
            Assert.That(result.Status, Is.EqualTo(SenderVerificationStatus.Unknown));
            Assert.That(result.Cause, Is.EqualTo(SenderVerificationCause.Disabled));
        });
    }
}
