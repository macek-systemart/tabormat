using Tabormat.Application.Security;
using Tabormat.Application.Settings;

namespace Tabormat.Tests.OAuth;

/// <summary>
/// The allowlist of redirect addresses (D-108). The comparison is on plain strings, so the cases of the second half are the ways to slip another
/// address past a list that normalizes (backslash, userinfo, encoded dots, an extra port, a look-alike host, a subdomain, a different scheme). Most cases are the
/// defaults of the configuration (<see cref="OAuthRedirectUriPolicy.Default"/>), which must not change; the last part is a list the operator configured.
/// </summary>
[TestFixture]
public class OAuthRedirectUriPolicyTests
{
    private const string ClaudeCallback = "https://claude.ai/api/mcp/auth_callback";
    private const string ChatGptCallback = "https://chatgpt.com/connector_platform_oauth_redirect";
    private const string OwnCallback = "https://client.example/oauth/cb";
    private const string OwnPrefix = "https://client.example/connectors/";

    private static readonly OAuthRedirectUriPolicy Default = OAuthRedirectUriPolicy.Default;

    private static OAuthRedirectUriPolicy Configured(string[]? exact = null, string[]? prefixes = null, bool loopback = true) => new(new McpSettings
    {
        RedirectUris = exact ?? [],
        RedirectUriPrefixes = prefixes ?? [],
        AllowLoopbackRedirects = loopback,
    });

    [TestCase("https://claude.ai/api/mcp/auth_callback")]
    [TestCase("https://chatgpt.com/connector_platform_oauth_redirect")]
    [TestCase("https://chatgpt.com/connector/oauth/abc123")]
    [TestCase("https://chatgpt.com/connector/oauth/a1B2_c3-d4~e5.f6")]
    [TestCase("http://localhost/callback")]
    [TestCase("http://localhost:33418/callback")]
    [TestCase("http://127.0.0.1:8080/oauth/callback")]
    [TestCase("http://127.0.0.1:65535/")]
    [TestCase("http://[::1]:3000/cb")]
    [TestCase("http://localhost")]
    [TestCase("http://localhost:9000")]
    public void IsAllowed_AllowedAddress_IsTrue(string uri)
    {
        Assert.That(Default.IsAllowed(uri), Is.True);
    }

