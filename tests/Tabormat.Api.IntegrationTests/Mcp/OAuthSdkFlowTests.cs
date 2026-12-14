using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using ModelContextProtocol.Authentication;
using ModelContextProtocol.Client;
using Tabormat.Api.IntegrationTests.Infrastructure;

namespace Tabormat.Api.IntegrationTests.Mcp;

/// <summary>
/// The whole OAuth 2.1 sign-in driven by the C# MCP SDK client (the client of the protocol, not a script of the tests): discovery from the challenge of
/// <c>/mcp</c>, the metadata of the resource and of the server, a dynamic registration or a client ID metadata document, PKCE, the consent of the user, the
/// code, the tokens, and the calls with them. What a script would take for granted (which parameters the SDK sends, what it compares) is found out here.
/// </summary>
[TestFixture]
public class OAuthSdkFlowTests
{
    private const string ClientRedirect = "http://localhost:7777/callback";

    private McpTestHost _host = null!;
    private ApiSession _organizer = null!;
    private BrowserSimulator _browser = null!;
    private RecordingHandler _recorder = null!;

    [SetUp]
    public async Task SetUp()
    {
        _host = new McpTestHost(services: McpHostExtensions.WithTestTools());
        _organizer = await _host.Factory.RegisterOrganizerAsync();
        _browser = new BrowserSimulator(_host, _organizer);
        _recorder = new RecordingHandler(_host.Factory.Server.CreateHandler());
    }

    [TearDown]
    public void TearDown()
    {
        _recorder.Dispose();
        _host.Dispose();
    }

    private async Task<McpClient> ConnectAsync(ClientOAuthOptions oauth, string? protocolVersion = null)
    {
        var http = new HttpClient(_recorder, disposeHandler: false) { BaseAddress = new Uri(McpTestHost.Api) };
        var transport = new HttpClientTransport(new HttpClientTransportOptions { Endpoint = new Uri(McpTestHost.Resource), OAuth = oauth }, http);
        return await McpClient.CreateAsync(transport, protocolVersion is null ? null : new McpClientOptions { ProtocolVersion = protocolVersion });
    }

    private ClientOAuthOptions DcrOptions() => new()
    {
        RedirectUri = new Uri(ClientRedirect),
        DynamicClientRegistration = new DynamicClientRegistrationOptions { ClientName = "SDK client" },
        AuthorizationCallbackHandler = _browser.HandleAsync,
    };

    private string Wire() => string.Join("\n", _recorder.Exchanges.Select(e => $"{e.Method} {e.Uri.PathAndQuery} -> {(int)e.Status} {e.WwwAuthenticate}"));

    [TestCase("2025-11-25")]
    [TestCase("2026-07-28")]
    public async Task DynamicRegistration_FlowWorksEndToEnd(string protocolVersion)
    {
        await using var mcp = await ConnectAsync(DcrOptions(), protocolVersion);
        var tools = await mcp.ListToolsAsync();
        var user = await mcp.CallToolAsync("get_current_user");

        TestContext.Out.WriteLine(Wire());
        Assert.That(tools.Select(t => t.Name), Does.Contain("get_current_user"));
        var content = user.StructuredContent!.Value;
        Assert.That(content.GetProperty("role").GetString(), Is.EqualTo("Organizer"));
        Assert.That(content.GetProperty("email").GetString(), Is.EqualTo(_organizer.Email));
        Assert.That(_browser.AuthorizationUris, Has.Count.EqualTo(1));
        var authorize = System.Web.HttpUtility.ParseQueryString(_browser.AuthorizationUris[0].Query);
        Assert.That(authorize["response_type"], Is.EqualTo("code"));
        Assert.That(authorize["code_challenge_method"], Is.EqualTo("S256"));
        Assert.That(authorize["resource"], Is.EqualTo(McpTestHost.Resource), "the client names the resource it will use the token for (RFC 8707)");
        Assert.That(authorize["client_id"], Does.StartWith("dcr_"));
        Assert.That(_recorder.Exchanges.Any(e => e.Uri.AbsolutePath == "/oauth/register"), Is.True, "the client registered itself");
        Assert.That(_recorder.Exchanges.First().Status, Is.EqualTo(HttpStatusCode.Unauthorized), "it found the server through the challenge");
        Assert.That(mcp.NegotiatedProtocolVersion, Is.EqualTo(protocolVersion), "the server answered the version the client asked for");
    }

