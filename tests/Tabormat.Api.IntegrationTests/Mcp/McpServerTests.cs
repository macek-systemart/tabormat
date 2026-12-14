using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using ModelContextProtocol.Server;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Api.Mcp;
using Tabormat.Domain.Entities;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests.Mcp;

/// <summary>
/// The MCP server of the API (D-108, stage M1) over HTTP: the challenge of a request without a token, the tool of the connection and its hints, what a
/// grant of the read access sees and may call, the scope guard with its real HTTP 403, the Origin check and CORS, the bounds of a request, and the rule
/// every tool follows. The sign-in itself is <see cref="OAuthProtocolTests"/> and <see cref="OAuthSdkFlowTests"/>.
/// </summary>
[TestFixture]
public class McpServerTests
{
    private McpTestHost _host = null!;
    private OAuthClientHelper _oauth = null!;
    private ApiSession _organizer = null!;
    private ApiSession _parent = null!;
    private ApiSession _admin = null!;

    [OneTimeSetUp]
    public async Task SetUp()
    {
        _host = new McpTestHost(services: McpHostExtensions.WithTestTools());
        _oauth = new OAuthClientHelper(_host);
        _organizer = await _host.Factory.RegisterOrganizerAsync();
        _parent = await _host.Factory.RegisterParentAsync();
        _admin = await _host.Factory.LoginAdminAsync();
    }

    [OneTimeTearDown]
    public void TearDown() => _host.Dispose();

    private Task<RawMcp.Reply> PostAsync(string? token, object body, Action<HttpRequestMessage>? configure = null) =>
        RawMcp.PostAsync(_host.NoRedirect, token, body, configure);

    private Task<RawMcp.Reply> PostRawAsync(string? token, string body) => RawMcp.PostRawAsync(_host.NoRedirect, token, body);

    private static string[] ToolNames(RawMcp.Reply reply) =>
        [.. reply.Json()!["result"]!["tools"]!.AsArray().Select(t => t!["name"]!.GetValue<string>()).Order()];

    /// <summary>The tools of M1 this class is about (the account tool and the two test tools); the tools of the read catalog have their own tests (<c>McpReadToolMatrixTests</c>).</summary>
    private static string[] M1Tools(RawMcp.Reply reply) => [.. ToolNames(reply).Where(name => name == "get_current_user" || name.StartsWith("test_write", StringComparison.Ordinal))];

    // --- the challenge --------------------------------------------------------------------------------------------------------

    [Test]
    public async Task WithoutAToken_TheChallengePointsToTheMetadataOfTheResource()
    {
        var reply = await PostAsync(null, RawMcp.Rpc("tools/list"));

        Assert.That(reply.Status, Is.EqualTo(HttpStatusCode.Unauthorized));
        var challenge = reply.Message.Headers.WwwAuthenticate.ToString();
        Assert.That(challenge, Does.StartWith("Bearer "));
        Assert.That(challenge, Does.Contain($"resource_metadata=\"{McpTestHost.Api}/.well-known/oauth-protected-resource/mcp\""));
        Assert.That(challenge, Does.Contain("scope=\"tabormat.read\""));
        Assert.That(challenge, Does.Not.Contain("error="), "a request that brought no token has not failed with one");
    }

    [Test]
    public async Task ATokenThatDoesNotWork_IsAnInvalidToken_WhateverTheReason()
    {
        var tokens = await _oauth.ObtainTokensAsync(_organizer);
        var spaJwt = _organizer.Client.DefaultRequestHeaders.Authorization!.Parameter!;
        foreach (var token in new[] { "tmat_" + new string('a', 43), "garbage", spaJwt, tokens.Refresh, "tmat_" })
        {
            var reply = await PostAsync(token, RawMcp.Rpc("tools/list"));

            Assert.That(reply.Status, Is.EqualTo(HttpStatusCode.Unauthorized), token[..Math.Min(token.Length, 8)]);
            Assert.That(reply.Message.Headers.WwwAuthenticate.ToString(), Does.Contain("error=\"invalid_token\""));
        }
    }

    [Test]
    public async Task TwoAuthorizationHeaders_AreAnInvalidRequest()
    {
        var tokens = await _oauth.ObtainTokensAsync(_organizer);

        var reply = await PostAsync(tokens.Access, RawMcp.Rpc("tools/list"), request => request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + tokens.Access));

