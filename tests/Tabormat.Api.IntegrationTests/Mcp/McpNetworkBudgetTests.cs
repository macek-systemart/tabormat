using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Settings;
using Tabormat.Infrastructure.Data;

namespace Tabormat.Api.IntegrationTests.Mcp;

/// <summary>
/// What one network may do to the OAuth server and the MCP endpoint (D-112), with budgets small enough to reach: new clients per hour (registration and the first
/// sight of a metadata document, which is charged before the fetch), authorization requests left open, tokens that do not exist; the higher budget of the
/// networks of a vendor; and the table of clients that makes room instead of closing for good. The clock is the test's; a network is the address the test
/// gives the host (<see cref="TabormatApiFactory.ClientIpHeader"/>).
/// </summary>
[TestFixture]
public class McpNetworkBudgetTests
{
    private const string NetA = "198.51.100.7";
    private const string NetB = "203.0.113.9";

    /// <summary>The callback of Claude, on the default allowlist of redirect addresses.</summary>
    private const string ClaudeCallback = "https://claude.ai/api/mcp/auth_callback";

    private static Dictionary<string, string?> Limits(params (string Name, int Value)[] limits) =>
        limits.ToDictionary(l => $"Mcp:{l.Name}", l => (string?)l.Value.ToString());

    private static string ProbeToken() => "tmat_" + WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));

    private static Task<RawMcp.Reply> CallAsync(McpTestHost host, string token, string ip) =>
        RawMcp.PostAsync(host.NoRedirect, token, RawMcp.Rpc("tools/list"), request => request.Headers.Add(TabormatApiFactory.ClientIpHeader, ip));

    private static async Task<T> WithDbAsync<T>(McpTestHost host, Func<TabormatDbContext, Task<T>> action)
    {
        await using var scope = host.Services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<TabormatDbContext>());
    }

    private static string MetadataUrl() => $"https://client-{Guid.NewGuid():N}.example/m.json";

    private static void Serve(McpTestHost host, string url) =>
        host.Metadata.Documents[url] = ("application/json", () =>
            $$"""{"client_id":"{{url}}","client_name":"CIMD client","redirect_uris":["{{McpTestHost.LoopbackRedirect}}"],"token_endpoint_auth_method":"none"}""");

    // --- new clients ----------------------------------------------------------------------------------------------------------

    [Test]
    public async Task Registration_NewClientsOfOneNetwork_AreLimitedPerHour()
    {
        using var host = new McpTestHost(Limits(("NewClientsPerNetworkPerHour", 2)));
        var oauth = new OAuthClientHelper(host);

        Assert.That((await oauth.RegisterRawAsync(ip: NetA)).StatusCode, Is.EqualTo(HttpStatusCode.Created));
        Assert.That((await oauth.RegisterRawAsync(ip: NetA)).StatusCode, Is.EqualTo(HttpStatusCode.Created));
        var marker = $"refused-{Guid.NewGuid():N}";
        var refused = await oauth.RegisterRawAsync(name: marker, ip: NetA);

        Assert.That(refused.StatusCode, Is.EqualTo(HttpStatusCode.TooManyRequests));
        Assert.That(refused.Headers.RetryAfter?.Delta, Is.GreaterThan(TimeSpan.Zero).And.LessThanOrEqualTo(TimeSpan.FromHours(1)), "it says when to come back");
        Assert.That((await refused.Content.ReadFromJsonAsync<JsonObject>())!["error"]!.GetValue<string>(), Is.EqualTo("rate_limited"));
        Assert.That(await WithDbAsync(host, db => db.OAuthClients.AnyAsync(c => c.Name == marker)), Is.False, "a refused registration leaves nothing behind");
        Assert.That((await oauth.RegisterRawAsync(ip: NetB)).StatusCode, Is.EqualTo(HttpStatusCode.Created), "another network is not affected");

        host.Time.Advance(TimeSpan.FromMinutes(61));
        Assert.That((await oauth.RegisterRawAsync(ip: NetA)).StatusCode, Is.EqualTo(HttpStatusCode.Created), "the hour is over");
    }

    [Test]
    public async Task Registration_ANetworkOfAVendor_GetsTheFactorTimesTheBudget()
    {
        var config = Limits(("NewClientsPerNetworkPerHour", 2), ("TrustedNetworkFactor", 3));
        config["Mcp:TrustedNetworks:0"] = "198.51.100.0/24";
        using var host = new McpTestHost(config);
        var oauth = new OAuthClientHelper(host);

        for (var i = 0; i < 6; i++)
        {
            Assert.That((await oauth.RegisterRawAsync(ip: NetA)).StatusCode, Is.EqualTo(HttpStatusCode.Created), $"registration {i + 1} of the trusted network");
        }

        Assert.That((await oauth.RegisterRawAsync(ip: NetA)).StatusCode, Is.EqualTo(HttpStatusCode.TooManyRequests), "three times two, and no more");
        Assert.That((await oauth.RegisterRawAsync(ip: NetB)).StatusCode, Is.EqualTo(HttpStatusCode.Created));
        Assert.That((await oauth.RegisterRawAsync(ip: NetB)).StatusCode, Is.EqualTo(HttpStatusCode.Created));
        Assert.That((await oauth.RegisterRawAsync(ip: NetB)).StatusCode, Is.EqualTo(HttpStatusCode.TooManyRequests), "a network that is not listed has the plain budget");
    }

    [Test]
    public async Task Cimd_TheFirstSightOfAClient_IsChargedToTheNetworkBeforeAnythingIsFetched()
    {
        using var host = new McpTestHost(Limits(("NewClientsPerNetworkPerHour", 2)));
        var oauth = new OAuthClientHelper(host);
        var first = MetadataUrl();
        var second = MetadataUrl();
        var third = MetadataUrl();
        foreach (var url in new[] { first, second, third })
        {
            Serve(host, url);
        }

        Assert.That((await oauth.AuthorizeAsync(first, OAuthClientHelper.NewVerifier(), ip: NetA)).StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
        Assert.That((await oauth.AuthorizeAsync(second, OAuthClientHelper.NewVerifier(), ip: NetA)).StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
        Assert.That((await oauth.AuthorizeAsync(first, OAuthClientHelper.NewVerifier(), ip: NetA)).StatusCode, Is.EqualTo(HttpStatusCode.Redirect),
            "a client that is already known costs the network nothing");
        Assert.That(host.Metadata.Requests.Count(u => u.ToString() == first), Is.EqualTo(1), "and nothing is fetched for it");

        Assert.That((await oauth.AuthorizeAsync(third, OAuthClientHelper.NewVerifier(), ip: NetA)).StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(host.Metadata.Requests.Any(u => u.ToString() == third), Is.False, "a network over its budget does not get the server to make a request for it");
        Assert.That((await oauth.AuthorizeAsync(third, OAuthClientHelper.NewVerifier(), ip: NetB)).StatusCode, Is.EqualTo(HttpStatusCode.Redirect), "another network does");
    }

    // A refresh of a known client is not charged to the network of the caller: a network that used up its budget would otherwise keep the copy of a document the
    // vendor has changed (here the redirect address) in force for the week of the tolerance.
    [Test]
    public async Task Cimd_ARefreshOfANetworkOverItsBudget_DownloadsTheDocument_SoTheOlderCopyDoesNotOutliveAChange()
    {
        using var host = new McpTestHost(Limits(("NewClientsPerNetworkPerHour", 2)));
        var oauth = new OAuthClientHelper(host);
        var url = MetadataUrl();
        Serve(host, url);
        Assert.That((await oauth.AuthorizeAsync(url, OAuthClientHelper.NewVerifier(), ip: NetA)).StatusCode, Is.EqualTo(HttpStatusCode.Redirect));

        host.Time.Advance(TimeSpan.FromHours(25));
        Assert.That((await oauth.RegisterRawAsync(ip: NetA)).StatusCode, Is.EqualTo(HttpStatusCode.Created));
        Assert.That((await oauth.RegisterRawAsync(ip: NetA)).StatusCode, Is.EqualTo(HttpStatusCode.Created));
        Assert.That((await oauth.RegisterRawAsync(ip: NetA)).StatusCode, Is.EqualTo(HttpStatusCode.TooManyRequests), "the network has used up its budget");
        host.Metadata.Documents[url] = ("application/json", () =>
            $$"""{"client_id":"{{url}}","client_name":"CIMD client","redirect_uris":["{{ClaudeCallback}}"],"token_endpoint_auth_method":"none"}""");

        var withTheOldAddress = await oauth.AuthorizeAsync(url, OAuthClientHelper.NewVerifier(), ip: NetA);
        var withTheNewAddress = await oauth.AuthorizeAsync(url, OAuthClientHelper.NewVerifier(), redirectUri: ClaudeCallback, ip: NetA);

        Assert.Multiple(() =>
        {
            Assert.That(withTheOldAddress.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest), "the redirect address the vendor removed is not used any more");
            Assert.That(withTheNewAddress.StatusCode, Is.EqualTo(HttpStatusCode.Redirect), "the new document serves");
            Assert.That(host.Metadata.Requests.Count(u => u.ToString() == url), Is.EqualTo(2), "downloaded once at first sight and once for the refresh");
        });
    }

    // --- authorization requests left open -------------------------------------------------------------------------------------

    [Test]
    public async Task Authorize_RequestsLeftOpenByOneNetwork_AreCapped_AndTheCapEndsWithTheirLifetime()
    {
        using var host = new McpTestHost(Limits(("OpenRequestsPerNetwork", 2)));
        var oauth = new OAuthClientHelper(host);
        var clientId = await oauth.RegisterAsync();

        OAuthClientHelper.RequestIdOf(await oauth.AuthorizeAsync(clientId, OAuthClientHelper.NewVerifier(), ip: NetA));
        OAuthClientHelper.RequestIdOf(await oauth.AuthorizeAsync(clientId, OAuthClientHelper.NewVerifier(), ip: NetA));
        var refused = await oauth.AuthorizeAsync(clientId, OAuthClientHelper.NewVerifier(), ip: NetA);

        Assert.That(refused.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
        var location = refused.Headers.Location!;
        Assert.That(location.ToString(), Does.StartWith(oauth.RedirectUri), "the client is told, at its own address: the request was valid, the server is busy with this network");
        var query = System.Web.HttpUtility.ParseQueryString(location.Query);
        Assert.That(query["error"], Is.EqualTo("temporarily_unavailable"));
        Assert.That(query["state"], Is.EqualTo("st1"));
        Assert.That(query["iss"], Is.EqualTo(McpTestHost.Api));
        Assert.That(location.ToString(), Does.Not.Contain(McpTestHost.ConsentPage), "no consent page, no stored request");

        OAuthClientHelper.RequestIdOf(await oauth.AuthorizeAsync(clientId, OAuthClientHelper.NewVerifier(), ip: NetB));
        host.Time.Advance(TimeSpan.FromMinutes(11));
        OAuthClientHelper.RequestIdOf(await oauth.AuthorizeAsync(clientId, OAuthClientHelper.NewVerifier(), ip: NetA));
    }

    [Test]
    public async Task Authorize_ARequestThatFailsItsChecks_DoesNotSpendTheBudgetOfOpenRequests()
    {
        using var host = new McpTestHost(Limits(("OpenRequestsPerNetwork", 1)));
        var oauth = new OAuthClientHelper(host);
        var clientId = await oauth.RegisterAsync();

        for (var i = 0; i < 3; i++)
        {
            var wrong = await oauth.AuthorizeAsync(clientId, OAuthClientHelper.NewVerifier(), method: "plain", ip: NetA);
            Assert.That(wrong.Headers.Location?.ToString() ?? "", Does.Not.Contain(McpTestHost.ConsentPage), $"attempt {i + 1} is not a consent");
        }

        OAuthClientHelper.RequestIdOf(await oauth.AuthorizeAsync(clientId, OAuthClientHelper.NewVerifier(), ip: NetA));
    }

    // --- tokens that do not exist ---------------------------------------------------------------------------------------------

    [Test]
    public async Task Mcp_TokensThatDoNotExist_AreChargedToTheNetwork_AndAValidTokenIsNeverTouchedByIt()
    {
        using var host = new McpTestHost(Limits(("FailedAuthPerNetworkPerMinute", 3)));
        var oauth = new OAuthClientHelper(host);
        var tokens = await oauth.ObtainTokensAsync(await host.Factory.RegisterOrganizerAsync());

        for (var i = 0; i < 3; i++)
        {
            Assert.That((await CallAsync(host, ProbeToken(), NetA)).Status, Is.EqualTo(HttpStatusCode.Unauthorized), $"guess {i + 1}");
        }

        var limited = await CallAsync(host, ProbeToken(), NetA);
        Assert.That(limited.Status, Is.EqualTo(HttpStatusCode.TooManyRequests));
        Assert.That(limited.Message.Headers.RetryAfter?.Delta, Is.GreaterThan(TimeSpan.Zero).And.LessThanOrEqualTo(TimeSpan.FromMinutes(1)));
        Assert.That(limited.Json()!["error"]!.GetValue<string>(), Is.EqualTo("rate_limited"));
        Assert.That((await CallAsync(host, tokens.Access, NetA)).Status, Is.EqualTo(HttpStatusCode.OK), "the budget is spent, and a token that works still works");
        Assert.That((await CallAsync(host, ProbeToken(), NetB)).Status, Is.EqualTo(HttpStatusCode.Unauthorized), "another network is not affected");

        host.Time.Advance(TimeSpan.FromSeconds(61));
        Assert.That((await CallAsync(host, ProbeToken(), NetA)).Status, Is.EqualTo(HttpStatusCode.Unauthorized), "the minute is over");
    }

    [Test]
    public async Task Mcp_ExpiredAndRevokedTokens_AreNotCounted_BecauseTheyAreRoutine()
    {
        using var host = new McpTestHost(Limits(("FailedAuthPerNetworkPerMinute", 3)));
        var oauth = new OAuthClientHelper(host);
        var user = await host.Factory.RegisterOrganizerAsync();
        var expiring = await oauth.ObtainTokensAsync(user);
        host.Time.Advance(TimeSpan.FromMinutes(61));
        var revoked = await oauth.ObtainTokensAsync(user);
        var grantId = await WithDbAsync(host, db => db.McpGrants.Where(g => g.UserId == user.UserId && g.RevokedAt == null).OrderByDescending(g => g.CreatedAt).Select(g => g.Id).FirstAsync());
        Assert.That((await user.Client.DeleteAsync($"/api/mcp/grants/{grantId}")).StatusCode, Is.EqualTo(HttpStatusCode.NoContent));

        for (var i = 0; i < 5; i++)
        {
            Assert.That((await CallAsync(host, expiring.Access, NetA)).Status, Is.EqualTo(HttpStatusCode.Unauthorized), $"expired, call {i + 1}");
            Assert.That((await CallAsync(host, revoked.Access, NetA)).Status, Is.EqualTo(HttpStatusCode.Unauthorized), $"revoked, call {i + 1}");
        }

        for (var i = 0; i < 3; i++)
        {
            Assert.That((await CallAsync(host, ProbeToken(), NetA)).Status, Is.EqualTo(HttpStatusCode.Unauthorized), $"the budget was untouched: guess {i + 1}");
        }

        Assert.That((await CallAsync(host, ProbeToken(), NetA)).Status, Is.EqualTo(HttpStatusCode.TooManyRequests));
    }

    [Test]
    public async Task Mcp_ATokenThatRetentionHasDeleted_IsAnUnknownOne_AndIsCounted()
    {
        using var host = new McpTestHost(Limits(("FailedAuthPerNetworkPerMinute", 2)));
        var oauth = new OAuthClientHelper(host);
        var tokens = await oauth.ObtainTokensAsync(await host.Factory.RegisterOrganizerAsync());
        host.Time.Advance(TimeSpan.FromDays(2));
        await using (var scope = host.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<IDataRetentionService>().PurgeExpiredAsync();
        }

        Assert.That((await CallAsync(host, tokens.Access, NetA)).Status, Is.EqualTo(HttpStatusCode.Unauthorized));
        Assert.That((await CallAsync(host, tokens.Access, NetA)).Status, Is.EqualTo(HttpStatusCode.Unauthorized));
        Assert.That((await CallAsync(host, tokens.Access, NetA)).Status, Is.EqualTo(HttpStatusCode.TooManyRequests), "nothing tells it from a guess any more");
    }

    [Test]
    public async Task Mcp_ATokenOfTheWrongShape_CostsNothing()
    {
        using var host = new McpTestHost(Limits(("FailedAuthPerNetworkPerMinute", 1)));

        for (var i = 0; i < 5; i++)
        {
            Assert.That((await CallAsync(host, "not-a-token-" + i, NetA)).Status, Is.EqualTo(HttpStatusCode.Unauthorized), "no lookup was made, so nothing is charged");
        }

        Assert.That((await CallAsync(host, ProbeToken(), NetA)).Status, Is.EqualTo(HttpStatusCode.Unauthorized), "the one guess of the budget");
        Assert.That((await CallAsync(host, ProbeToken(), NetA)).Status, Is.EqualTo(HttpStatusCode.TooManyRequests));
    }

    // --- the table of clients -------------------------------------------------------------------------------------------------

    [Test]
    public async Task ClientTable_AtItsCap_MakesRoomForTheNewClient_AndSparesWhoIsConnectedOrIsAboutToBe()
    {
        using var host = new McpTestHost();
        var oauth = new OAuthClientHelper(host);
        var user = await host.Factory.RegisterOrganizerAsync();
        var connected = (await oauth.GetCodeAsync(user)).ClientId;
        var undecided = await oauth.RegisterAsync();
        OAuthClientHelper.RequestIdOf(await oauth.AuthorizeAsync(undecided, OAuthClientHelper.NewVerifier()));
        var idle = new List<string>();
        for (var i = 0; i < 3; i++)
        {
            idle.Add(await oauth.RegisterAsync());
        }

        host.Time.Advance(TimeSpan.FromMinutes(2));
        var before = await WithDbAsync(host, db => db.OAuthClients.AsNoTracking().Select(c => new { c.ClientId, c.CreatedAt }).ToListAsync());
        host.Services.GetRequiredService<IOptions<McpSettings>>().Value.MaxClients = before.Count;

        var fresh = await oauth.RegisterAsync();

        var after = await WithDbAsync(host, db => db.OAuthClients.AsNoTracking().Select(c => c.ClientId).ToListAsync());
        var evicted = before.Select(c => c.ClientId).Except(after).ToList();
        Assert.That(after, Has.Count.EqualTo(before.Count), "the table did not grow past its cap");
        Assert.That(after, Does.Contain(fresh));
        Assert.That(evicted, Has.Count.EqualTo(1), "exactly the room the new one needs");
        Assert.That(evicted, Does.Not.Contain(connected).And.Not.Contain(undecided), "a client with a connection or an open request is never the one that makes room");
        Assert.That(after, Does.Contain(connected).And.Contain(undecided));
        Assert.That(before.Single(c => c.ClientId == evicted[0]).CreatedAt, Is.LessThanOrEqualTo(before.Where(c => idle.Contains(c.ClientId)).Min(c => c.CreatedAt)),
            "the oldest of the clients nobody used goes first: none of the three registered here, a minute and more ago, is older");
    }

    [Test]
    public async Task ClientTable_ANewClientOfTheLastMinute_IsNotTheOneThatMakesRoom()
    {
        using var host = new McpTestHost();
        var oauth = new OAuthClientHelper(host);
        var young = await oauth.RegisterAsync();
        host.Time.Advance(TimeSpan.FromSeconds(20));
        var count = await WithDbAsync(host, db => db.OAuthClients.CountAsync());
        host.Services.GetRequiredService<IOptions<McpSettings>>().Value.MaxClients = count;

        await oauth.RegisterRawAsync();

        Assert.That(await WithDbAsync(host, db => db.OAuthClients.AnyAsync(c => c.ClientId == young)), Is.True, "a registration that is under a minute old is still being used by its owner");
    }
}
