using Tabormat.Application.Settings;

namespace Tabormat.Tests.OAuth;

/// <summary>Fail-fast check of the section <c>Mcp</c> (D-108).</summary>
[TestFixture]
public class McpSettingsValidatorTests
{
    private static McpSettings Settings(params string[] origins) => new() { AllowedOrigins = origins };

    private static Microsoft.Extensions.Options.ValidateOptionsResult Validate(string environment, McpSettings settings) =>
        new McpSettingsValidator(environment).Validate(null, settings);

    [Test]
    public void Defaults_AreValidEverywhere()
    {
        Assert.That(Validate("Production", new McpSettings()).Succeeded, Is.True);
        Assert.That(Validate("Staging", new McpSettings()).Succeeded, Is.True);
        Assert.That(Validate("Development", new McpSettings()).Succeeded, Is.True);
    }

    [Test]
    public void NoOrigins_IsValid_NoBrowserMayCall()
    {
        Assert.That(Validate("Production", Settings()).Succeeded, Is.True);
    }

    [TestCase("https://claude.ai/")]
    [TestCase("https://claude.ai/path")]
    [TestCase("https://claude.ai?x=1")]
    [TestCase("https://claude.ai#x")]
    [TestCase("https://user@claude.ai")]
    [TestCase("claude.ai")]
    [TestCase("*")]
    [TestCase("https://*.claude.ai")]
    [TestCase("")]
    [TestCase(" https://claude.ai")]
    [TestCase("ftp://claude.ai")]
    public void Origin_NotAnOrigin_IsInvalid(string origin)
    {
        var result = Validate("Production", Settings(origin));

        Assert.That(result.Failed, Is.True);
        Assert.That(result.FailureMessage, Does.Contain("Mcp:AllowedOrigins"));
    }

    [TestCase("Production")]
    [TestCase("Staging")]
    public void Origin_HttpOrLocalhost_IsInvalidOutsideLocalEnvironments(string environment)
    {
        Assert.That(Validate(environment, Settings("http://claude.ai")).Failed, Is.True);
        Assert.That(Validate(environment, Settings("https://localhost")).Failed, Is.True);
        Assert.That(Validate(environment, Settings("https://127.0.0.1:5000")).Failed, Is.True);
    }

    [TestCase("Development")]
    [TestCase("E2E")]
    [TestCase("IntegrationTests")]
    public void Origin_HttpLocalhost_IsValidInLocalEnvironments(string environment)
    {
        Assert.That(Validate(environment, Settings("http://localhost:5081", "https://claude.ai")).Succeeded, Is.True);
    }

    [TestCase(0)]
    [TestCase(-1)]
    [TestCase(100_001)]
    public void Limit_OutOfRange_IsInvalid(int limit)
    {
        foreach (var settings in new[]
                 {
                     new McpSettings { AuthorizePermitLimit = limit },
                     new McpSettings { TokenPermitLimit = limit },
                     new McpSettings { RegisterPermitLimit = limit },
                     new McpSettings { RevokePermitLimit = limit },
                     new McpSettings { ReadPermitLimit = limit },
                     new McpSettings { WritePermitLimit = limit },
                     new McpSettings { LinkPermitLimit = limit },
                 })
        {
            Assert.That(Validate("Production", settings).Failed, Is.True);
        }
    }

    [TestCase(0)]
    [TestCase(-1)]
    [TestCase(101)]
    public void LinkMaxOpens_OutOfRange_IsInvalid(int max)
    {
        Assert.That(Validate("Production", new McpSettings { LinkMaxOpens = max }).Failed, Is.True);
    }

    [TestCase(9)]
    [TestCase(1_000_001)]
    public void MaxClients_OutOfRange_IsInvalid(int max)
    {
        Assert.That(Validate("Production", new McpSettings { MaxClients = max }).Failed, Is.True);
    }

