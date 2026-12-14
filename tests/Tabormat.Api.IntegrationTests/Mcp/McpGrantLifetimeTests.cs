using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Data;
using Tabormat.Shared.DTOs;

namespace Tabormat.Api.IntegrationTests.Mcp;

/// <summary>
/// A connection of an AI application ends 180 days after the consent, however busily it is used (D-119, B-347 b): the refresh keeps it alive past the 30 idle
/// days, but not past the absolute end, no token outlives it and the application has to be connected again. The clock of the host is moved, the tokens and the
/// endpoints are the real ones.
/// </summary>
[TestFixture]
public class McpGrantLifetimeTests
{
    private McpTestHost _host = null!;
    private OAuthClientHelper _oauth = null!;

    [SetUp]
    public void SetUp()
    {
        _host = new McpTestHost();
        _oauth = new OAuthClientHelper(_host);
    }

    [TearDown]
    public void TearDown() => _host.Dispose();

    private async Task<HttpStatusCode> McpStatusAsync(string token) =>
        (await RawMcp.PostAsync(_host.NoRedirect, token, RawMcp.CallTool("get_current_user"))).Status;

    private static async Task<List<McpGrantResponse>> GrantsOfAsync(ApiSession user) =>
        (await user.Client.GetFromJsonAsync<List<McpGrantResponse>>("/api/mcp/grants"))!;

    private async Task<(string Access, string Refresh, string ClientId, DateTime ConsentedAt)> ConnectAsync(ApiSession user)
    {
        var code = await _oauth.GetCodeAsync(user);
        var consentedAt = _host.Time.GetUtcNow().UtcDateTime;
        var (status, body) = await _oauth.ExchangeAsync(code);
        Assert.That(status, Is.EqualTo(HttpStatusCode.OK), body.ToJsonString());
        return (body["access_token"]!.GetValue<string>(), body["refresh_token"]!.GetValue<string>(), code.ClientId, consentedAt);
    }

    private async Task<(string Access, string Refresh, int ExpiresIn)> RefreshOkAsync(string refresh, string clientId)
    {
        var (status, body) = await _oauth.RefreshAsync(refresh, clientId);
        Assert.That(status, Is.EqualTo(HttpStatusCode.OK), body.ToJsonString());
        return (body["access_token"]!.GetValue<string>(), body["refresh_token"]!.GetValue<string>(), body["expires_in"]!.GetValue<int>());
    }

