using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Application.Interfaces;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Data;
using Tabormat.Infrastructure.Services;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests.Mcp;

/// <summary>
/// The retention of the sign-in rows of the MCP server (D-108): what the job deletes and when, from the real rows the real flow leaves. Every test has a
/// host and a clock of its own (the clock is moved by months); the rows of other tests in the shared database are not touched by the assertions (every row is
/// looked up by its own id).
/// </summary>
[TestFixture]
public class McpRetentionTests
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

    private async Task<T> WithDbAsync<T>(Func<TabormatDbContext, Task<T>> action)
    {
        await using var scope = _host.Services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<TabormatDbContext>());
    }

    private async Task PurgeAsync()
    {
        await using var scope = _host.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IDataRetentionService>().PurgeExpiredAsync();
    }

    private Task<bool> GrantExistsAsync(Guid id) => WithDbAsync(db => db.McpGrants.AnyAsync(g => g.Id == id));

    private Task<int> TokensOfAsync(Guid grantId) => WithDbAsync(db => db.McpTokens.CountAsync(t => t.GrantId == grantId));

    private Task<bool> ClientExistsAsync(string clientId) => WithDbAsync(db => db.OAuthClients.AnyAsync(c => c.ClientId == clientId));

    private async Task<Guid> GrantOfAsync(string clientId) => await WithDbAsync(db => db.McpGrants.Where(g => g.ClientId == clientId).Select(g => g.Id).SingleAsync());

    [Test]
    public async Task Purge_RemovesWhatHasExpired_AndKeepsWhatIsStillNeeded()
    {
        var live = await _host.Factory.RegisterOrganizerAsync();
        var disconnected = await _host.Factory.RegisterOrganizerAsync();
        var unused = await _oauth.RegisterAsync(name: "never used");
        var openRequestClient = await _oauth.RegisterAsync(name: "left at the consent page");

        var liveCode = await _oauth.GetCodeAsync(live);
        await _oauth.ExchangeAsync(liveCode);
        var liveGrant = await GrantOfAsync(liveCode.ClientId);
        var disconnectedCode = await _oauth.GetCodeAsync(disconnected);
        await _oauth.ExchangeAsync(disconnectedCode);
        var disconnectedGrant = await GrantOfAsync(disconnectedCode.ClientId);
        Assert.That((await disconnected.Client.DeleteAsync($"/api/mcp/grants/{disconnectedGrant}")).StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
        var pendingRequest = OAuthClientHelper.RequestIdOf(await _oauth.AuthorizeAsync(openRequestClient, OAuthClientHelper.NewVerifier()));
        var pendingHash = Tabormat.Application.Security.OAuthTokens.Hash(pendingRequest);

        // Half an hour on: a client nobody has consented to is still within its hour.
        _host.Time.Advance(TimeSpan.FromMinutes(30));
        await PurgeAsync();
        Assert.That(await ClientExistsAsync(unused), Is.True, "an unconsented client lives an hour");

        // Two hours on: the registration nobody consented to is gone, and so is the client of the request nobody decided, with the request (it expired after
        // ten minutes). What holds tokens is untouched: nothing of it is a day past its expiry.
        _host.Time.Advance(TimeSpan.FromHours(1.5));
        await PurgeAsync();
        Assert.That(await ClientExistsAsync(unused), Is.False);
        Assert.That(await ClientExistsAsync(openRequestClient), Is.False, "no grant and no open request");
        Assert.That(await WithDbAsync(db => db.OAuthAuthorizationRequests.AnyAsync(r => r.IdHash == pendingHash)), Is.False, "the expired request went with its client");
        Assert.That(await TokensOfAsync(liveGrant), Is.EqualTo(3), "the code, the access token and the refresh token are all still there");

        // Two days on: the code and the access token are a day past their expiry and gone, the refresh token stays.
        _host.Time.Advance(TimeSpan.FromDays(1.6));
        await PurgeAsync();
        Assert.That(await TokensOfAsync(liveGrant), Is.EqualTo(1), "only the refresh token is left");
        Assert.That(await ClientExistsAsync(liveCode.ClientId), Is.True, "a client with a grant is never removed");
        Assert.That(await GrantExistsAsync(liveGrant), Is.True);
        Assert.That(await GrantExistsAsync(disconnectedGrant), Is.True, "a revoked grant is kept for 30 days");

        // 32 days after: the revoked grant and its tokens are gone. The refresh token of the live grant is a day past its expiry, so it is gone too, and a grant
        // without a token is a dead one (nothing to refresh, nothing to disconnect): it goes, and the client nobody holds any more with it.
        _host.Time.Advance(TimeSpan.FromDays(30.5));
        await PurgeAsync();
        Assert.That(await GrantExistsAsync(disconnectedGrant), Is.False);
        Assert.That(await TokensOfAsync(disconnectedGrant), Is.Zero, "the tokens go with the grant");
        Assert.That(await TokensOfAsync(liveGrant), Is.Zero, "the refresh token of 30 days is a day past its expiry");
        Assert.That(await GrantExistsAsync(liveGrant), Is.False, "not revoked, but without a token that works it is dead");
        Assert.That(await ClientExistsAsync(liveCode.ClientId), Is.True, "a client that was used keeps its registration for 180 days after the last use, grant or not: users come back");

        // 150 days after that the client was last used 182 days ago: it goes, and the registration of another that was never used went long before.
        _host.Time.Advance(TimeSpan.FromDays(150));
        await PurgeAsync();
        Assert.That(await ClientExistsAsync(liveCode.ClientId), Is.False, "180 days without a use and without a connection");
    }

    [Test]
    public async Task Purge_AClientThatWasUsed_OutlivesItsLastGrantBy180DaysOfDisuse_AndNoLonger()
    {
        var user = await _host.Factory.RegisterOrganizerAsync();
        var code = await _oauth.GetCodeAsync(user);
        await _oauth.ExchangeAsync(code);
        var grant = await GrantOfAsync(code.ClientId);
        Assert.That((await user.Client.DeleteAsync($"/api/mcp/grants/{grant}")).StatusCode, Is.EqualTo(HttpStatusCode.NoContent));

        // The grant is kept 30 days for the record of the user, then it goes; the client that was used has no grant but is not an hour old garbage any more.
        _host.Time.Advance(TimeSpan.FromDays(31));
        await PurgeAsync();
        Assert.That(await GrantExistsAsync(grant), Is.False);
        Assert.That(await ClientExistsAsync(code.ClientId), Is.True, "used 31 days ago");

        _host.Time.Advance(TimeSpan.FromDays(148));
        await PurgeAsync();
        Assert.That(await ClientExistsAsync(code.ClientId), Is.True, "used 179 days ago");

        _host.Time.Advance(TimeSpan.FromDays(2));
        await PurgeAsync();
        Assert.That(await ClientExistsAsync(code.ClientId), Is.False, "used 181 days ago");
    }

    [Test]
    public async Task Purge_AClientThatWasNeverUsed_GoesAfterAnHour_EvenWhenItsConsentWasGiven()
    {
        var user = await _host.Factory.RegisterOrganizerAsync();
        var code = await _oauth.GetCodeAsync(user);
        var grant = await GrantOfAsync(code.ClientId);
        Assert.That((await user.Client.DeleteAsync($"/api/mcp/grants/{grant}")).StatusCode, Is.EqualTo(HttpStatusCode.NoContent));

        _host.Time.Advance(TimeSpan.FromDays(31));
        await PurgeAsync();

        Assert.That(await GrantExistsAsync(grant), Is.False);
        Assert.That(await ClientExistsAsync(code.ClientId), Is.False, "its code was never exchanged, so no application ever used the registration");
    }

    [Test]
    public async Task Purge_KeepsAClientWhoseConsentRequestIsStillOpen_HoweverOldItIs()
    {
        var clientId = await _oauth.RegisterAsync(name: "registered long ago");
        _host.Time.Advance(TimeSpan.FromHours(3));
        var requestId = OAuthClientHelper.RequestIdOf(await _oauth.AuthorizeAsync(clientId, OAuthClientHelper.NewVerifier()));

        await PurgeAsync();

        Assert.That(await ClientExistsAsync(clientId), Is.True, "deleting it would delete the request the user is looking at (cascade)");
        var user = await _host.Factory.RegisterOrganizerAsync();
        Assert.That((await OAuthClientHelper.ApproveAsync(user, requestId)).StatusCode, Is.EqualTo(HttpStatusCode.OK));
    }

    [Test]
    public async Task Purge_DeletesADeadGrantOfAConsentWhoseCodeWasNeverExchanged()
    {
        var user = await _host.Factory.RegisterOrganizerAsync();
        var code = await _oauth.GetCodeAsync(user);
        var grant = await GrantOfAsync(code.ClientId);

        _host.Time.Advance(TimeSpan.FromDays(1.1));
        await PurgeAsync();

        Assert.That(await TokensOfAsync(grant), Is.Zero, "the code expired after 60 seconds and a day later it is gone");
        Assert.That(await GrantExistsAsync(grant), Is.False, "a grant without a token is dead");
    }

    [Test]
    public async Task Purge_DeletesTheGrantsOfADeletedAccountAtOnce()
    {
        var parent = await _host.Factory.RegisterParentAsync();
        var code = await _oauth.GetCodeAsync(parent);
        await _oauth.ExchangeAsync(code);
        var grant = await GrantOfAsync(code.ClientId);
        await WithDbAsync(async db => await db.Users.Where(u => u.Id == parent.UserId).ExecuteUpdateAsync(s => s.SetProperty(u => u.DeletedAt, _host.Time.GetUtcNow().UtcDateTime)));

        await PurgeAsync();

        Assert.That(await GrantExistsAsync(grant), Is.False);
        Assert.That(await TokensOfAsync(grant), Is.Zero);
    }

    private Task AddLinkAsync(Guid grantId, Guid userId, string name, DateTime expiresAt) => WithDbAsync(async db =>
    {
        db.McpDocumentLinks.Add(new McpDocumentLink
        {
            Id = Guid.NewGuid(), TokenHash = Tabormat.Application.Security.OAuthTokens.Hash(name), GrantId = grantId, UserId = userId, Kind = McpDocumentKind.Invoice,
            TargetId = Guid.NewGuid(), CreatedAt = expiresAt.AddMinutes(-10), ExpiresAt = expiresAt,
        });
        await db.SaveChangesAsync();
        return 0;
    });

    private Task<bool> LinkExistsAsync(string name) =>
        WithDbAsync(db => db.McpDocumentLinks.AnyAsync(l => l.TokenHash == Tabormat.Application.Security.OAuthTokens.Hash(name)));

    [Test]
    public async Task Purge_RemovesTheLinksThatExpiredADayAgo_KeepsTheOthers_AndADeletedGrantTakesItsLinksWithIt()
    {
        var user = await _host.Factory.RegisterOrganizerAsync();
        var code = await _oauth.GetCodeAsync(user);
        await _oauth.ExchangeAsync(code);
        var grant = await GrantOfAsync(code.ClientId);
        var now = _host.Time.GetUtcNow().UtcDateTime;
        await AddLinkAsync(grant, user.UserId, "long-expired", now.AddDays(-2));
        await AddLinkAsync(grant, user.UserId, "just-expired", now.AddHours(-1));
        await AddLinkAsync(grant, user.UserId, "live", now.AddMinutes(10));

        await PurgeAsync();

        Assert.That(await LinkExistsAsync("long-expired"), Is.False, "a link a day past its expiry is an expired credential like a token");
        Assert.That(await LinkExistsAsync("just-expired"), Is.True, "the day of grace");
        Assert.That(await LinkExistsAsync("live"), Is.True);

        // The grant is revoked, and a link that is still live (a clock that has not got there) cannot hold the grant back: the delete cascades, without a foreign key error.
        await AddLinkAsync(grant, user.UserId, "outlives-the-grant", now.AddDays(90));
        Assert.That((await user.Client.DeleteAsync($"/api/mcp/grants/{grant}")).StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
        _host.Time.Advance(TimeSpan.FromDays(31));
        await PurgeAsync();

        Assert.That(await GrantExistsAsync(grant), Is.False);
        Assert.That(await LinkExistsAsync("outlives-the-grant"), Is.False, "the links of a grant go with it");
        Assert.That(await LinkExistsAsync("live"), Is.False);
    }
}