    [TestCase("https://claude.ai/api/mcp/auth_callback/", TestName = "ClaudeTrailingSlash")]
    [TestCase("https://claude.ai/api/mcp/auth_callbackx", TestName = "ClaudeSuffix")]
    [TestCase("https://claude.ai/api/mcp/auth_callback?x=1", TestName = "ClaudeQuery")]
    [TestCase("https://claude.ai/api/mcp/auth_callback#frag", TestName = "ClaudeFragment")]
    [TestCase("http://claude.ai/api/mcp/auth_callback", TestName = "ClaudeHttp")]
    [TestCase("https://CLAUDE.ai/api/mcp/auth_callback", TestName = "ClaudeUpperCaseHost")]
    [TestCase("https://claude.ai:443/api/mcp/auth_callback", TestName = "ClaudeDefaultPortSpelledOut")]
    [TestCase("https://claude.ai:8443/api/mcp/auth_callback", TestName = "ClaudeOtherPort")]
    [TestCase("https://claude.ai.evil.com/api/mcp/auth_callback", TestName = "ClaudeLookAlikeHost")]
    [TestCase("https://evil.com/claude.ai/api/mcp/auth_callback", TestName = "ClaudeInThePath")]
    [TestCase("https://evilclaude.ai/api/mcp/auth_callback", TestName = "ClaudePrefixedHost")]
    [TestCase("https://www.claude.ai/api/mcp/auth_callback", TestName = "ClaudeSubdomain")]
    [TestCase("https://claude.ai@evil.com/api/mcp/auth_callback", TestName = "ClaudeUserinfoToOtherHost")]
    [TestCase("https://evil.com@claude.ai/api/mcp/auth_callback", TestName = "ClaudeUserinfo")]
    [TestCase("https://claude.ai\\@evil.com/api/mcp/auth_callback", TestName = "ClaudeBackslashHost")]
    [TestCase("https://claude.ai/api/mcp/../mcp/auth_callback", TestName = "ClaudeDotSegment")]
    [TestCase("https://claude.ai/api/mcp/%2e%2e/mcp/auth_callback", TestName = "ClaudeEncodedDots")]
    [TestCase("https://claude.ai/api/mcp/auth%5fcallback", TestName = "ClaudePercentEncoded")]
    [TestCase("https://claude.ai/api/mcp//auth_callback", TestName = "ClaudeEmptySegment")]
    [TestCase("https://claude.ai/api/mcp/auth_callback ", TestName = "ClaudeTrailingSpace")]
    [TestCase(" https://claude.ai/api/mcp/auth_callback", TestName = "ClaudeLeadingSpace")]
    [TestCase("https://claude.ai/api/mcp/auth_callback\n", TestName = "ClaudeTrailingNewline")]
    [TestCase("https://claude.ai/api/mcp/auth_callback\t", TestName = "ClaudeTrailingTab")]
    [TestCase("https://chatgpt.com/connector/oauth/", TestName = "ChatGptEmptyId")]
    [TestCase("https://chatgpt.com/connector/oauth/..", TestName = "ChatGptDotDotId")]
    [TestCase("https://chatgpt.com/connector/oauth/.", TestName = "ChatGptDotId")]
    [TestCase("https://chatgpt.com/connector/oauth/a/b", TestName = "ChatGptTwoSegments")]
    [TestCase("https://chatgpt.com/connector/oauth/a/../../x", TestName = "ChatGptDotSegmentsInId")]
    [TestCase("https://chatgpt.com/connector/oauth/a%2fb", TestName = "ChatGptEncodedSlash")]
    [TestCase("https://chatgpt.com/connector/oauth/a?x=1", TestName = "ChatGptQuery")]
    [TestCase("https://chatgpt.com/connector/oauth/a#f", TestName = "ChatGptFragment")]
    [TestCase("https://chatgpt.com/connector/oauth/a b", TestName = "ChatGptSpaceInId")]
    [TestCase("https://chatgpt.com.evil.com/connector/oauth/a", TestName = "ChatGptLookAlikeHost")]
    [TestCase("https://chatgpt.com/connector/oauth/a\\..\\b", TestName = "ChatGptBackslash")]
    [TestCase("https://www.chatgpt.com/connector/oauth/a", TestName = "ChatGptSubdomain")]
    public void IsAllowed_BypassAttempt_IsFalse(string uri)
    {
        Assert.That(Default.IsAllowed(uri), Is.False);
    }