    [TestCase("2025-11-25")]
    [TestCase("2026-07-28")]
    public async Task AnExpiredAccessToken_IsRefreshedWithoutASecondConsent(string protocolVersion)
    {
        await using var mcp = await ConnectAsync(DcrOptions(), protocolVersion);
        await mcp.ListToolsAsync();
        _host.Time.Advance(TimeSpan.FromMinutes(61));

        var user = await mcp.CallToolAsync("get_current_user");

        TestContext.Out.WriteLine(Wire());
        Assert.That(mcp.NegotiatedProtocolVersion, Is.EqualTo(protocolVersion));
        Assert.That(user.StructuredContent!.Value.GetProperty("email").GetString(), Is.EqualTo(_organizer.Email));
        Assert.That(_browser.AuthorizationUris, Has.Count.EqualTo(1), "the refresh token did the work: the user was not asked a second time");
        Assert.That(_recorder.Exchanges.Where(e => e.GrantType is not null).Select(e => e.GrantType), Is.EqualTo(new[] { "authorization_code", "refresh_token" }),
            "the code was exchanged once, and the hour that went by was bridged by the refresh token");
        Assert.That(_recorder.Exchanges.Any(e => e.Uri.AbsolutePath == "/mcp" && e.Status == HttpStatusCode.Unauthorized && e.WwwAuthenticate!.Contains("invalid_token")), Is.True,
            "the server said the token it had been given was no longer good, which is what sent the client to its refresh token");
    }

    [TestCase("2025-11-25")]
    [TestCase("2026-07-28")]
    public async Task ADisconnectedApplication_AsksTheUserAgain_OnceAndNotInALoop(string protocolVersion)
    {
        await using var mcp = await ConnectAsync(DcrOptions(), protocolVersion);
        await mcp.ListToolsAsync();
        var grantId = (await _organizer.Client.GetFromJsonAsync<JsonArray>("/api/mcp/grants"))!.Single()!["id"]!.GetValue<Guid>();
        Assert.That((await _organizer.Client.DeleteAsync($"/api/mcp/grants/{grantId}")).StatusCode, Is.EqualTo(HttpStatusCode.NoContent));

        var user = await mcp.CallToolAsync("get_current_user");

        TestContext.Out.WriteLine(Wire());
        Assert.That(user.StructuredContent!.Value.GetProperty("email").GetString(), Is.EqualTo(_organizer.Email));
        Assert.That(_browser.AuthorizationUris, Has.Count.EqualTo(2), "the connection is gone, the refresh token with it: the user is asked again, once");
        var grants = _recorder.Exchanges.Where(e => e.GrantType is not null).Select(e => e.GrantType).ToList();
        Assert.That(grants.First(), Is.EqualTo("authorization_code"));
        Assert.That(grants.Last(), Is.EqualTo("authorization_code"), "and the new consent ended in a new code, not in another refresh");
        Assert.That(grants, Has.Count.LessThanOrEqualTo(3), "no loop of refusals");
        Assert.That((await _organizer.Client.GetFromJsonAsync<JsonArray>("/api/mcp/grants"))!, Has.Count.EqualTo(1), "one live connection again");
    }