    [TestCase(0)]
    [TestCase(-1)]
    [TestCase(100_001)]
    public void BudgetsPerNetwork_OutOfRange_AreInvalid(int limit)
    {
        foreach (var settings in new[]
                 {
                     new McpSettings { NewClientsPerNetworkPerHour = limit },
                     new McpSettings { OpenRequestsPerNetwork = limit },
                     new McpSettings { FailedAuthPerNetworkPerMinute = limit },
                 })
        {
            Assert.That(Validate("Production", settings).Failed, Is.True);
        }
    }

    [TestCase(0)]
    [TestCase(-3)]
    [TestCase(101)]
    public void TrustedNetworkFactor_OutOfRange_IsInvalid(int factor)
    {
        Assert.That(Validate("Production", new McpSettings { TrustedNetworkFactor = factor }).Failed, Is.True);
    }

    [TestCase("203.0.113.0/24")]
    [TestCase("203.0.113.7/32")]
    [TestCase("2001:db8::/32")]
    public void TrustedNetworks_InCidr_AreValid(string network)
    {
        Assert.That(Validate("Production", new McpSettings { TrustedNetworks = [network] }).Succeeded, Is.True);
    }

    [TestCase("203.0.113.0")]
    [TestCase("203.0.113.0/33")]
    [TestCase("not a network")]
    [TestCase("")]
    [TestCase("203.0.113.0/24, 198.51.100.0/24")]
    public void TrustedNetworks_NotInCidr_AreInvalid(string network)
    {
        Assert.That(Validate("Production", new McpSettings { TrustedNetworks = [network] }).Failed, Is.True, "a bad entry stops the start, not the first request");
    }

    [TestCase("claude.ai")]
    [TestCase("assistant.example.co.uk")]
    [TestCase("a-b.example.com")]
    public void VerifiedClientHosts_AreValid(string host)
    {
        Assert.That(Validate("Production", new McpSettings { VerifiedClientHosts = [host] }).Succeeded, Is.True);
    }

    [TestCase("https://claude.ai")]
    [TestCase("claude.ai/")]
    [TestCase("claude.ai:443")]
    [TestCase("*.claude.ai")]
    [TestCase("Claude.ai")]
    [TestCase("claude")]
    [TestCase("claude.ai.")]
    [TestCase("")]
    [TestCase("-claude.ai")]
    [TestCase("cl aude.ai")]
    public void VerifiedClientHosts_NotAHost_AreInvalid(string host)
    {
        Assert.That(Validate("Production", new McpSettings { VerifiedClientHosts = [host] }).Failed, Is.True, "a host that is not the exact host of a client_id would never match, or match too much");
    }

    [Test]
    public void NoVerifiedHosts_IsValid_NoClientIsVerified()
    {
        Assert.That(Validate("Production", new McpSettings { VerifiedClientHosts = [] }).Succeeded, Is.True);
    }

    // The guards of the write tools (D-120).
    [TestCase(0)]
    [TestCase(-1)]
    [TestCase(101)]
    [TestCase(1001)]
    public void MaxBulkTargets_OutsideItsRange_IsInvalid(int value)
    {
        var result = Validate("Production", new McpSettings { MaxBulkTargets = value });

        Assert.That(result.Failed, Is.True);
        Assert.That(result.FailureMessage, Does.Contain("Mcp:MaxBulkTargets"));
    }

    [TestCase(1)]
    [TestCase(50)]
    [TestCase(100)]
    public void MaxBulkTargets_InsideItsRange_IsValid(int value) =>
        Assert.That(Validate("Production", new McpSettings { MaxBulkTargets = value }).Succeeded, Is.True);

    [TestCase(0)]
    [TestCase(-5)]
    public void EmailEffectsPerUserPerHour_BelowOne_IsInvalid(int value)
    {
        var result = Validate("Production", new McpSettings { EmailEffectsPerUserPerHour = value });

        Assert.That(result.Failed, Is.True);
        Assert.That(result.FailureMessage, Does.Contain("Mcp:EmailEffectsPerUserPerHour"));
    }