    [TestCase("http://localhost.evil.com/cb", TestName = "LoopbackLookAlikeHost")]
    [TestCase("http://localhostevil/cb", TestName = "LoopbackPrefixedHost")]
    [TestCase("http://localhost@evil.com/cb", TestName = "LoopbackUserinfoToOtherHost")]
    [TestCase("http://evil.com@localhost/cb", TestName = "LoopbackUserinfo")]
    [TestCase("http://localhost:80@evil.com/cb", TestName = "LoopbackPortUserinfo")]
    [TestCase("http://localhost:abc/cb", TestName = "LoopbackNonNumericPort")]
    [TestCase("http://localhost:0/cb", TestName = "LoopbackPortZero")]
    [TestCase("http://localhost:65536/cb", TestName = "LoopbackPortTooBig")]
    [TestCase("http://localhost:99999/cb", TestName = "LoopbackPortFiveDigitsTooBig")]
    [TestCase("http://localhost:080/cb", TestName = "LoopbackLeadingZeroPort")]
    [TestCase("http://localhost:/cb", TestName = "LoopbackEmptyPort")]
    [TestCase("https://localhost/cb", TestName = "LoopbackHttps")]
    [TestCase("http://127.0.0.2/cb", TestName = "OtherLoopbackAddress")]
    [TestCase("http://127.1/cb", TestName = "ShortLoopbackNotation")]
    [TestCase("http://2130706433/cb", TestName = "DecimalLoopback")]
    [TestCase("http://0x7f.0.0.1/cb", TestName = "HexLoopback")]
    [TestCase("http://0.0.0.0/cb", TestName = "Unspecified")]
    [TestCase("http://[::ffff:127.0.0.1]/cb", TestName = "MappedLoopback")]
    [TestCase("http://[::1]evil/cb", TestName = "Ipv6Suffix")]
    [TestCase("http://localhost/../cb", TestName = "LoopbackDotSegment")]
    [TestCase("http://localhost/a/./b", TestName = "LoopbackSingleDotSegment")]
    [TestCase("http://localhost//cb", TestName = "LoopbackEmptySegment")]
    [TestCase("http://localhost/a//b", TestName = "LoopbackEmptyMiddleSegment")]
    [TestCase("http://localhost/cb?code=1", TestName = "LoopbackQuery")]
    [TestCase("http://localhost/cb#x", TestName = "LoopbackFragment")]
    [TestCase("http://localhost/c b", TestName = "LoopbackSpace")]
    [TestCase("http://localhost/%2e%2e/cb", TestName = "LoopbackEncodedDots")]
    [TestCase("http://localhost/cb\\x", TestName = "LoopbackBackslash")]
    public void IsAllowed_LoopbackBypassAttempt_IsFalse(string uri)
    {
        Assert.That(Default.IsAllowed(uri), Is.False);
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase(" ")]
    [TestCase("claude")]
    [TestCase("/api/mcp/auth_callback")]
    [TestCase("//claude.ai/api/mcp/auth_callback")]
    [TestCase("javascript:alert(1)")]
    [TestCase("data:text/html,<script>alert(1)</script>")]
    [TestCase("file:///etc/passwd")]
    [TestCase("ftp://claude.ai/api/mcp/auth_callback")]
    [TestCase("custom-scheme://callback")]
    [TestCase("https://example.com/callback")]
    [TestCase("https://app.tabormat.cz/callback")]
    public void IsAllowed_OtherValues_IsFalse(string? uri)
    {
        Assert.That(Default.IsAllowed(uri), Is.False);
    }

    [Test]
    public void IsAllowed_TooLong_IsFalse()
    {
        var uri = "http://localhost/" + new string('a', OAuthRedirectUriPolicy.MaxLength);

        Assert.That(Default.IsAllowed(uri), Is.False);
    }

    [Test]
    public void IsAllowed_NonAsciiLookAlikeOfTheHost_IsFalse()
    {
        // Cyrillic a (U+0430) in place of the Latin one.
        Assert.That(Default.IsAllowed("https://cl\u0430ude.ai/api/mcp/auth_callback"), Is.False);
        Assert.That(Default.IsAllowed("https://claude.ai/api/mcp/auth_callback\u200b"), Is.False);
    }

    [TestCase("https://claude.ai/api/mcp/auth_callback", "claude.ai")]
    [TestCase("https://chatgpt.com/connector/oauth/abc", "chatgpt.com")]
    [TestCase("http://localhost:33418/callback", "localhost")]
    [TestCase("http://127.0.0.1:8080/cb", "127.0.0.1")]
    public void HostOf_ReturnsTheHostShownOnTheConsentScreen(string uri, string host)
    {
        Assert.That(OAuthRedirectUriPolicy.HostOf(uri), Is.EqualTo(host));
    }

    [Test]
    public void HostOf_Unreadable_IsEmpty()
    {
        Assert.That(OAuthRedirectUriPolicy.HostOf("not an address"), Is.Empty);
    }

    // --- the callback of a vendor's own servers (D-118) -----------------------------------------------------------------------

    [TestCase("https://claude.ai/api/mcp/auth_callback", OAuthVendor.Claude)]
    [TestCase("https://chatgpt.com/connector_platform_oauth_redirect", OAuthVendor.ChatGpt)]
    [TestCase("https://chatgpt.com/connector/oauth/abc123", OAuthVendor.ChatGpt)]
    public void VendorOfCallback_TheCallbackOfAVendor_IsThatVendor(string uri, OAuthVendor vendor)
    {
        Assert.That(Default.VendorOfCallback(uri), Is.EqualTo(vendor));
        Assert.That(Default.IsLoopback(uri), Is.False);
    }

