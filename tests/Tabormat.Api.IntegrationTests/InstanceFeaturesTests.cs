using System.Net;
using System.Net.Http.Json;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Tabormat.Api.Demo;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Api.Mcp;
using Tabormat.Application.Demo;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;

namespace Tabormat.Api.IntegrationTests;

// What the instance offers before sign-in (GET api/system/features) and the refusals of the public demo ([DemoBlocked]) on the real pipeline. Three hosts: an
// ordinary instance, one whose operator turned MCP off and the demo. The demo has a database of its own (it holds the sample organization with the demo
// accounts, the shared database of the tests does not), and leaves Instance:AllowMultipleOrganizers off, which a demo never starts with.
public class InstanceFeaturesTests
{
    private TabormatApiFactory _ordinary = null!;
    private TabormatApiFactory _mcpOff = null!;
    private TabormatApiFactory _demo = null!;
    private IsolatedDatabase _demoDatabase = null!;

    [OneTimeSetUp]
    public void SetUp()
    {
        _ordinary = new TabormatApiFactory(configureServices: DemoBlockedProbeController.AddTo);
        _mcpOff = new TabormatApiFactory(new Dictionary<string, string?> { ["Mcp:Enabled"] = "false" });
        _demoDatabase = new IsolatedDatabase("demo_features");
        _demo = new TabormatApiFactory(new Dictionary<string, string?>
        {
            ["ConnectionStrings:tabormatdb"] = _demoDatabase.ConnectionString,
            ["Demo:Enabled"] = "true",
            ["Instance:AllowMultipleOrganizers"] = "false",
        }, configureServices: DemoBlockedProbeController.AddTo);
    }

    [OneTimeTearDown]
    public async Task TearDown()
    {
        _ordinary.Dispose();
        _mcpOff.Dispose();
        _demo.Dispose();
        await _demoDatabase.DisposeAsync();
    }

    private static async Task<InstanceFeaturesResponse> FeaturesAsync(TabormatApiFactory factory)
    {
        var response = await factory.CreateClient().GetAsync("/api/system/features");
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        return (await response.Content.ReadFromJsonAsync<InstanceFeaturesResponse>())!;
    }

    private static Task<McpInstanceSnapshot> SnapshotAsync(TabormatApiFactory factory) =>
        factory.Services.GetRequiredService<McpInstanceState>().GetAsync().AsTask();

    [Test]
    public async Task AnOrdinaryInstance_OffersMcp_AndIsNoDemo()
    {
        var features = await FeaturesAsync(_ordinary);
        var snapshot = await SnapshotAsync(_ordinary);

        Assert.Multiple(() =>
        {
            Assert.That(features.McpAvailable, Is.True);
            Assert.That(features.Passkeys, Is.True, "passkeys need nothing set up");
            Assert.That(features.AiReadsAllData, Is.False, "off until the organizer turns it on");
            Assert.That(features.Demo, Is.Null);
            Assert.That(snapshot.Configured, Is.True);
            Assert.That(snapshot.NotConfiguredReason, Is.Null);
        });
    }

    [Test]
    public async Task McpTurnedOffByTheOperator_IsNotOffered_ForTheReasonOfTheEnvironment()
    {
        var features = await FeaturesAsync(_mcpOff);
        var snapshot = await SnapshotAsync(_mcpOff);

        Assert.Multiple(() =>
        {
            Assert.That(features.McpAvailable, Is.False);
            Assert.That(features.Demo, Is.Null);
            Assert.That(snapshot.Configured, Is.False);
            Assert.That(snapshot.NotConfiguredReason, Is.EqualTo(McpNotConfiguredReasons.Environment));
        });
    }

    // Mcp:Enabled is left at its default (on): a demo keeps MCP off whatever the operator says.
    [Test]
    public async Task TheDemo_PublishesItsAccounts_AndHasMcpAndPasskeysOff()
    {
        var features = await FeaturesAsync(_demo);
        var snapshot = await SnapshotAsync(_demo);

        Assert.Multiple(() =>
        {
            Assert.That(features.McpAvailable, Is.False);
            Assert.That(snapshot.NotConfiguredReason, Is.EqualTo(McpNotConfiguredReasons.Demo));
            Assert.That(features.Passkeys, Is.False, "the demo signs nobody in with a passkey");
            Assert.That(features.Demo, Is.Not.Null);
            Assert.That(
                features.Demo!.Accounts.Select(a => (a.Label, a.Role, a.Email, a.Password)),
                Is.EqualTo(DemoAccounts.Accounts.Select(a => (a.Label, a.Role, a.Email, DemoAccounts.Password))));
        });
    }

    // The refusal comes before the body is read: a body that would not even parse is a 403 on the demo, not the 400 of the model binding.
    [Test]
    public async Task ADemoBlockedEndpoint_OnTheDemo_IsRefusedBeforeItsBodyIsRead()
    {
        using var body = new StringContent("{ not json", Encoding.UTF8, "application/json");

        var response = await _demo.CreateClient().PostAsync(DemoBlockedProbeController.Path, body);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
        Assert.That(await response.ErrorAsync(), Is.EqualTo(DemoBlockedAttribute.DefaultMessage));
    }

    [Test]
    public async Task ADemoBlockedEndpoint_OnTheDemo_SaysItsOwnSentence()
    {
        var response = await _demo.CreateClient().PostAsync($"{DemoBlockedProbeController.Path}/custom", null);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
        Assert.That(await response.ErrorAsync(), Is.EqualTo(DemoBlockedProbeController.CustomMessage));
    }

    [Test]
    public async Task ADemoBlockedEndpoint_OutsideTheDemo_RunsAsUsual()
    {
        var client = _ordinary.CreateClient();

        var valid = await client.PostAsJsonAsync(DemoBlockedProbeController.Path, new DemoBlockedProbeRequest { Value = "x" });
        using var broken = new StringContent("{ not json", Encoding.UTF8, "application/json");
        var invalid = await client.PostAsync(DemoBlockedProbeController.Path, broken);
        var custom = await client.PostAsync($"{DemoBlockedProbeController.Path}/custom", null);

        Assert.Multiple(() =>
        {
            Assert.That(valid.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(invalid.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest), "the model binding runs as on any endpoint");
            Assert.That(custom.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
        });
    }

    // The sweep of the demo (which endpoints must be refused there) reads the attribute from the metadata of the endpoint.
    [Test]
    public void TheAttribute_IsInTheMetadataOfTheEndpoint()
    {
        var probe = _demo.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Where(e => e.RoutePattern.RawText?.StartsWith("api/test/demo-blocked", StringComparison.Ordinal) == true)
            .ToList();
        var version = _demo.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Single(e => e.RoutePattern.RawText == "api/system/version");

        Assert.Multiple(() =>
        {
            Assert.That(probe, Has.Count.EqualTo(2));
            Assert.That(probe.Select(e => e.Metadata.GetMetadata<DemoBlockedAttribute>()), Has.All.Not.Null);
            Assert.That(version.Metadata.GetMetadata<DemoBlockedAttribute>(), Is.Null);
        });
    }
}