    [TestCase("https://tabormat.cz")]
    [TestCase("tabormat.cz/path")]
    [TestCase("*.tabormat.cz")]
    [TestCase("tabormat.cz:443")]
    [TestCase("Tabormat.cz")]
    [TestCase("")]
    public void TrustedLinkHosts_NotAHost_IsInvalid(string host)
    {
        var result = Validate("Production", new McpSettings { TrustedLinkHosts = [host] });

        Assert.That(result.Failed, Is.True);
        Assert.That(result.FailureMessage, Does.Contain("Mcp:TrustedLinkHosts"));
    }

    [Test]
    public void TrustedLinkHosts_AHostOrNone_IsValid()
    {
        Assert.That(Validate("Production", new McpSettings { TrustedLinkHosts = ["tabormat.cz", "tabormat.example.org"] }).Succeeded, Is.True);
        Assert.That(Validate("Production", new McpSettings { TrustedLinkHosts = [] }).Succeeded, Is.True);
        Assert.That(new McpSettings().TrustedLinkHosts, Is.Empty, "the domain of the instance is allowed by itself; no site of anybody else is by default");
    }

    // --- the redirect addresses of the OAuth clients (Mcp:RedirectUris, Mcp:RedirectUriPrefixes) -------------------------------------------------------

    [TestCase("https://client.example/cb")]
    [TestCase("https://client.example/oauth/callback")]
    [TestCase("https://client.example/")]
    [TestCase("https://sub.client.example.org/a/b-c_d~e.f")]
    public void RedirectUris_AnAbsoluteHttpsAddressInItsCanonicalForm_IsValid(string uri)
    {
        Assert.That(Validate("Production", new McpSettings { RedirectUris = [uri] }).Succeeded, Is.True);
    }

    [TestCase("http://client.example/cb", TestName = "Http")]
    [TestCase("https://client.example/cb?x=1", TestName = "Query")]
    [TestCase("https://client.example/cb#x", TestName = "Fragment")]
    [TestCase("https://user@client.example/cb", TestName = "Userinfo")]
    [TestCase("https://client.example/a%2Fb", TestName = "Percent")]
    [TestCase("https://client.example/a/../cb", TestName = "DotSegments")]
    [TestCase("https://client.example/a/./cb", TestName = "SingleDotSegment")]
    [TestCase("https://client.example/a//cb", TestName = "EmptySegment")]
    [TestCase("https://client.example:8443/cb", TestName = "OtherPort")]
    [TestCase("https://client.example:443/cb", TestName = "DefaultPortSpelledOut")]
    [TestCase("https://Client.example/cb", TestName = "UpperCaseHost")]
    [TestCase("https://client.example./cb", TestName = "ClosingDotOfTheHost")]
    [TestCase("https://client.example", TestName = "NoPath")]
    [TestCase("https://client.example/c b", TestName = "Space")]
    [TestCase("https://client.example/a\\b", TestName = "Backslash")]
    [TestCase("https://kl\u00ED\u0161t\u011B.example/cb", TestName = "NotAscii")]
    [TestCase("/cb", TestName = "Relative")]
    [TestCase("", TestName = "Empty")]
    public void RedirectUris_AnythingElse_IsInvalid(string uri)
    {
        var result = Validate("Development", new McpSettings { RedirectUris = [uri] });

        Assert.That(result.Failed, Is.True, "an entry the policy could never match, or one that means another address after a parser, stops the start");
        Assert.That(result.FailureMessage, Does.Contain("Mcp:RedirectUris"));
    }

    [Test]
    public void RedirectUris_TooLong_IsInvalid()
    {
        var uri = "https://client.example/" + new string('a', Tabormat.Application.Security.OAuthRedirectUriPolicy.MaxLength);

        Assert.That(Validate("Production", new McpSettings { RedirectUris = [uri] }).Failed, Is.True);
    }