    // A client that uses the connection every 25 days is never idle, and still the connection ends on the 180th day after the consent.
    [Test]
    public async Task AConnectionThatIsUsedAllTheTime_EndsOnTheOneHundredEightiethDay_AndItsLastTokensEndWithIt()
    {
        var user = await _host.Factory.RegisterOrganizerAsync();
        var (access, refresh, clientId, consentedAt) = await ConnectAsync(user);
        var end = consentedAt.AddDays(180);

        for (var i = 0; i < 6; i++)
        {
            _host.Time.Advance(TimeSpan.FromDays(25));
            (access, refresh, var expiresIn) = await RefreshOkAsync(refresh, clientId);
            Assert.That(expiresIn, Is.EqualTo(3600), "far from the end the access token lives its normal hour");
        }

        Assert.That(await McpStatusAsync(access), Is.EqualTo(HttpStatusCode.OK), "day 150, in use for five months");
        var listed = (await GrantsOfAsync(user)).Single();
        Assert.That(listed.ValidUntil, Is.EqualTo(end).Within(TimeSpan.FromSeconds(2)), "the list says when the connection ends");

        // Ten minutes before the end: still alive, but the tokens it issues are cut short.
        _host.Time.Advance(end - _host.Time.GetUtcNow().UtcDateTime - TimeSpan.FromMinutes(10));
        (access, refresh, var lastExpiresIn) = await RefreshOkAsync(refresh, clientId);
        Assert.That(lastExpiresIn, Is.InRange(595, 600), "expires_in is what is left of the connection, not a full hour");
        Assert.That(await McpStatusAsync(access), Is.EqualTo(HttpStatusCode.OK));

        _host.Time.Advance(TimeSpan.FromMinutes(11));
        Assert.That(await McpStatusAsync(access), Is.EqualTo(HttpStatusCode.Unauthorized), "no token outlives the end of the connection");
        var (status, body) = await _oauth.RefreshAsync(refresh, clientId);
        Assert.That(status, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(OAuthClientHelper.ErrorOf(body), Is.EqualTo("invalid_grant"));
        Assert.That(await GrantsOfAsync(user), Is.Empty, "a connection that has ended is not listed");
    }

    // The tokens of a grant are capped when they are issued; the end is also checked on its own, so a token that was issued without the cap (or a grant whose
    // consent is older than its tokens say) cannot carry a connection past it.
    [Test]
    public async Task TheEndOfTheConnection_IsCheckedOnItsOwn_NotOnlyThroughTheExpiryOfTheTokens()
    {
        var user = await _host.Factory.RegisterOrganizerAsync();
        var (access, refresh, clientId, _) = await ConnectAsync(user);
        Assert.That(await McpStatusAsync(access), Is.EqualTo(HttpStatusCode.OK));

        await using (var scope = _host.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<TabormatDbContext>();
            var now = _host.Time.GetUtcNow().UtcDateTime;
            // The consent is 181 days old, the grant was used a moment ago (so it is not idle) and its tokens are untouched.
            await db.McpGrants.Where(g => g.UserId == user.UserId)
                .ExecuteUpdateAsync(s => s.SetProperty(g => g.CreatedAt, now.AddDays(-181)).SetProperty(g => g.LastUsedAt, now));
        }

        Assert.That(await McpStatusAsync(access), Is.EqualTo(HttpStatusCode.Unauthorized), "the access token is refused although it has not expired");
        var (status, body) = await _oauth.RefreshAsync(refresh, clientId);
        Assert.That(status, Is.EqualTo(HttpStatusCode.BadRequest), "the refresh token is refused although it has not expired");
        Assert.That(OAuthClientHelper.ErrorOf(body), Is.EqualTo("invalid_grant"));
        Assert.That(await GrantsOfAsync(user), Is.Empty);
    }

    [Test]
    public async Task AConnectionJustInsideItsEnd_StillWorks()
    {
        var user = await _host.Factory.RegisterOrganizerAsync();
        var (access, _, _, _) = await ConnectAsync(user);

        await using (var scope = _host.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<TabormatDbContext>();
            var now = _host.Time.GetUtcNow().UtcDateTime;
            await db.McpGrants.Where(g => g.UserId == user.UserId)
                .ExecuteUpdateAsync(s => s.SetProperty(g => g.CreatedAt, now.AddDays(-179)).SetProperty(g => g.LastUsedAt, now));
        }

        Assert.That(await McpStatusAsync(access), Is.EqualTo(HttpStatusCode.OK));
        Assert.That(await GrantsOfAsync(user), Has.Count.EqualTo(1));
    }

    // Connecting the same application again is a new consent and a new 180 days: the old grant is replaced, the new one starts its own life.
    [Test]
    public async Task AFreshConsent_StartsANewLifetime()
    {
        var user = await _host.Factory.RegisterOrganizerAsync();
        var clientId = await _oauth.RegisterAsync();
        var first = await _oauth.GetCodeAsync(user, clientId: clientId);
        await _oauth.ExchangeAsync(first);
        _host.Time.Advance(TimeSpan.FromDays(100));
        var secondConsentAt = _host.Time.GetUtcNow().UtcDateTime;
        var second = await _oauth.GetCodeAsync(user, clientId: clientId);
        var (status, _) = await _oauth.ExchangeAsync(second);

        Assert.That(status, Is.EqualTo(HttpStatusCode.OK));
        var listed = (await GrantsOfAsync(user)).Single();
        Assert.That(listed.ValidUntil, Is.EqualTo(secondConsentAt.AddDays(180)).Within(TimeSpan.FromSeconds(2)));
    }
}