    [TestCase("http://127.0.0.1:8123/cb", TestName = "Ipv4Loopback")]
    [TestCase("http://localhost:33418/callback", TestName = "Localhost")]
    [TestCase("http://[::1]:3000/cb", TestName = "Ipv6Loopback")]
    [TestCase("http://localhost", TestName = "LoopbackWithoutPort")]
    [TestCase("https://claude.ai.evil.com/api/mcp/auth_callback", TestName = "LookAlikeHost")]
    [TestCase("https://claude.ai/api/mcp/auth_callback?x=1", TestName = "NotOnTheAllowlist")]
    [TestCase("https://example.com/callback", TestName = "AnyOtherHost")]
    [TestCase(null, TestName = "NoAddress")]
    [TestCase("", TestName = "EmptyAddress")]
    public void VendorOfCallback_AnythingElse_IsNobody(string? uri)
    {
        Assert.That(Default.VendorOfCallback(uri), Is.Null);
    }

    [TestCase("http://127.0.0.1:8123/cb")]
    [TestCase("http://localhost:33418/callback")]
    [TestCase("http://[::1]:3000/cb")]
    [TestCase("http://localhost")]
    public void IsLoopback_AnAddressOfThisMachine_IsTrue(string uri)
    {
        Assert.That(Default.IsLoopback(uri), Is.True);
    }

    [TestCase("https://claude.ai/api/mcp/auth_callback")]
    [TestCase("http://127.0.0.1:8123/cb?x=1", TestName = "NotOnTheAllowlist")]
    [TestCase("http://127.0.0.1.evil.com/cb")]
    [TestCase(null)]
    public void IsLoopback_AnythingElse_IsFalse(string? uri)
    {
        Assert.That(Default.IsLoopback(uri), Is.False);
    }

    // --- the address of a request against the registered one (RFC 8252 section 7.3) -------------------------------------------

    [TestCase("https://claude.ai/api/mcp/auth_callback", "https://claude.ai/api/mcp/auth_callback")]
    [TestCase("http://127.0.0.1:8123/cb", "http://127.0.0.1:8123/cb", TestName = "LoopbackSamePort")]
    [TestCase("http://127.0.0.1/cb", "http://127.0.0.1:54321/cb", TestName = "LoopbackAnyPortWhenRegisteredWithoutOne")]
    [TestCase("http://127.0.0.1:8123/cb", "http://127.0.0.1:54321/cb", TestName = "LoopbackAnotherPortThanRegistered")]
    [TestCase("http://127.0.0.1:8123/cb", "http://127.0.0.1/cb", TestName = "LoopbackNoPortWhenRegisteredWithOne")]
    [TestCase("http://localhost:1/cb", "http://localhost:65535/cb", TestName = "LocalhostAnyPort")]
    [TestCase("http://[::1]:3000/cb", "http://[::1]:3001/cb", TestName = "Ipv6LoopbackAnyPort")]
    [TestCase("http://localhost", "http://localhost:4000", TestName = "LoopbackNoPath")]
    public void Matches_TheSameAddressOrALoopbackAddressWithAnotherPort_IsTrue(string registered, string requested)
    {
        Assert.That(Default.Matches(registered, requested), Is.True);
    }

