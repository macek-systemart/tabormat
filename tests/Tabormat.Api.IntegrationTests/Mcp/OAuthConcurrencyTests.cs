using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Data;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests.Mcp;

/// <summary>
/// A code and a refresh token are single use, and "single" has to hold when two requests carry the same value at the same moment (a client that retries, or
/// a thief racing the client): the transition is one conditional <c>UPDATE</c> in the database, and only the request whose row count is 1 gets tokens (D-108).
/// The race is run many times, so that the two requests really overlap in some of the rounds; every round must have exactly one winner.
/// </summary>
[TestFixture]
public class OAuthConcurrencyTests
{
    private const int Rounds = 12;

    private McpTestHost _host = null!;
    private OAuthClientHelper _oauth = null!;
    private ApiSession _organizer = null!;

    [OneTimeSetUp]
    public async Task SetUp()
    {
        _host = new McpTestHost();
        _oauth = new OAuthClientHelper(_host);
        _organizer = await _host.Factory.RegisterOrganizerAsync();
    }

    [OneTimeTearDown]
    public void TearDown() => _host.Dispose();

    private async Task<T> WithDbAsync<T>(Func<TabormatDbContext, Task<T>> action)
    {
        await using var scope = _host.Services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<TabormatDbContext>());
    }

    [Test]
    public async Task TwoExchangesOfTheSameCode_ExactlyOneSucceeds()
    {
        for (var round = 1; round <= Rounds; round++)
        {
            var code = await _oauth.GetCodeAsync(_organizer);

            var results = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => Task.Run(() => _oauth.ExchangeAsync(code))));

            Assert.That(results.Count(r => r.Status == HttpStatusCode.OK), Is.EqualTo(1), $"round {round}: {string.Join(", ", results.Select(r => (int)r.Status))}");
            var loser = results.Single(r => r.Status != HttpStatusCode.OK);
            Assert.That(loser.Status, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(OAuthClientHelper.ErrorOf(loser.Body), Is.EqualTo("invalid_grant"));
            var accessTokens = await WithDbAsync(db => db.McpTokens.CountAsync(t => t.Grant.ClientId == code.ClientId && t.Type == McpTokenType.Access));
            Assert.That(accessTokens, Is.EqualTo(1), $"round {round}: the code produced one pair of tokens, not two");
        }
    }

    [Test]
    public async Task TwoRotationsOfTheSameRefreshToken_ExactlyOneSucceeds()
    {
        for (var round = 1; round <= Rounds; round++)
        {
            var code = await _oauth.GetCodeAsync(_organizer);
            var (_, tokens) = await _oauth.ExchangeAsync(code);
            var refresh = tokens["refresh_token"]!.GetValue<string>();

            var results = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => Task.Run(() => _oauth.RefreshAsync(refresh, code.ClientId))));

            Assert.That(results.Count(r => r.Status == HttpStatusCode.OK), Is.EqualTo(1), $"round {round}: {string.Join(", ", results.Select(r => (int)r.Status))}");
            Assert.That(OAuthClientHelper.ErrorOf(results.Single(r => r.Status != HttpStatusCode.OK).Body), Is.EqualTo("invalid_grant"));
            var liveRefreshTokens = await WithDbAsync(db => db.McpTokens.CountAsync(t =>
                t.Grant.ClientId == code.ClientId && t.Type == McpTokenType.Refresh && t.ConsumedAt == null));
            Assert.That(liveRefreshTokens, Is.LessThanOrEqualTo(1), $"round {round}: a rotation never leaves two refresh tokens usable");
        }
    }

    [Test]
    public async Task ManyParallelExchangesOfTheSameCode_StillOneWinner()
    {
        var code = await _oauth.GetCodeAsync(_organizer);

        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(() => _oauth.ExchangeAsync(code))));

        Assert.That(results.Count(r => r.Status == HttpStatusCode.OK), Is.EqualTo(1), string.Join(", ", results.Select(r => (int)r.Status)));
        Assert.That(results.Where(r => r.Status != HttpStatusCode.OK).Select(r => OAuthClientHelper.ErrorOf(r.Body)), Has.All.EqualTo("invalid_grant"));
    }

    [Test]
    public async Task TwoApprovalsOfTheSameRequest_ExactlyOneGetsACode()
    {
        for (var round = 1; round <= Rounds; round++)
        {
            var clientId = await _oauth.RegisterAsync();
            var requestId = OAuthClientHelper.RequestIdOf(await _oauth.AuthorizeAsync(clientId, OAuthClientHelper.NewVerifier()));

            var results = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => Task.Run(() => OAuthClientHelper.ApproveAsync(_organizer, requestId, "write"))));

            Assert.That(results.Count(r => r.StatusCode == HttpStatusCode.OK), Is.EqualTo(1), $"round {round}: {string.Join(", ", results.Select(r => (int)r.StatusCode))}");
            Assert.That(results.Single(r => r.StatusCode != HttpStatusCode.OK).StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            var codes = await WithDbAsync(db => db.McpTokens.CountAsync(t => t.Grant.ClientId == clientId && t.Type == McpTokenType.Code));
            Assert.That(codes, Is.EqualTo(1), $"round {round}: one request, one code");
        }
    }
}