        Assert.That(reply.Status, Is.EqualTo(HttpStatusCode.Unauthorized));
        Assert.That(reply.Message.Headers.WwwAuthenticate.ToString(), Does.Contain("error=\"invalid_request\""));
    }

    [Test]
    public async Task AnotherAuthorizationScheme_IsNotACredentialOfTheServer()
    {
        var reply = await PostAsync(null, RawMcp.Rpc("tools/list"), request => request.Headers.Authorization = new("Basic", "YTpi"));

        Assert.That(reply.Status, Is.EqualTo(HttpStatusCode.Unauthorized));
        Assert.That(reply.Message.Headers.WwwAuthenticate.ToString(), Does.Not.Contain("error="));
    }

    [Test]
    public async Task GetAndDelete_AreAnsweredWith405_NotWith401_SoAClientHoldingAValidTokenDoesNotSignInAgain()
    {
        var tokens = await _oauth.ObtainTokensAsync(_organizer);
        foreach (var method in new[] { HttpMethod.Get, HttpMethod.Delete })
        {
            using var request = new HttpRequestMessage(method, "/mcp");
            request.Headers.Authorization = new("Bearer", tokens.Access);
            request.Headers.Accept.ParseAdd("text/event-stream");

            using var response = await _host.NoRedirect.SendAsync(request);

            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.MethodNotAllowed), method.Method);
            Assert.That(response.Content.Headers.Allow.Concat(response.Headers.TryGetValues("Allow", out var allow) ? allow : []), Does.Contain("POST"), method.Method);
        }
    }

    [Test]
    public async Task GetAndDelete_WithoutAToken_AreChallengedLikePost()
    {
        foreach (var method in new[] { HttpMethod.Get, HttpMethod.Delete })
        {
            using var request = new HttpRequestMessage(method, "/mcp");

            using var response = await _host.NoRedirect.SendAsync(request);

            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized), method.Method);
            Assert.That(response.Headers.WwwAuthenticate.ToString(), Does.Contain("resource_metadata="), method.Method);
        }
    }

    [Test]
    public async Task TheServerKeepsNoSession()
    {
        var tokens = await _oauth.ObtainTokensAsync(_organizer);

        var reply = await PostAsync(tokens.Access, new
        {
            jsonrpc = "2.0", id = 1, method = "initialize",
            @params = new { protocolVersion = RawMcp.Protocol, capabilities = new { }, clientInfo = new { name = "raw", version = "1" } },
        });

        Assert.That(reply.Status, Is.EqualTo(HttpStatusCode.OK), reply.Body);
        Assert.That(reply.Header("Mcp-Session-Id"), Is.Null);
        Assert.That(reply.Json()!["result"]!["serverInfo"]!["name"]!.GetValue<string>(), Is.EqualTo("tabormat"));
    }

    // --- the tool of the connection -------------------------------------------------------------------------------------------

    [TestCase("organizer", "read")]
    [TestCase("organizer", "write")]
    [TestCase("parent", "write")]
    [TestCase("admin", "read")]
    public async Task GetCurrentUser_AnswersForTheUserAndTheAccessOfTheGrant(string who, string access)
    {
        var user = who switch { "organizer" => _organizer, "parent" => _parent, _ => _admin };
        var tokens = await _oauth.ObtainTokensAsync(user, access);

        var reply = await PostAsync(tokens.Access, RawMcp.CallTool("get_current_user"));

        Assert.That(reply.Status, Is.EqualTo(HttpStatusCode.OK), reply.Body);
        var result = reply.Json()!["result"]!;
        Assert.That(result["isError"]?.GetValue<bool>() ?? false, Is.False, result.ToJsonString());
        var content = result["structuredContent"]!;
        Assert.That(content["role"]!.GetValue<string>(), Is.EqualTo(user.Role));
        Assert.That(content["email"]!.GetValue<string>(), Is.EqualTo(user.Email));
        Assert.That(content["access"]!.GetValue<string>(), Is.EqualTo(access));
        Assert.That(content["scopes"]!.AsArray().Select(s => s!.GetValue<string>()),
            access == "write" ? Is.EquivalentTo(new[] { "tabormat.read", "tabormat.write" }) : Is.EquivalentTo(new[] { "tabormat.read" }));
        if (who == "organizer")
        {
            Assert.That(content["organizationName"]!.GetValue<string>(), Is.EqualTo("IT Tábory z.s."));
        }
        else
        {
            Assert.That(content["organizationName"], Is.Null);
        }
    }

    [Test]
    public async Task GetCurrentUser_DeclaresItsHints_BecauseAClientDecidesFromThemWhetherToAskTheUser()
    {
        var tokens = await _oauth.ObtainTokensAsync(_organizer, "read");

        var tool = (await PostAsync(tokens.Access, RawMcp.Rpc("tools/list"))).Json()!["result"]!["tools"]!.AsArray()
            .Single(t => t!["name"]!.GetValue<string>() == "get_current_user")!;

        Assert.That(tool["title"]!.GetValue<string>(), Is.Not.Empty);
        Assert.That(tool["description"]!.GetValue<string>(), Does.Contain("Tabormat"));
        var annotations = tool["annotations"]!;
        Assert.That(annotations["readOnlyHint"]!.GetValue<bool>(), Is.True);
        Assert.That(annotations["destructiveHint"]!.GetValue<bool>(), Is.False);
        Assert.That(annotations["idempotentHint"]!.GetValue<bool>(), Is.True);
        Assert.That(annotations["openWorldHint"]!.GetValue<bool>(), Is.False);
    }

    [Test]
    public async Task ToolList_ShowsOnlyWhatTheGrantMayCall()
    {
        var read = await _oauth.ObtainTokensAsync(_organizer, "read");
        var write = await _oauth.ObtainTokensAsync(_organizer, "write");

        Assert.That(M1Tools(await PostAsync(read.Access, RawMcp.Rpc("tools/list"))), Is.EqualTo(new[] { "get_current_user" }));
        Assert.That(M1Tools(await PostAsync(write.Access, RawMcp.Rpc("tools/list"))), Is.EqualTo(new[] { "get_current_user", "test_write", "test_write_organizer" }),
            "an organizer with the write access sees the tool that needs the write scope and the organizer role too");
    }

    // --- the scope guard ------------------------------------------------------------------------------------------------------

    [Test]
    public async Task AWriteTool_CalledWithAReadGrant_IsAnHttp403InsufficientScope_AndDoesNotRun()
    {
        var read = await _oauth.ObtainTokensAsync(_organizer, "read");
        var text = McpTestText.Unique("refused");

        var reply = await PostAsync(read.Access, RawMcp.CallTool("test_write", new { text }));

        Assert.That(reply.Status, Is.EqualTo(HttpStatusCode.Forbidden), "a real HTTP status: a JSON-RPC error inside a 200 would not tell a client to ask for more");
        var challenge = reply.Message.Headers.WwwAuthenticate.ToString();
        Assert.That(challenge, Does.Contain("error=\"insufficient_scope\""));
        Assert.That(challenge, Does.Contain("scope=\"tabormat.write\""));
        Assert.That(challenge, Does.Contain($"resource_metadata=\"{McpTestHost.Api}/.well-known/oauth-protected-resource/mcp\""));
        Assert.That(TestWriteTools.Calls, Does.Not.Contain(text));
    }

    [Test]
    public async Task ABatch_IsRefusedAsAWhole_ForEveryGrant_AndNothingInItRuns()
    {
        var read = await _oauth.ObtainTokensAsync(_organizer, "read");
        var write = await _oauth.ObtainTokensAsync(_organizer, "write");
        var text = McpTestText.Unique("batch");
        object[] batch = [RawMcp.CallTool("get_current_user"), RawMcp.CallTool("test_write", new { text })];

        foreach (var tokens in new[] { read, write })
        {
            var reply = await PostAsync(tokens.Access, batch);

            // MCP has no batches any more and the SDK runs none; the guard says so itself instead of passing on what its own reading could not follow.
            Assert.That(reply.Status, Is.EqualTo(HttpStatusCode.BadRequest), reply.Body);
            Assert.That(reply.Json()!["error"]!["code"]!.GetValue<int>(), Is.EqualTo(McpGuardMiddleware.JsonRpcInvalidRequest));
        }

        Assert.That(TestWriteTools.Calls, Does.Not.Contain(text));
    }

    [TestCase("42", TestName = "AScalarBody")]
    [TestCase("\"tools/call\"", TestName = "AStringBody")]
    [TestCase("null", TestName = "ANullBody")]
    public async Task ABodyThatIsNotAnObject_IsRefused_AndNeverPassedOn(string body)
    {
        var tokens = await _oauth.ObtainTokensAsync(_organizer, "write");

        var reply = await PostRawAsync(tokens.Access, body);

        Assert.That(reply.Status, Is.EqualTo(HttpStatusCode.BadRequest), reply.Body);
        Assert.That(reply.Json()!["error"]!["code"]!.GetValue<int>(), Is.EqualTo(McpGuardMiddleware.JsonRpcInvalidRequest));
    }

    [TestCase("{not json", TestName = "BrokenJson")]
    [TestCase("", TestName = "EmptyBody")]
    [TestCase("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/call\",}", TestName = "TrailingComma")]
    [TestCase("{\"jsonrpc\":\"2.0\",/*c*/\"id\":1,\"method\":\"tools/call\"}", TestName = "AComment")]
    [TestCase("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/call\"} {\"x\":1}", TestName = "TrailingContent")]
    public async Task ABodyThatTheGuardCannotRead_IsRefusedWithAParseError_NotPassedOnToAnotherParser(string body)
    {
        var tokens = await _oauth.ObtainTokensAsync(_organizer, "write");

        var reply = await PostRawAsync(tokens.Access, body);

        Assert.That(reply.Status, Is.EqualTo(HttpStatusCode.BadRequest), reply.Body);
        Assert.That(reply.Json()!["error"]!["code"]!.GetValue<int>(), Is.EqualTo(McpGuardMiddleware.JsonRpcParseError));
    }

    [Test]
    public async Task ABodyNestedTooDeeplyForTheGuard_IsRefused_AndTheWriteInsideItDoesNotRun()
    {
        // The guard reads at most 64 levels. It used to hand a body it could not read to the SDK (which refuses this one too); now it never gets there.
        var write = await _oauth.ObtainTokensAsync(_organizer, "write");
        var text = McpTestText.Unique("deep");
        var body = "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/call\",\"params\":{\"name\":\"test_write\",\"arguments\":{\"text\":\"" + text + "\",\"x\":"
            + new string('[', 70) + new string(']', 70) + "}}}";

        var reply = await PostRawAsync(write.Access, body);

        Assert.That(reply.Status, Is.EqualTo(HttpStatusCode.BadRequest), reply.Body);
        Assert.That(TestWriteTools.Calls, Does.Not.Contain(text));
    }

    [Test]
    public async Task AChunkedBodyOver1MiB_WithoutAContentLength_IsRefused()
    {
        var tokens = await _oauth.ObtainTokensAsync(_organizer);
        var json = JsonSerializer.Serialize(RawMcp.CallTool("get_current_user", new { pad = new string('x', 1_100_000) }));
        using var request = new HttpRequestMessage(HttpMethod.Post, "/mcp") { Content = new ChunkedContent(Encoding.UTF8.GetBytes(json)) };
        request.Headers.Authorization = new("Bearer", tokens.Access);
        request.Headers.Accept.ParseAdd("application/json");
        request.Headers.Accept.ParseAdd("text/event-stream");

        using var response = await _host.NoRedirect.SendAsync(request);

        Assert.That(request.Content.Headers.ContentLength, Is.Null, "the test body really has no Content-Length");
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.RequestEntityTooLarge));
    }

    /// <summary>A body that reports no length, which is how a chunked request looks to the server.</summary>
    private sealed class ChunkedContent : HttpContent
    {
        private readonly byte[] _bytes;

        public ChunkedContent(byte[] bytes)
        {
            _bytes = bytes;
            Headers.ContentType = new("application/json");
        }

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) => stream.WriteAsync(_bytes, 0, _bytes.Length);

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }
    }

    [Test]
    public async Task AWriteTool_CalledWithAWriteGrant_Runs()
    {
        var write = await _oauth.ObtainTokensAsync(_organizer, "write");
        var text = McpTestText.Unique("allowed");

        var reply = await PostAsync(write.Access, RawMcp.CallTool("test_write", new { text }));

        Assert.That(reply.Status, Is.EqualTo(HttpStatusCode.OK), reply.Body);
        Assert.That(reply.Json()!["result"]!["structuredContent"]!["status"]!.GetValue<string>(), Is.EqualTo("done"));
        Assert.That(TestWriteTools.Calls, Does.Contain(text));
    }

    [Test]
    public async Task AToolThatDoesNotExist_IsAJsonRpcError_NotAServerError()
    {
        var write = await _oauth.ObtainTokensAsync(_organizer, "write");

        var reply = await PostAsync(write.Access, RawMcp.CallTool("no_such_tool"));

        Assert.That(reply.Status, Is.EqualTo(HttpStatusCode.OK), "a protocol error travels inside a 200 of JSON-RPC, it is not an HTTP failure: " + reply.Body);
        var error = reply.Json()!["error"]!;
        Assert.That(error["code"]!.GetValue<int>(), Is.EqualTo(-32602), "invalid params: the name does not name a tool");
        Assert.That(error["message"]!.GetValue<string>(), Does.Contain("no_such_tool"));
    }

    // --- the bounds of a request ----------------------------------------------------------------------------------------------

    [Test]
    public async Task ABodyOver1MiB_IsRefused()
    {
        var tokens = await _oauth.ObtainTokensAsync(_organizer);
        var body = RawMcp.CallTool("get_current_user", new { pad = new string('x', 1_100_000) });

        var reply = await PostAsync(tokens.Access, body);

        Assert.That(reply.Status, Is.EqualTo(HttpStatusCode.RequestEntityTooLarge));
    }

    [Test]
    public async Task ABodyThatIsNotJson_IsNotAServerError()
    {
        var tokens = await _oauth.ObtainTokensAsync(_organizer);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/mcp") { Content = new StringContent("<<<", Encoding.UTF8, "application/json") };
        request.Headers.Authorization = new("Bearer", tokens.Access);
        request.Headers.Accept.ParseAdd("application/json");
        request.Headers.Accept.ParseAdd("text/event-stream");

        using var response = await _host.NoRedirect.SendAsync(request);

        Assert.That((int)response.StatusCode, Is.InRange(400, 499));
    }

    // --- Origin and CORS ------------------------------------------------------------------------------------------------------

    [Test]
    public async Task AnOriginThatIsNotAllowed_IsRefused_ButNoOriginAndAllowedOriginsPass()
    {
        var tokens = await _oauth.ObtainTokensAsync(_organizer);

        var evil = await PostAsync(tokens.Access, RawMcp.Rpc("tools/list"), r => r.Headers.Add("Origin", "https://evil.example"));
        var local = await PostAsync(tokens.Access, RawMcp.Rpc("tools/list"), r => r.Headers.Add("Origin", "http://localhost:15081"));
        var claude = await PostAsync(tokens.Access, RawMcp.Rpc("tools/list"), r => r.Headers.Add("Origin", "https://claude.ai"));
        var chatgpt = await PostAsync(tokens.Access, RawMcp.Rpc("tools/list"), r => r.Headers.Add("Origin", "https://chatgpt.com"));
        var none = await PostAsync(tokens.Access, RawMcp.Rpc("tools/list"));

        Assert.That(evil.Status, Is.EqualTo(HttpStatusCode.Forbidden), "DNS rebinding: the SDK does not check Origin, the server does");
        Assert.That(local.Status, Is.EqualTo(HttpStatusCode.Forbidden), "the SPA is not an MCP client either");
        Assert.That(claude.Status, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(chatgpt.Status, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(none.Status, Is.EqualTo(HttpStatusCode.OK));
    }

    [Test]
    public async Task AnOriginThatIsNotAllowed_IsRefusedBeforeTheTokenIsLookedAt()
    {
        var reply = await PostAsync(null, RawMcp.Rpc("tools/list"), r => r.Headers.Add("Origin", "https://evil.example"));

        Assert.That(reply.Status, Is.EqualTo(HttpStatusCode.Forbidden));
    }

    [Test]
    public async Task Cors_AnAllowedBrowserClientMayCallTheEndpointsOfTheProtocol()
    {
        foreach (var path in new[] { "/mcp", "/.well-known/oauth-protected-resource/mcp", "/.well-known/oauth-authorization-server", "/oauth/token", "/oauth/register", "/oauth/revoke" })
        {
            using var preflight = new HttpRequestMessage(HttpMethod.Options, path);
            preflight.Headers.Add("Origin", "https://claude.ai");
            preflight.Headers.Add("Access-Control-Request-Method", "POST");
            preflight.Headers.Add("Access-Control-Request-Headers", "authorization,content-type,mcp-protocol-version");

            using var response = await _host.NoRedirect.SendAsync(preflight);

            Assert.That(response.Headers.GetValues("Access-Control-Allow-Origin").Single(), Is.EqualTo("https://claude.ai"), path);
            Assert.That(response.Headers.GetValues("Access-Control-Allow-Headers").Single().ToLowerInvariant(), Does.Contain("authorization").And.Contain("mcp-protocol-version"), path);
            Assert.That(response.Headers.Contains("Access-Control-Allow-Credentials"), Is.False, $"{path}: a token in a header needs no credentials mode");
        }
    }

    [Test]
    public async Task Cors_AnOriginThatIsNotAllowed_GetsNoAllowOrigin_OnTheProtocolAndOnTheApi()
    {
        foreach (var path in new[] { "/mcp", "/.well-known/oauth-protected-resource/mcp", "/oauth/token", "/api/auth/me" })
        {
            using var preflight = new HttpRequestMessage(HttpMethod.Options, path);
            preflight.Headers.Add("Origin", "https://evil.example");
            preflight.Headers.Add("Access-Control-Request-Method", "POST");
            using var response = await _host.NoRedirect.SendAsync(preflight);

            Assert.That(response.Headers.Contains("Access-Control-Allow-Origin"), Is.False, path);
        }
    }

    [Test]
    public async Task Cors_TheApiOfTheSpaDoesNotOpenToTheOriginsOfTheAiClients()
    {
        using var preflight = new HttpRequestMessage(HttpMethod.Options, "/api/auth/me");
        preflight.Headers.Add("Origin", "https://claude.ai");
        preflight.Headers.Add("Access-Control-Request-Method", "GET");
        preflight.Headers.Add("Access-Control-Request-Headers", "authorization");

        using var response = await _host.NoRedirect.SendAsync(preflight);

        Assert.That(response.Headers.Contains("Access-Control-Allow-Origin"), Is.False);
    }

    [Test]
    public async Task Cors_ExposesTheChallengeToABrowserClient()
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/mcp") { Content = new StringContent("{}", Encoding.UTF8, "application/json") };
        request.Headers.Add("Origin", "https://claude.ai");

        using var response = await _host.NoRedirect.SendAsync(request);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
        Assert.That(response.Headers.GetValues("Access-Control-Allow-Origin").Single(), Is.EqualTo("https://claude.ai"));
        Assert.That(response.Headers.GetValues("Access-Control-Expose-Headers").Single(), Does.Contain("WWW-Authenticate"),
            "without it a browser client cannot read where to sign in");
    }

    // --- the rule every tool follows ------------------------------------------------------------------------------------------

    [Test]
    public void EveryTool_NamesExactlyOneScopePolicyAndAtMostOneRolePolicy_AndDeclaresAllFourHints()
    {
        var tools = _host.Services.GetRequiredService<IOptions<McpServerOptions>>().Value.ToolCollection!.ToList();

        Assert.That(tools.Select(t => t.ProtocolTool.Name), Is.SupersetOf(new[] { "get_current_user", "test_write", "test_write_organizer" }));
        foreach (var tool in tools)
        {
            var name = tool.ProtocolTool.Name;
            var declared = tool.Metadata.OfType<IAuthorizeData>().ToList();
            var policyNames = declared.Select(data => data.Policy).ToList();
            var scopePolicy = policyNames.Where(policy => policy is not null && McpPolicies.ScopePolicies.Contains(policy)).ToList();
            var rolePolicies = policyNames.Where(policy => policy is not null && McpPolicies.RolePolicies.Contains(policy)).ToList();
            var annotations = tool.ProtocolTool.Annotations;
            Assert.That(scopePolicy, Has.Count.EqualTo(1), $"{name}: a tool without a scope policy would be open to every grant, with two it would be unclear which one decides");
            Assert.That(rolePolicies, Has.Count.LessThanOrEqualTo(1), $"{name}: a tool is for one role at most (two role policies would admit nobody)");
            Assert.That(policyNames.All(policy => policy is not null && (McpPolicies.ScopePolicies.Contains(policy) || McpPolicies.RolePolicies.Contains(policy))), Is.True,
                $"{name}: only the policies of the server (no bare [Authorize], no other policy)");
            Assert.That(declared.All(data => string.IsNullOrEmpty(data.Roles) && string.IsNullOrEmpty(data.AuthenticationSchemes)), Is.True,
                $"{name}: roles and schemes belong to the policies, not to the attribute");
            Assert.That(tool.Metadata.OfType<IAllowAnonymous>(), Is.Empty, $"{name}: no tool is anonymous");
            Assert.That(annotations, Is.Not.Null, name);
            Assert.That(annotations!.ReadOnlyHint, Is.Not.Null, $"{name}: readOnlyHint is stated, not left to the default of the client");
            Assert.That(annotations.DestructiveHint, Is.Not.Null, $"{name}: destructiveHint");
            Assert.That(annotations.IdempotentHint, Is.Not.Null, $"{name}: idempotentHint");
            Assert.That(annotations.OpenWorldHint, Is.Not.Null, $"{name}: openWorldHint");
            Assert.That(tool.ProtocolTool.Title, Is.Not.Empty, $"{name}: a title the user reads in the client");
            Assert.That(annotations.ReadOnlyHint == false, Is.EqualTo(scopePolicy.Single() == McpPolicies.Write), $"{name}: exactly the tools of the write policy write");
            Assert.That(McpPolicies.IsWrite(tool.Metadata), Is.EqualTo(scopePolicy.Single() == McpPolicies.Write), $"{name}: the rule of the guard and the budget agrees");
        }
    }

    [Test]
    public void EveryToolClassOfTheApi_IsRegisteredOnTheServer()
    {
        // A tool class nobody registered is a tool nobody reviewed the policy of: the classes found by reflection and the registered tools must agree.
        var registered = _host.Services.GetRequiredService<IOptions<McpServerOptions>>().Value.ToolCollection!.Select(t => t.ProtocolTool.Name).ToHashSet();
        var declared = typeof(McpEndpoints).Assembly.GetTypes()
            .Where(t => t.GetCustomAttribute<McpServerToolTypeAttribute>() is not null)
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static))
            .Select(m => m.GetCustomAttribute<McpServerToolAttribute>())
            .Where(a => a is not null)
            .Select(a => a!.Name!)
            .ToList();

        Assert.That(declared, Is.Not.Empty);
        Assert.That(declared.Where(name => !registered.Contains(name)), Is.Empty);
        Assert.That(declared, Has.All.Matches<string>(name => !string.IsNullOrWhiteSpace(name)), "every tool is named explicitly");
    }

    [Test]
    public async Task APolicyOfTheServer_NeverAdmitsAJwtOfTheSpa()
    {
        // The policies run on the MCP scheme only: the JWT scheme is not consulted for them, so even a valid JWT of an administrator is nobody on /mcp.
        var spaJwt = _admin.Client.DefaultRequestHeaders.Authorization!.Parameter!;

        var reply = await PostAsync(spaJwt, RawMcp.CallTool("get_current_user"));

        Assert.That(reply.Status, Is.EqualTo(HttpStatusCode.Unauthorized));
    }

    [Test]
    public async Task AGrant_SeesTheAccountOfItsUserOnly()
    {
        var organizerTokens = await _oauth.ObtainTokensAsync(_organizer);
        var parentTokens = await _oauth.ObtainTokensAsync(_parent);

        var organizer = (await PostAsync(organizerTokens.Access, RawMcp.CallTool("get_current_user"))).Json()!["result"]!["structuredContent"]!;
        var parent = (await PostAsync(parentTokens.Access, RawMcp.CallTool("get_current_user"))).Json()!["result"]!["structuredContent"]!;

        Assert.That(organizer["email"]!.GetValue<string>(), Is.EqualTo(_organizer.Email));
        Assert.That(parent["email"]!.GetValue<string>(), Is.EqualTo(_parent.Email));
    }
}