    [TestCase("http://127.0.0.1:8123/cb", "http://127.0.0.1:8123/other", TestName = "LoopbackAnotherPath")]
    [TestCase("http://127.0.0.1:8123/cb", "http://127.0.0.1:8123/cb/", TestName = "LoopbackTrailingSlash")]
    [TestCase("http://127.0.0.1:8123", "http://127.0.0.1:8123/cb", TestName = "LoopbackPathWhereNoneWasRegistered")]
    [TestCase("http://localhost:8123/cb", "http://127.0.0.1:8123/cb", TestName = "LocalhostIsNotTheLoopbackAddress")]
    [TestCase("http://127.0.0.1:8123/cb", "http://[::1]:8123/cb", TestName = "Ipv4IsNotIpv6")]
    [TestCase("http://127.0.0.1:8123/cb", "http://127.0.0.1:0/cb", TestName = "PortZeroIsNotAllowed")]
    [TestCase("http://127.0.0.1:8123/cb", "http://127.0.0.1:70000/cb", TestName = "PortOutOfRange")]
    [TestCase("http://127.0.0.1:8123/cb", "http://127.0.0.1:8123@evil.com/cb", TestName = "UserinfoLookingLikeAPort")]
    [TestCase("http://127.0.0.1:8123/cb", "https://127.0.0.1:8123/cb", TestName = "SchemeChanged")]
    [TestCase("https://claude.ai/api/mcp/auth_callback", "https://claude.ai:8443/api/mcp/auth_callback", TestName = "HostedAddressesAreNotRelaxed")]
    [TestCase("https://chatgpt.com/connector/oauth/abc", "https://chatgpt.com/connector/oauth/abd", TestName = "AnotherConnectorCallback")]
    [TestCase("https://claude.ai/api/mcp/auth_callback", "http://127.0.0.1:8123/cb", TestName = "HostedToLoopback")]
    [TestCase("http://127.0.0.1:8123/cb", "https://claude.ai/api/mcp/auth_callback", TestName = "LoopbackToHosted")]
    [TestCase("http://127.0.0.1:8123/cb", "http://127.0.0.1:8123/cb?x=1", TestName = "Query")]
    public void Matches_AnythingElse_IsFalse(string registered, string requested)
    {
        Assert.That(Default.Matches(registered, requested), Is.False);
    }

    [Test]
    public void Matches_AnAddressOffTheAllowlist_IsFalse_EvenWhenItIsTheRegisteredOne()
    {
        Assert.That(Default.Matches("https://example.com/cb", "https://example.com/cb"), Is.False,
            "a registration made before the list shrank must not outlive it");
    }

    // --- a list the operator configured (Mcp:RedirectUris, Mcp:RedirectUriPrefixes, Mcp:AllowLoopbackRedirects) ---------------------------------------

    [Test]
    public void TheDefaults_AreTheCallbacksOfClaudeAndChatGpt_AndLoopback()
    {
        var settings = new McpSettings();

        Assert.That(settings.RedirectUris, Is.EqualTo(new[] { ClaudeCallback, ChatGptCallback }));
        Assert.That(settings.RedirectUriPrefixes, Is.EqualTo(new[] { "https://chatgpt.com/connector/oauth/" }));
        Assert.That(settings.AllowLoopbackRedirects, Is.True);
    }

    [Test]
    public void AConfiguredAddress_IsAllowed_AndOnlyAsItIsWritten()
    {
        var policy = Configured([OwnCallback]);

        Assert.That(policy.IsAllowed(OwnCallback), Is.True);
        Assert.That(policy.Matches(OwnCallback, OwnCallback), Is.True);
    }

    [TestCase(OwnCallback + "/", TestName = "TrailingSlash")]
    [TestCase("https://CLIENT.example/oauth/cb", TestName = "UpperCaseHost")]
    [TestCase("https://client.example/oauth%2Fcb", TestName = "EncodedSlash")]
    [TestCase("https://client.example/oauth/cb?x=1", TestName = "Query")]
    [TestCase("https://client.example/oauth/cb#x", TestName = "Fragment")]
    [TestCase("https://client.example:443/oauth/cb", TestName = "DefaultPortSpelledOut")]
    [TestCase("https://client.example/oauth/./cb", TestName = "DotSegment")]
    [TestCase("http://client.example/oauth/cb", TestName = "Http")]
    [TestCase("https://evil.client.example/oauth/cb", TestName = "Subdomain")]
    public void ADerivativeOfAConfiguredAddress_IsRefused(string uri)
    {
        Assert.That(Configured([OwnCallback]).IsAllowed(uri), Is.False);
    }

    [Test]
    public void AConfiguredList_ReplacesTheCallbacksOfTheVendors()
    {
        var policy = Configured([OwnCallback]);

        Assert.That(policy.IsAllowed(ClaudeCallback), Is.False, "a list the operator named is the whole list");
        Assert.That(policy.IsAllowed("https://chatgpt.com/connector/oauth/abc"), Is.False);
    }

