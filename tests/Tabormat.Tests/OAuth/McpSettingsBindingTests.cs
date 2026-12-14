using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Tabormat.Application.Security;
using Tabormat.Application.Settings;
using Tabormat.Infrastructure.OAuth;
using Tabormat.Tests.TestDoubles;

namespace Tabormat.Tests.OAuth;

/// <summary>
/// How the section <c>Mcp</c> reaches the options (D-108): an environment variable <c>Mcp__AllowedOrigins__0</c> must give the server exactly the origins that were
/// named, not the two defaults with the new one appended (the default behavior of the configuration binder for an array that already has values).
/// </summary>
[TestFixture]
public class McpSettingsBindingTests
{
    private static ServiceProvider Provider(params (string Key, string Value)[] values)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(values.ToDictionary(v => v.Key, v => (string?)v.Value)).Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddOAuthServer(configuration);
        return services.BuildServiceProvider();
    }

    private static McpSettings Bound(params (string Key, string Value)[] values)
    {
        using var provider = Provider(values);
        return provider.GetRequiredService<IOptions<McpSettings>>().Value;
    }

    [Test]
    public void WithoutConfiguration_TheDefaultsOfProductionApply()
    {
        var settings = Bound();

        Assert.That(settings.AllowedOrigins, Is.EqualTo(new[] { "https://claude.ai", "https://chatgpt.com" }));
        Assert.That(settings.WritePermitLimit, Is.EqualTo(30));
        Assert.That(settings.LinkPermitLimit, Is.EqualTo(30), "the anonymous address of the document links has a limit of its own (D-113)");
        Assert.That(settings.LinkMaxOpens, Is.EqualTo(5), "a link opens a few times, not without limit (D-114)");
    }

    [Test]
    public void TheLimitOfTheDocumentLinks_IsReadFromTheSectionMcp()
    {
        Assert.That(Bound(("Mcp:LinkPermitLimit", "7")).LinkPermitLimit, Is.EqualTo(7));
        Assert.That(Bound(("Mcp:LinkMaxOpens", "2")).LinkMaxOpens, Is.EqualTo(2));
    }

    [Test]
    public void ANamedList_ReplacesTheDefaultsAsAWhole()
    {
        var settings = Bound(("Mcp:AllowedOrigins:0", "https://assistant.example.com"));

        Assert.That(settings.AllowedOrigins, Is.EqualTo(new[] { "https://assistant.example.com" }), "the defaults are not kept next to it");
    }

    [Test]
    public void SeveralNamedOrigins_AreAllKept_InOrder()
    {
        var settings = Bound(("Mcp:AllowedOrigins:0", "https://one.example.com"), ("Mcp:AllowedOrigins:1", "https://two.example.com"));

        Assert.That(settings.AllowedOrigins, Is.EqualTo(new[] { "https://one.example.com", "https://two.example.com" }));
    }

    [Test]
    public void TheVerifiedHostsAndTheTrustedNetworks_DefaultToTheVendorsAndToNobody()
    {
        var settings = Bound();

        Assert.That(settings.VerifiedClientHosts, Is.EqualTo(new[] { "claude.ai", "chatgpt.com" }));
        Assert.That(settings.TrustedNetworks, Is.Empty);
        Assert.That(settings.TrustedNetworkFactor, Is.EqualTo(10));
        Assert.That(settings.NewClientsPerNetworkPerHour, Is.EqualTo(60));
        Assert.That(settings.OpenRequestsPerNetwork, Is.EqualTo(100));
        Assert.That(settings.FailedAuthPerNetworkPerMinute, Is.EqualTo(60));
    }

    [Test]
    public void ANamedListOfVerifiedHosts_ReplacesTheDefaultsAsAWhole()
    {
        var settings = Bound(("Mcp:VerifiedClientHosts:0", "assistant.example.com"));

        Assert.That(settings.VerifiedClientHosts, Is.EqualTo(new[] { "assistant.example.com" }), "claude.ai and chatgpt.com are not kept next to it");
    }

    [Test]
    public void TheTrustedNetworks_AreReadAsNamed()
    {
        var settings = Bound(("Mcp:TrustedNetworks:0", "203.0.113.0/24"), ("Mcp:TrustedNetworks:1", "2001:db8::/32"), ("Mcp:TrustedNetworkFactor", "4"));

        Assert.That(settings.TrustedNetworks, Is.EqualTo(new[] { "203.0.113.0/24", "2001:db8::/32" }));
        Assert.That(settings.TrustedNetworkFactor, Is.EqualTo(4));
    }

    [Test]
    public void TheGuardsOfTheWriteTools_HaveSafeDefaults_AndAreReadFromTheSectionMcp()
    {
        var defaults = Bound();
        var named = Bound(("Mcp:MaxBulkTargets", "25"), ("Mcp:EmailEffectsPerUserPerHour", "40"));

        Assert.That((defaults.MaxBulkTargets, defaults.EmailEffectsPerUserPerHour), Is.EqualTo((100, 200)));
        Assert.That((named.MaxBulkTargets, named.EmailEffectsPerUserPerHour), Is.EqualTo((25, 40)));
    }

    [Test]
    public void ALimitFromTheConfiguration_IsRead()
    {
        var settings = Bound(("Mcp:ReadPermitLimit", "7"), ("Mcp:MaxClients", "50"));

        Assert.That(settings.ReadPermitLimit, Is.EqualTo(7));
        Assert.That(settings.MaxClients, Is.EqualTo(50));
    }

    // --- the redirect addresses of the OAuth clients -------------------------------------------------------------------------------------------------

    [Test]
    public void WithoutConfiguration_TheRedirectsAreTheCallbacksOfTheVendorsAndLoopback()
    {
        var settings = Bound();

        Assert.That(settings.RedirectUris, Is.EqualTo(new[] { "https://claude.ai/api/mcp/auth_callback", "https://chatgpt.com/connector_platform_oauth_redirect" }));
        Assert.That(settings.RedirectUriPrefixes, Is.EqualTo(new[] { "https://chatgpt.com/connector/oauth/" }));
        Assert.That(settings.AllowLoopbackRedirects, Is.True);
        Assert.That(settings.TrustedLinkHosts, Is.Empty);
    }

    [Test]
    public void ANamedListOfRedirects_ReplacesTheDefaultsAsAWhole()
    {
        var settings = Bound(("Mcp:RedirectUris:0", "https://client.example/cb"), ("Mcp:RedirectUriPrefixes:0", "https://client.example/connectors/"));

        Assert.That(settings.RedirectUris, Is.EqualTo(new[] { "https://client.example/cb" }), "the callbacks of Claude and ChatGPT are not kept next to it");
        Assert.That(settings.RedirectUriPrefixes, Is.EqualTo(new[] { "https://client.example/connectors/" }));
    }

    [Test]
    public void AnEmptyValue_IsTheEmptyList_SoTheOperatorCanTakeTheDefaultsAway()
    {
        // Mcp__RedirectUriPrefixes= (an environment variable with no value): only Claude stays, the connector callbacks of ChatGPT are gone.
        var settings = Bound(("Mcp:RedirectUris:0", "https://claude.ai/api/mcp/auth_callback"), ("Mcp:RedirectUriPrefixes", ""), ("Mcp:AllowLoopbackRedirects", "false"));

        Assert.That(settings.RedirectUris, Is.EqualTo(new[] { "https://claude.ai/api/mcp/auth_callback" }));
        Assert.That(settings.RedirectUriPrefixes, Is.Empty);
        Assert.That(settings.AllowLoopbackRedirects, Is.False);
        Assert.That(Bound(("Mcp:RedirectUris", "")).RedirectUris, Is.Empty);
    }

    [Test]
    public void TheRedirectPolicy_IsTheOneOfTheConfiguration()
    {
        using var provider = Provider(("Mcp:RedirectUris:0", "https://client.example/cb"), ("Mcp:AllowLoopbackRedirects", "false"));
        var policy = provider.GetRequiredService<OAuthRedirectUriPolicy>();

        Assert.That(policy.IsAllowed("https://client.example/cb"), Is.True);
        Assert.That(policy.IsAllowed("https://claude.ai/api/mcp/auth_callback"), Is.False);
        Assert.That(policy.IsAllowed("http://127.0.0.1:8123/cb"), Is.False);
        Assert.That(policy.IsAllowed("https://chatgpt.com/connector/oauth/abc"), Is.True, "the prefixes were not named, so their default stays");
    }

    [Test]
    public void ARedirectListTheValidatorRefuses_StopsTheOptions()
    {
        using var provider = Provider(("Mcp:RedirectUris:0", "http://client.example/cb"));

        var failure = Assert.Throws<OptionsValidationException>(() => _ = provider.GetRequiredService<IOptions<McpSettings>>().Value);

        Assert.That(failure!.Message, Does.Contain("Mcp:RedirectUris"));
    }

    [Test]
    public void NoRedirectAllowed_TheStartLogsAWarning()
    {
        using var provider = Provider(("Mcp:RedirectUris", ""), ("Mcp:RedirectUriPrefixes", ""), ("Mcp:AllowLoopbackRedirects", "false"));
        var logger = new RecordingLogger<McpRedirectStartupWarning>();

        new McpRedirectStartupWarning(provider.GetRequiredService<IOptions<McpSettings>>(), logger).StartAsync(CancellationToken.None).GetAwaiter().GetResult();

        Assert.That(logger.At(LogLevel.Warning).Select(e => e.Message), Has.One.Contain("no AI application can connect"));
    }

    [TestCase("Mcp:AllowLoopbackRedirects", "true", TestName = "NoRedirectWarning_LoopbackStillAllowed")]
    [TestCase("Mcp:Enabled", "false", TestName = "NoRedirectWarning_McpOff")]
    public void SomethingCanConnectOrMcpIsOff_TheStartLogsNoWarning(string key, string value)
    {
        var values = new List<(string, string)> { ("Mcp:RedirectUris", ""), ("Mcp:RedirectUriPrefixes", ""), ("Mcp:AllowLoopbackRedirects", "false") };
        values.RemoveAll(v => v.Item1 == key);
        values.Add((key, value));
        using var provider = Provider([.. values]);
        var logger = new RecordingLogger<McpRedirectStartupWarning>();

        new McpRedirectStartupWarning(provider.GetRequiredService<IOptions<McpSettings>>(), logger).StartAsync(CancellationToken.None).GetAwaiter().GetResult();

        Assert.That(logger.Entries, Is.Empty);
    }

    [Test]
    public void TheWarningIsARegisteredHostedService()
    {
        using var provider = Provider();

        Assert.That(provider.GetServices<IHostedService>().Select(s => s.GetType()), Does.Contain(typeof(McpRedirectStartupWarning)));
    }
}
