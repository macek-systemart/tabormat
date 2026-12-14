using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Tabormat.Api.IntegrationTests.Authz;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Api.Mcp;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;

namespace Tabormat.Api.IntegrationTests.Mcp;

/// <summary>
/// The main switch of the AI assistant (the page "AI asistent → Nástroje", phase 6): turned off by the owner, every way in for an AI application answers 404 with a Czech sentence before
/// anything is looked up (the MCP server, the OAuth sign-in of AI clients and its metadata, the consent, the signed links), while what the user does with his connections in the application
/// still works; turned on again, the same connections work. The operator's <c>Mcp:Enabled=false</c> turns it off whatever the owner chose. The switch is the instance's, so the class has a
/// database of its own.
/// </summary>
[TestFixture]
public class McpAvailabilityTests
{
    private IsolatedDatabase _database = null!;
    private McpReadWorld _world = null!;

    [OneTimeSetUp]
    public async Task SetUp()
    {
        _database = new IsolatedDatabase("mcp_availability");
        _world = await McpReadWorld.BuildAsync(new Dictionary<string, string?> { [_database.Setting.Key] = _database.Setting.Value });
    }

    [OneTimeTearDown]
    public async Task TearDown()
    {
        _world.Dispose();
        await _database.DisposeAsync();
    }

    /// <summary>Every test starts and ends with the AI assistant on.</summary>
    [TearDown]
    public Task TurnItOnAgain() => SetEnabledAsync(true);

    private HttpClient Organizer => _world.SessionOf(Actor.OrganizerA).Client;

