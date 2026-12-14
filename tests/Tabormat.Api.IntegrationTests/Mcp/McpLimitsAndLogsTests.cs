using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Api.Mcp;
using Tabormat.Infrastructure.Data;

namespace Tabormat.Api.IntegrationTests.Mcp;

/// <summary>
/// The limits of the sign-in endpoints (per client network) and of the MCP server (per grant), with limits low enough to reach, and what the logs of a whole
/// sign-in and a session of tool calls contain: none of the secrets of the flow (D-108).
/// </summary>
[TestFixture]
public class McpLimitsAndLogsTests
{
    private static Dictionary<string, string?> Limits(params (string Name, int Value)[] limits) =>
        limits.ToDictionary(l => $"Mcp:{l.Name}", l => (string?)l.Value.ToString());

    private static async Task AssertRateLimitedAsync(HttpResponseMessage response, string what)
    {
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.TooManyRequests), what);
        Assert.That(response.Headers.RetryAfter, Is.Not.Null, $"{what}: tells the client when to come back");
        Assert.That(response.Headers.RetryAfter!.Delta, Is.GreaterThan(TimeSpan.Zero), what);
        var body = (await response.Content.ReadFromJsonAsync<JsonObject>())!;
        Assert.That(body["error"]!.GetValue<string>(), Is.Not.Empty, what);
    }

    private static async Task<HttpResponseMessage> PostFormAsync(McpTestHost host, string path, string? ip = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = new FormUrlEncodedContent([new("grant_type", "refresh_token"), new("refresh_token", "tmatr_x"), new("client_id", "dcr_x"), new("token", "tmat_x")]),
        };
        if (ip is not null)
        {
            request.Headers.Add(TabormatApiFactory.ClientIpHeader, ip);
        }

        return await host.NoRedirect.SendAsync(request);
    }

    // --- the endpoints of the sign-in, per client network ---------------------------------------------------------------------

    [Test]
    public async Task TokenEndpoint_IsLimitedPerClientNetwork()
    {
        using var host = new McpTestHost(Limits(("TokenPermitLimit", 3)));

        for (var i = 0; i < 3; i++)
        {
            Assert.That((await PostFormAsync(host, "/oauth/token", "198.51.100.7")).StatusCode, Is.EqualTo(HttpStatusCode.BadRequest), $"request {i + 1} reaches the endpoint");
        }

        await AssertRateLimitedAsync(await PostFormAsync(host, "/oauth/token", "198.51.100.7"), "the fourth request of one network");
        Assert.That((await PostFormAsync(host, "/oauth/token", "203.0.113.9")).StatusCode, Is.EqualTo(HttpStatusCode.BadRequest), "another network is not affected");
        Assert.That((await PostFormAsync(host, "/oauth/revoke", "198.51.100.7")).StatusCode, Is.EqualTo(HttpStatusCode.OK), "and every endpoint has its own budget");
    }

    [Test]
    public async Task RegistrationEndpoint_IsLimitedPerClientNetwork()
    {
        using var host = new McpTestHost(Limits(("RegisterPermitLimit", 2)));
        async Task<HttpResponseMessage> Register(string ip)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/oauth/register")
            {
                Content = JsonContent.Create(new { redirect_uris = new[] { McpTestHost.LoopbackRedirect } }),
            };
            request.Headers.Add(TabormatApiFactory.ClientIpHeader, ip);
            return await host.NoRedirect.SendAsync(request);
        }

        Assert.That((await Register("198.51.100.7")).StatusCode, Is.EqualTo(HttpStatusCode.Created));
        Assert.That((await Register("198.51.100.7")).StatusCode, Is.EqualTo(HttpStatusCode.Created));
        await AssertRateLimitedAsync(await Register("198.51.100.7"), "the third registration of one network");
        Assert.That((await Register("203.0.113.9")).StatusCode, Is.EqualTo(HttpStatusCode.Created));
    }

    [Test]
    public async Task AuthorizationEndpoint_IsLimitedPerClientNetwork()
    {
        using var host = new McpTestHost(Limits(("AuthorizePermitLimit", 2)));
        var oauth = new OAuthClientHelper(host);
        var clientId = await oauth.RegisterAsync();
        async Task<HttpResponseMessage> Authorize(string ip)
        {
            var query = $"/oauth/authorize?response_type=code&client_id={clientId}&redirect_uri={Uri.EscapeDataString(oauth.RedirectUri)}"
                + $"&code_challenge={OAuthClientHelper.Challenge(OAuthClientHelper.NewVerifier())}&code_challenge_method=S256";
            using var request = new HttpRequestMessage(HttpMethod.Get, query);
            request.Headers.Add(TabormatApiFactory.ClientIpHeader, ip);
            return await host.NoRedirect.SendAsync(request);
        }

        Assert.That((await Authorize("198.51.100.7")).StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
        Assert.That((await Authorize("198.51.100.7")).StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
        await AssertRateLimitedAsync(await Authorize("198.51.100.7"), "the third authorization of one network");
        Assert.That((await Authorize("203.0.113.9")).StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
    }

    // --- the MCP server, per grant --------------------------------------------------------------------------------------------

    [Test]
    public async Task ReadBudget_IsPerGrant()
    {
        using var host = new McpTestHost(Limits(("ReadPermitLimit", 3)));
        var oauth = new OAuthClientHelper(host);
        var first = await oauth.ObtainTokensAsync(await host.Factory.RegisterOrganizerAsync());
        var second = await oauth.ObtainTokensAsync(await host.Factory.RegisterParentAsync());

        for (var i = 0; i < 3; i++)
        {
            Assert.That((await RawMcp.PostAsync(host.NoRedirect, first.Access, RawMcp.CallTool("get_current_user"))).Status, Is.EqualTo(HttpStatusCode.OK), $"call {i + 1}");
        }

        var refused = await RawMcp.PostAsync(host.NoRedirect, first.Access, RawMcp.CallTool("get_current_user"));
        await AssertRateLimitedAsync(refused.Message, "the fourth call of one grant");
        Assert.That(refused.Body, Does.Contain("příliš mnoho"), "the answer is in Czech and tells the user what happened");
        Assert.That((await RawMcp.PostAsync(host.NoRedirect, second.Access, RawMcp.CallTool("get_current_user"))).Status, Is.EqualTo(HttpStatusCode.OK),
            "a busy application of one user does not take the budget of another");
    }

    [Test]
    public async Task ARefusedBody_StillCostsAReadPermit()
    {
        using var host = new McpTestHost(Limits(("ReadPermitLimit", 3)));
        var oauth = new OAuthClientHelper(host);
        var tokens = await oauth.ObtainTokensAsync(await host.Factory.RegisterOrganizerAsync());

        // Garbage, a batch and a scalar are all answered 400 by the guard, and each of them has taken a permit before it was read.
        foreach (var body in new[] { "{not json", "[]", "42" })
        {
            Assert.That((await RawMcp.PostRawAsync(host.NoRedirect, tokens.Access, body)).Status, Is.EqualTo(HttpStatusCode.BadRequest), body);
        }

        await AssertRateLimitedAsync((await RawMcp.PostRawAsync(host.NoRedirect, tokens.Access, "{not json")).Message, "the fourth refused body of one grant");
    }

    [Test]
    public async Task AnOversizedBody_StillCostsAReadPermit()
    {
        using var host = new McpTestHost(Limits(("ReadPermitLimit", 2)));
        var oauth = new OAuthClientHelper(host);
        var tokens = await oauth.ObtainTokensAsync(await host.Factory.RegisterOrganizerAsync());
        var big = RawMcp.CallTool("get_current_user", new { pad = new string('x', 1_100_000) });

        Assert.That((await RawMcp.PostAsync(host.NoRedirect, tokens.Access, big)).Status, Is.EqualTo(HttpStatusCode.RequestEntityTooLarge));
        Assert.That((await RawMcp.PostAsync(host.NoRedirect, tokens.Access, big)).Status, Is.EqualTo(HttpStatusCode.RequestEntityTooLarge));
        await AssertRateLimitedAsync((await RawMcp.PostAsync(host.NoRedirect, tokens.Access, big)).Message, "the third oversized body of one grant");
    }

    [Test]
    public async Task WriteBudget_IsSeparateFromReading_AndIsSpentWhereTheCallRuns()
    {
        using var host = new McpTestHost(Limits(("ReadPermitLimit", 50), ("WritePermitLimit", 2)), McpHostExtensions.WithTestTools());
        var oauth = new OAuthClientHelper(host);
        var write = await oauth.ObtainTokensAsync(await host.Factory.RegisterOrganizerAsync());
        var text = McpTestText.Unique("budget");

        var first = await RawMcp.PostAsync(host.NoRedirect, write.Access, RawMcp.CallTool("test_write", new { text = text + "-1" }));
        var second = await RawMcp.PostAsync(host.NoRedirect, write.Access, RawMcp.CallTool("test_write", new { text = text + "-2" }));
        var third = await RawMcp.PostAsync(host.NoRedirect, write.Access, RawMcp.CallTool("test_write", new { text = text + "-3" }));
        var read = await RawMcp.PostAsync(host.NoRedirect, write.Access, RawMcp.CallTool("get_current_user"));

        Assert.That(first.Status, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(second.Status, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(first.Json()!["result"]!["isError"]?.GetValue<bool>() ?? false, Is.False);
        Assert.That(second.Json()!["result"]!["isError"]?.GetValue<bool>() ?? false, Is.False);

        // The budget is the call-tool filter of the SDK (McpWriteBudget): the refusal is the result of the call, a tool error the model reads, not an HTTP status.
        Assert.That(third.Status, Is.EqualTo(HttpStatusCode.OK), third.Body);
        var refusal = third.Json()!["result"]!;
        Assert.That(refusal["isError"]!.GetValue<bool>(), Is.True, "the third write of one grant is refused");
        Assert.That(refusal["content"]![0]!["text"]!.GetValue<string>(), Is.EqualTo(McpWriteBudget.RefusedText));
        Assert.That(TestWriteTools.Calls, Does.Not.Contain(text + "-3"), "a refused write did not run");
        Assert.That(TestWriteTools.Calls, Does.Contain(text + "-1").And.Contain(text + "-2"));
        Assert.That(read.Status, Is.EqualTo(HttpStatusCode.OK), "reading is not held back by the write budget");
        Assert.That(read.Json()!["result"]!["isError"]?.GetValue<bool>() ?? false, Is.False);
    }

    [Test]
    public async Task WriteBudget_IsPerGrant()
    {
        using var host = new McpTestHost(Limits(("ReadPermitLimit", 50), ("WritePermitLimit", 1)), McpHostExtensions.WithTestTools());
        var oauth = new OAuthClientHelper(host);
        var first = await oauth.ObtainTokensAsync(await host.Factory.RegisterOrganizerAsync());
        var second = await oauth.ObtainTokensAsync(await host.Factory.RegisterOrganizerAsync());
        var text = McpTestText.Unique("per-grant");

        var firstOk = await RawMcp.PostAsync(host.NoRedirect, first.Access, RawMcp.CallTool("test_write", new { text = text + "-a1" }));
        var firstRefused = await RawMcp.PostAsync(host.NoRedirect, first.Access, RawMcp.CallTool("test_write", new { text = text + "-a2" }));
        var secondOk = await RawMcp.PostAsync(host.NoRedirect, second.Access, RawMcp.CallTool("test_write", new { text = text + "-b1" }));

        Assert.That(firstOk.Json()!["result"]!["isError"]?.GetValue<bool>() ?? false, Is.False);
        Assert.That(firstRefused.Json()!["result"]!["isError"]!.GetValue<bool>(), Is.True);
        Assert.That(secondOk.Json()!["result"]!["isError"]?.GetValue<bool>() ?? false, Is.False, "a busy application of one user does not take the write budget of another");
        Assert.That(TestWriteTools.Calls.Where(c => c.StartsWith(text, StringComparison.Ordinal)), Is.EquivalentTo(new[] { text + "-a1", text + "-b1" }));
    }

    [Test]
    public async Task RefusedWrites_OfAReadGrant_DoNotSpendTheWriteBudget()
    {
        // A batch of writes is refused as a whole by the guard (McpGuardMiddlewareTests, McpServerTests), so nothing in it can run uncounted. What is left to
        // prove here is the other side: a call the scope refuses costs the grant nothing, so the single permit of its minute is still there afterwards.
        using var host = new McpTestHost(Limits(("ReadPermitLimit", 50), ("WritePermitLimit", 1)), McpHostExtensions.WithTestTools());
        var oauth = new OAuthClientHelper(host);
        var user = await host.Factory.RegisterOrganizerAsync();
        var read = await oauth.ObtainTokensAsync(user, "read");
        var text = McpTestText.Unique("refused-read");

        for (var i = 0; i < 4; i++)
        {
            var reply = await RawMcp.PostAsync(host.NoRedirect, read.Access, RawMcp.CallTool("test_write", new { text }));
            Assert.That(reply.Status, Is.EqualTo(HttpStatusCode.Forbidden), $"attempt {i + 1} is a 403, never a 429");
        }

        await using var scope = host.Services.CreateAsyncScope();
        var grantId = await scope.ServiceProvider.GetRequiredService<TabormatDbContext>().McpGrants.Where(g => g.UserId == user.UserId).Select(g => g.Id).SingleAsync();
        Assert.That(host.Services.GetRequiredService<McpRateLimiter>().TryAcquireWrite(grantId, out _), Is.True, "the only write permit of the minute is untouched");
        Assert.That(TestWriteTools.Calls, Does.Not.Contain(text));
    }

    // --- logs -----------------------------------------------------------------------------------------------------------------

    [Test]
    public async Task TheLogs_OfAWholeSignInAndASessionOfCalls_HoldNoSecretOfTheFlow()
    {
        var sink = new CapturingSink();
        using var host = new McpTestHost(services: McpHostExtensions.WithTestTools(sink));
        var oauth = new OAuthClientHelper(host);
        var user = await host.Factory.RegisterOrganizerAsync();
        var secrets = new Dictionary<string, string>();

        // The flow by hand, keeping every value that must never be written down.
        var clientId = await oauth.RegisterAsync();
        var verifier = OAuthClientHelper.NewVerifier();
        var requestId = OAuthClientHelper.RequestIdOf(await oauth.AuthorizeAsync(clientId, verifier));
        secrets["request id"] = requestId;
        secrets["code verifier"] = verifier;
        var approved = await OAuthClientHelper.ApproveAsync(user, requestId);
        var code = System.Web.HttpUtility.ParseQueryString((await OAuthClientHelper.RedirectOf(approved)).Query)["code"]!;
        secrets["code"] = code;
        var wrong = await oauth.ExchangeAsync(new OAuthClientHelper.Authorized(clientId, code, verifier), verifier: OAuthClientHelper.NewVerifier());
        Assert.That(wrong.Status, Is.EqualTo(HttpStatusCode.BadRequest));
        var (status, tokens) = await oauth.ExchangeAsync(new OAuthClientHelper.Authorized(clientId, code, verifier));
        Assert.That(status, Is.EqualTo(HttpStatusCode.OK));
        secrets["access token"] = tokens["access_token"]!.GetValue<string>();
        secrets["refresh token"] = tokens["refresh_token"]!.GetValue<string>();
        var (_, rotated) = await oauth.RefreshAsync(secrets["refresh token"], clientId);
        secrets["rotated access token"] = rotated["access_token"]!.GetValue<string>();
        secrets["rotated refresh token"] = rotated["refresh_token"]!.GetValue<string>();
        await oauth.RefreshAsync(secrets["refresh token"], clientId); // reuse: the grant is revoked and says so in the log
        var again = await oauth.GetCodeAsync(user);
        var (_, fresh) = await oauth.ExchangeAsync(again);
        secrets["fresh access token"] = fresh["access_token"]!.GetValue<string>();

        // The session: arguments of calls, a token that does not exist, a refused write.
        var argument = McpTestText.Unique("ARGUMENT");
        await RawMcp.PostAsync(host.NoRedirect, secrets["fresh access token"], RawMcp.CallTool("test_write", new { text = argument }));
        await RawMcp.PostAsync(host.NoRedirect, secrets["fresh access token"], RawMcp.CallTool("get_current_user", new { note = argument }));
        var probe = "tmat_" + new string('b', 43);
        await RawMcp.PostAsync(host.NoRedirect, probe, RawMcp.Rpc("tools/list"));
        secrets["arguments of a call"] = argument;
        secrets["a token somebody tried"] = probe;

        var texts = sink.Texts().ToList();
        Assert.That(texts, Has.Count.GreaterThan(20), "the host did log the flow: a sink that saw nothing would prove nothing");
        Assert.That(texts.Any(t => t.Contains("/api/oauth/requests/{redacted}/approve", StringComparison.Ordinal)), Is.True,
            "the request log has the path of the consent call, with the id redacted");
        Assert.That(texts.Any(t => t.Contains("OAuth consent", StringComparison.Ordinal)), Is.True, "the consent is logged by the server itself");
        foreach (var (name, value) in secrets)
        {
            Assert.That(texts.Where(t => t.Contains(value, StringComparison.Ordinal)), Is.Empty, $"the log holds the {name}");
        }

        Assert.That(texts.Where(t => t.Contains("tmat_", StringComparison.Ordinal) || t.Contains("tmatr_", StringComparison.Ordinal) || t.Contains("tmatc_", StringComparison.Ordinal)), Is.Empty,
            "no value shaped like a token of the server appears in a log at all");
    }
}