    [TestCase("2025-11-25")]
    [TestCase("2026-07-28")]
    public async Task Cimd_FlowUsesTheMetadataAddressAsTheClientId(string protocolVersion)
    {
        var clientIdUrl = $"https://client-{Guid.NewGuid():N}.example/oauth/client.json";
        _host.Metadata.Documents[clientIdUrl] = ("application/json", () =>
            $$"""{"client_id":"{{clientIdUrl}}","client_name":"CIMD SDK client","redirect_uris":["{{ClientRedirect}}"],"token_endpoint_auth_method":"none"}""");
        var options = new ClientOAuthOptions
        {
            RedirectUri = new Uri(ClientRedirect),
            ClientMetadataDocumentUri = new Uri(clientIdUrl),
            AuthorizationCallbackHandler = _browser.HandleAsync,
        };

        await using var mcp = await ConnectAsync(options, protocolVersion);
        var user = await mcp.CallToolAsync("get_current_user");

        TestContext.Out.WriteLine(Wire());
        Assert.That(mcp.NegotiatedProtocolVersion, Is.EqualTo(protocolVersion));
        var authorize = System.Web.HttpUtility.ParseQueryString(_browser.AuthorizationUris.Single().Query);
        Assert.That(authorize["client_id"], Is.EqualTo(clientIdUrl));
        Assert.That(_recorder.Exchanges.Any(e => e.Uri.AbsolutePath == "/oauth/register"), Is.False, "no registration when the client has a metadata document");
        Assert.That(user.StructuredContent!.Value.GetProperty("role").GetString(), Is.EqualTo("Organizer"));
        Assert.That(_host.Metadata.Requests.Count(u => u.ToString() == clientIdUrl), Is.EqualTo(1), "fetched once, then the stored copy is used");
    }

    [Test]
    public async Task WrongIssuerInTheAuthorizationResponse_IsRejectedByTheClient()
    {
        _browser.TamperIssuer = _ => "http://evil.example";

        var ex = await Assert.CatchAsync(async () =>
        {
            await using var mcp = await ConnectAsync(DcrOptions());
            await mcp.ListToolsAsync();
        });

        Assert.That(ex!.ToString(), Does.Contain("iss").Or.Contain("ssuer"), "the client compares iss with the issuer of the metadata (RFC 9207)");
        Assert.That(_recorder.Exchanges.Any(e => e.Method == HttpMethod.Post && e.Uri.AbsolutePath == "/oauth/token"), Is.False,
            "the client stopped before it presented the code: the code of a response that does not come from the issuer it expected is never used");
    }

    [Test]
    public async Task DeniedConsent_MakesTheClientFail()
    {
        _browser.Deny = true;

        var ex = await Assert.CatchAsync(async () =>
        {
            await using var mcp = await ConnectAsync(DcrOptions());
            await mcp.ListToolsAsync();
        });

        Assert.That(ex, Is.Not.Null);
        Assert.That(_browser.AuthorizationUris, Has.Count.EqualTo(1), "a refusal is not retried in a loop");
    }

    [TestCase("2025-11-25")]
    [TestCase("2026-07-28")]
    public async Task ReadGrant_CallingAWriteTool_StepsUpThroughANewConsent(string protocolVersion)
    {
        var text = McpTestText.Unique("step-up");
        var consents = 0;
        _browser.ChooseAccess = requested => ++consents == 1 ? "read" : "write";
        await using var mcp = await ConnectAsync(DcrOptions(), protocolVersion);
        Assert.That(mcp.NegotiatedProtocolVersion, Is.EqualTo(protocolVersion));
        var tools = await mcp.ListToolsAsync();
        Assert.That(tools.Select(t => t.Name), Does.Not.Contain("test_write"), "a read grant does not see the write tool");

        string outcome;
        try
        {
            var result = await mcp.CallToolAsync("test_write", new Dictionary<string, object?> { ["text"] = text });
            outcome = "succeeded: " + result.StructuredContent;
        }
        catch (Exception ex)
        {
            outcome = $"{ex.GetType().Name}: {ex.Message}";
        }

        TestContext.Out.WriteLine(Wire());
        Assert.That(outcome, Is.EqualTo("succeeded: {\"status\":\"done\"}"));
        Assert.That(_recorder.Exchanges.Any(e => e.Status == HttpStatusCode.Forbidden && e.WwwAuthenticate!.Contains("insufficient_scope")), Is.True,
            "the server answered the write call with a 403 insufficient_scope");
        Assert.That(_browser.AuthorizationUris, Has.Count.EqualTo(2), "one consent for the read access, one step-up");
        Assert.That(_browser.RequestedScopes[1], Does.Contain("tabormat.write"), "the step-up asks for the scope the server named");
        Assert.That(TestWriteTools.Calls, Does.Contain(text), "after the step-up the call went through");
    }
}