    [TestCase("https://client.example/connectors/abc123", true)]
    [TestCase("https://client.example/connectors/a1B2_c3-d4~e5.f6", true)]
    [TestCase("https://client.example/connectors/", false, TestName = "AConfiguredPrefix_EmptySegment")]
    [TestCase("https://client.example/connectors/a/b", false, TestName = "AConfiguredPrefix_TwoSegments")]
    [TestCase("https://client.example/connectors/..", false, TestName = "AConfiguredPrefix_DotDot")]
    [TestCase("https://client.example/connectors/.", false, TestName = "AConfiguredPrefix_Dot")]
    [TestCase("https://client.example/connectors/../x", false, TestName = "AConfiguredPrefix_DotSegmentsInTheSegment")]
    [TestCase("https://client.example/connectors/a%2fb", false, TestName = "AConfiguredPrefix_EncodedSlash")]
    [TestCase("https://client.example/connectorsx/a", false, TestName = "AConfiguredPrefix_ALongerPrefix")]
    public void AConfiguredPrefix_AllowsExactlyOneSegmentAfterIt(string uri, bool allowed)
    {
        Assert.That(Configured(prefixes: [OwnPrefix]).IsAllowed(uri), Is.EqualTo(allowed));
    }

    [TestCase("http://127.0.0.1:8123/cb")]
    [TestCase("http://localhost:33418/callback")]
    [TestCase("http://[::1]:3000/cb")]
    [TestCase("http://localhost")]
    public void LoopbackTurnedOff_RefusesEveryLoopbackAddress(string uri)
    {
        var policy = Configured([OwnCallback], loopback: false);

        Assert.That(policy.IsAllowed(uri), Is.False);
        Assert.That(policy.IsLoopback(uri), Is.False);
        Assert.That(policy.Matches(uri, uri), Is.False, "a client registered with a loopback address before it was turned off cannot use it");
    }

    [Test]
    public void NothingConfigured_AllowsNothing()
    {
        var policy = Configured(loopback: false);

        foreach (var uri in new[] { ClaudeCallback, ChatGptCallback, "https://chatgpt.com/connector/oauth/abc", "http://127.0.0.1:8123/cb", OwnCallback })
        {
            Assert.That(policy.IsAllowed(uri), Is.False, uri);
        }
    }

    [Test]
    public void AConfiguredAddress_NeverVouchesForAVendor()
    {
        var policy = Configured([OwnCallback, "https://claude.ai/other_callback"], ["https://chatgpt.com/other/"]);

        Assert.That(policy.VendorOfCallback(OwnCallback), Is.Null);
        Assert.That(policy.VendorOfCallback("https://claude.ai/other_callback"), Is.Null, "an address on the host of a vendor is not the callback of its servers");
        Assert.That(policy.VendorOfCallback("https://chatgpt.com/other/abc"), Is.Null);
    }

    [Test]
    public void TheCallbackOfAVendor_VouchesForItOnlyWhileItIsAllowed()
    {
        var withoutClaude = Configured([ChatGptCallback], ["https://chatgpt.com/connector/oauth/"]);

        Assert.That(withoutClaude.VendorOfCallback(ClaudeCallback), Is.Null, "a callback the operator took away vouches for nobody");
        Assert.That(withoutClaude.VendorOfCallback(ChatGptCallback), Is.EqualTo(OAuthVendor.ChatGpt));
        Assert.That(withoutClaude.VendorOfCallback("https://chatgpt.com/connector/oauth/abc"), Is.EqualTo(OAuthVendor.ChatGpt));
        Assert.That(Configured([ClaudeCallback]).VendorOfCallback(ClaudeCallback), Is.EqualTo(OAuthVendor.Claude));
    }

    [Test]
    public void AnAddressUnderTheConnectorPrefixOfChatGpt_ThatIsNotOneSegment_VouchesForNobody()
    {
        // Allowed as an exact address the operator named, but not the shape of a connector callback of ChatGPT.
        var policy = Configured(["https://chatgpt.com/connector/oauth/a/b"]);

        Assert.That(policy.IsAllowed("https://chatgpt.com/connector/oauth/a/b"), Is.True);
        Assert.That(policy.VendorOfCallback("https://chatgpt.com/connector/oauth/a/b"), Is.Null);
    }
}