    private async Task<McpSettingsResponse> SetEnabledAsync(bool enabled)
    {
        var response = await Organizer.PutAsJsonAsync("/api/mcp/settings", new UpdateMcpSettingsRequest { Enabled = enabled });
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<McpSettingsResponse>())!;
    }

    private static async Task AssertTurnedOffAsync(HttpResponseMessage response, string what)
    {
        var body = await response.Content.ReadAsStringAsync();
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NotFound), $"{what}: {body}");
        Assert.That(JsonNode.Parse(body)!["error"]!.GetValue<string>(), Is.EqualTo(McpAvailabilityMiddleware.Error), what);
    }

    [Test]
    public async Task TurnedOff_EveryWayInForAnAiApplication_Is404_BeforeAnythingIsLookedUp()
    {
        var token = await _world.AccessAsync(Actor.OrganizerA);
        var settings = await SetEnabledAsync(false);
        var fetchedBefore = _world.Host.Metadata.Requests.Count;
        var anonymous = _world.Host.NoRedirect;

        var mcp = await RawMcp.PostAsync(anonymous, token, RawMcp.Rpc("tools/list"));
        Assert.Multiple(() =>
        {
            Assert.That(settings.Enabled, Is.False);
            Assert.That(settings.Available, Is.False);
            Assert.That(settings.Configured, Is.True, "the operator offers it, the owner turned it off");
            Assert.That(mcp.Status, Is.EqualTo(HttpStatusCode.NotFound), mcp.Body);
            Assert.That(JsonNode.Parse(mcp.Body)!["error"]!.GetValue<string>(), Is.EqualTo(McpAvailabilityMiddleware.Error));
            Assert.That(mcp.Header("WWW-Authenticate"), Is.Null, "no client is sent to sign in again");
        });
        await AssertTurnedOffAsync(await anonymous.GetAsync("/.well-known/oauth-protected-resource/mcp"), "the metadata of the resource");
        await AssertTurnedOffAsync(await anonymous.GetAsync("/.well-known/oauth-protected-resource"), "the metadata of the resource without a path");
        await AssertTurnedOffAsync(await anonymous.GetAsync("/.well-known/oauth-authorization-server"), "the metadata of the authorization server");
        await AssertTurnedOffAsync(await _world.Oauth.RegisterRawAsync(), "the registration of a client");
        await AssertTurnedOffAsync(await anonymous.GetAsync(
            "/oauth/authorize?response_type=code&client_id=https%3A%2F%2Fclient.example%2Fmetadata.json&redirect_uri=http%3A%2F%2F127.0.0.1%3A8123%2Fcb"
            + "&code_challenge=abc&code_challenge_method=S256&scope=tabormat.read"), "the authorization");
        await AssertTurnedOffAsync(await anonymous.PostAsync("/oauth/token", new FormUrlEncodedContent([new("grant_type", "refresh_token"), new("refresh_token", "x")])), "the token");
        await AssertTurnedOffAsync(await anonymous.PostAsync("/oauth/revoke", new FormUrlEncodedContent([new("token", "x")])), "the revocation");
        await AssertTurnedOffAsync(await Organizer.GetAsync("/api/oauth/requests/some-request"), "the consent page");
        await AssertTurnedOffAsync(await anonymous.GetAsync("/api/mcp/links/some-link"), "a signed link of a document");
        Assert.That(_world.Host.Metadata.Requests, Has.Count.EqualTo(fetchedBefore), "no metadata document of a client was fetched");
    }

    [Test]
    public async Task TurnedOff_WhatTheUserDoesWithHisConnections_StillWorks()
    {
        await _world.AccessAsync(Actor.OrganizerA);
        await SetEnabledAsync(false);

        foreach (var path in new[] { "/api/mcp/grants", "/api/mcp/audit", "/api/mcp/proposals", "/api/mcp/settings" })
        {
            var response = await Organizer.GetAsync(path);
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), $"{path}: disconnecting, the audit and throwing a proposal away are always safe");
        }

        var features = await _world.Host.NoRedirect.GetFromJsonAsync<InstanceFeaturesResponse>("/api/system/features");
        Assert.That(features!.McpAvailable, Is.False, "the application knows it before sign-in");
    }

    [Test]
    public async Task TurnedOnAgain_TheSameConnectionWorks_AtOnce()
    {
        var token = await _world.AccessAsync(Actor.OrganizerA);
        await SetEnabledAsync(false);
        Assert.That((await RawMcp.PostAsync(_world.Host.NoRedirect, token, RawMcp.Rpc("tools/list"))).Status, Is.EqualTo(HttpStatusCode.NotFound));

        var settings = await SetEnabledAsync(true);
        var reply = await RawMcp.PostAsync(_world.Host.NoRedirect, token, RawMcp.Rpc("tools/list"));

        Assert.Multiple(() =>
        {
            Assert.That(settings.Available, Is.True);
            Assert.That(reply.Status, Is.EqualTo(HttpStatusCode.OK), "the save forgot the kept state, no waiting for its lifetime");
            Assert.That(reply.Json()!["result"]!["tools"]!.AsArray(), Is.Not.Empty);
        });
        Assert.That((await _world.Host.NoRedirect.GetAsync("/.well-known/oauth-protected-resource/mcp")).StatusCode, Is.EqualTo(HttpStatusCode.OK));
    }

    [Test]
    public async Task TheOperatorsSwitch_TurnsItOff_WhateverTheOwnerChose()
    {
        var organizer = _world.SessionOf(Actor.OrganizerA);
        using var operatorOff = new McpTestHost(new Dictionary<string, string?> { [_database.Setting.Key] = _database.Setting.Value, ["Mcp:Enabled"] = "false" });
        var session = await operatorOff.Factory.LoginAsync(organizer.Email, organizer.Password!);
        var token = await _world.AccessAsync(Actor.OrganizerA);

        var settings = await session.Client.GetFromJsonAsync<McpSettingsResponse>("/api/mcp/settings");
        var mcp = await RawMcp.PostAsync(operatorOff.NoRedirect, token, RawMcp.Rpc("tools/list"));

        Assert.Multiple(() =>
        {
            Assert.That(settings!.Configured, Is.False);
            Assert.That(settings.NotConfiguredReason, Is.EqualTo(McpNotConfiguredReasons.Environment));
            Assert.That(settings.Enabled, Is.True, "the choice of the owner is kept for when the operator turns it on");
            Assert.That(settings.Available, Is.False);
            Assert.That(mcp.Status, Is.EqualTo(HttpStatusCode.NotFound));
        });
        await AssertTurnedOffAsync(await operatorOff.NoRedirect.GetAsync("/.well-known/oauth-protected-resource"), "the metadata of the resource");
    }
}