    [Test]
    public void RedirectUriPrefixes_MustEndWithASlash()
    {
        var withSlash = Validate("Production", new McpSettings { RedirectUriPrefixes = ["https://client.example/connectors/"] });
        var withoutSlash = Validate("Production", new McpSettings { RedirectUriPrefixes = ["https://client.example/connectors"] });

        Assert.That(withSlash.Succeeded, Is.True);
        Assert.That(withoutSlash.Failed, Is.True, "a prefix without the slash would allow https://client.example/connectorsevil");
        Assert.That(withoutSlash.FailureMessage, Does.Contain("Mcp:RedirectUriPrefixes"));
    }

    [TestCase("http://client.example/connectors/", TestName = "PrefixHttp")]
    [TestCase("https://client.example/connectors/?", TestName = "PrefixQuery")]
    [TestCase("https://client.example/../connectors/", TestName = "PrefixDotSegments")]
    public void RedirectUriPrefixes_LikeAnAddress_AreInvalid(string prefix)
    {
        Assert.That(Validate("Production", new McpSettings { RedirectUriPrefixes = [prefix] }).Failed, Is.True);
    }

    [Test]
    public void RedirectLists_Null_AreInvalid()
    {
        Assert.That(Validate("Production", new McpSettings { RedirectUris = null! }).FailureMessage, Does.Contain("Mcp:RedirectUris"));
        Assert.That(Validate("Production", new McpSettings { RedirectUriPrefixes = null! }).FailureMessage, Does.Contain("Mcp:RedirectUriPrefixes"));
    }

    [Test]
    public void RedirectLists_OfMoreThanTwentyEntries_AreInvalid()
    {
        var many = Enumerable.Range(1, McpSettingsValidator.MaxRedirectEntries + 1).Select(i => $"https://client{i}.example/cb").ToArray();
        var twenty = many[..McpSettingsValidator.MaxRedirectEntries];

        Assert.That(Validate("Production", new McpSettings { RedirectUris = many }).Failed, Is.True);
        Assert.That(Validate("Production", new McpSettings { RedirectUriPrefixes = [.. many.Select(uri => uri + "/")] }).Failed, Is.True);
        Assert.That(Validate("Production", new McpSettings { RedirectUris = twenty }).Succeeded, Is.True);
    }

    [Test]
    public void RedirectLists_Empty_AreValid_NothingConnectsButThatIsTheOperatorsChoice()
    {
        Assert.That(Validate("Production", new McpSettings { RedirectUris = [], RedirectUriPrefixes = [], AllowLoopbackRedirects = false }).Succeeded, Is.True);
    }

    [TestCase("https://client.example/cb")]
    [TestCase("https://client.example/")]
    [TestCase("https://sub.client.example.org/a/b-c_d~e.f")]
    [TestCase("https://claude.ai/api/mcp/auth_callback")]
    public void AnAddressTheValidatorAccepts_IsOneThePolicyAllows(string uri)
    {
        // The validator and the policy must agree: an entry that starts the server but is never matched would be a list the operator only thinks he has.
        Assert.That(McpSettingsValidator.IsRedirectAddress(uri), Is.True);
        Assert.That(new Tabormat.Application.Security.OAuthRedirectUriPolicy(new McpSettings { RedirectUris = [uri], RedirectUriPrefixes = [], AllowLoopbackRedirects = false }).IsAllowed(uri), Is.True);
    }

    [Test]
    public void TheDefaultRedirects_AreValid()
    {
        var defaults = new McpSettings();

        Assert.That(defaults.RedirectUris.Concat(defaults.RedirectUriPrefixes), Has.All.Matches<string>(McpSettingsValidator.IsRedirectAddress));
    }

    [Test]
    public void SeveralProblems_AreAllReported()
    {
        var result = Validate("Production", new McpSettings { AllowedOrigins = ["*"], TokenPermitLimit = 0 });

        Assert.That(result.Failures!.Count(), Is.EqualTo(2));
    }
}
