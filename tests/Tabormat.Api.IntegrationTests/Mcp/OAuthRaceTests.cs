using System.Data.Common;
using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Data;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests.Mcp;

/// <summary>
/// A race between two commands of two requests, arranged instead of hoped for: the first command that matches <c>hold</c> is held until the second request has
/// reached <c>release</c>. A test that fires two requests at once and expects one winner passes for a server that is wrong whenever the two do not overlap; with
/// this the overlap is the setup, and the assertions about the outcome are not luck (D-112).
/// </summary>
public sealed class CommandRace(Func<string, bool> hold, Func<string, bool> release, bool releaseWhenExecuted) : DbCommandInterceptor
{
    private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _held;
    private int _releases;

    /// <summary>Armed by the test once the setup is done: the commands of the setup are not part of the race.</summary>
    public volatile bool Armed;

    /// <summary>How many commands matched <c>release</c> while armed: the proof that the second request really got where the first was waiting for it.</summary>
    public int Releases => Volatile.Read(ref _releases);

    /// <summary>The first command was held and the second request released it (a race that never overlapped would have timed out instead).</summary>
    public bool Overlapped => _released.Task.IsCompletedSuccessfully;

    private void Observe(DbCommand command, bool executed)
    {
        if (Armed && executed == releaseWhenExecuted && release(command.CommandText) && Interlocked.Increment(ref _releases) >= 2)
        {
            _released.TrySetResult();
        }
    }

    private async Task HoldAsync(DbCommand command)
    {
        if (Armed && hold(command.CommandText) && Interlocked.Increment(ref _held) == 1)
        {
            // A second request that never arrives fails the first one loudly (500) instead of hanging the test.
            await _released.Task.WaitAsync(TimeSpan.FromSeconds(20));
        }
    }

    public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        Observe(command, executed: false);
        await HoldAsync(command);
        return result;
    }

    public override ValueTask<DbDataReader> ReaderExecutedAsync(
        DbCommand command, CommandExecutedEventData eventData, DbDataReader result, CancellationToken cancellationToken = default)
    {
        Observe(command, executed: true);
        return ValueTask.FromResult(result);
    }

    public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        Observe(command, executed: false);
        await HoldAsync(command);
        return result;
    }

    public override ValueTask<int> NonQueryExecutedAsync(
        DbCommand command, CommandExecutedEventData eventData, int result, CancellationToken cancellationToken = default)
    {
        Observe(command, executed: true);
        return ValueTask.FromResult(result);
    }
}

/// <summary>
/// The races of the sign-in, each with one outcome that the arrangement guarantees (<see cref="CommandRace"/>): two exchanges of one code and two rotations of
/// one refresh token that both read the token unspent, two approvals of one request that both read it open, and two first sights of one metadata client that
/// both insert it. The loser of a race over a token ends the grant, because one of the two is a thief, or a client that lost a response (D-108).
/// </summary>
[TestFixture]
public class OAuthRaceTests
{
    private static bool IsLookupOfAToken(string sql) =>
        sql.StartsWith("SELECT", StringComparison.Ordinal) && sql.Contains("FROM \"McpTokens\"", StringComparison.Ordinal)
        && sql.Contains("\"TokenHash\"", StringComparison.Ordinal) && sql.Contains("JOIN", StringComparison.Ordinal);

    private static bool IsSpendOfAToken(string sql) =>
        sql.StartsWith("UPDATE \"McpTokens\"", StringComparison.Ordinal) && sql.Contains("\"ConsumedAt\"", StringComparison.Ordinal);

    private static McpTestHost HostWith(CommandRace race) =>
        new(services: services => services.ConfigureDbContext<TabormatDbContext>(options => options.AddInterceptors(race)));

    private static async Task<T> WithDbAsync<T>(McpTestHost host, Func<TabormatDbContext, Task<T>> action)
    {
        await using var scope = host.Services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<TabormatDbContext>());
    }

    private static Task<string?> RevokedReasonAsync(McpTestHost host, string clientId) =>
        WithDbAsync(host, db => db.McpGrants.AsNoTracking().Where(g => g.ClientId == clientId).Select(g => g.RevokedReason).SingleAsync());

    private static async Task<HttpStatusCode> McpStatusAsync(McpTestHost host, string token) =>
        (await RawMcp.PostAsync(host.NoRedirect, token, RawMcp.Rpc("tools/list"))).Status;

    [Test]
    public async Task TwoExchangesOfTheSameCode_BothReadItUnspent_OneWins_AndTheGrantEndsWithTheWinnersTokens()
    {
        var race = new CommandRace(IsSpendOfAToken, IsLookupOfAToken, releaseWhenExecuted: true);
        using var host = HostWith(race);
        var oauth = new OAuthClientHelper(host);
        var code = await oauth.GetCodeAsync(await host.Factory.RegisterOrganizerAsync());

        race.Armed = true;
        var results = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => Task.Run(() => oauth.ExchangeAsync(code))));
        race.Armed = false;

        Assert.That(race.Overlapped, Is.True, "the first exchange was held at its update until the second had read the code: both saw it unspent");
        Assert.That(results.Select(r => r.Status), Is.EquivalentTo(new[] { HttpStatusCode.OK, HttpStatusCode.BadRequest }));
        var winner = results.Single(r => r.Status == HttpStatusCode.OK).Body;
        var loser = results.Single(r => r.Status != HttpStatusCode.OK).Body;
        Assert.That(OAuthClientHelper.ErrorOf(loser), Is.EqualTo("invalid_grant"));
        Assert.That(await RevokedReasonAsync(host, code.ClientId), Is.EqualTo(OAuthTokenReasons.CodeReuse), "the loser ended the grant: one of the two is a thief");
        Assert.That(await McpStatusAsync(host, winner["access_token"]!.GetValue<string>()), Is.EqualTo(HttpStatusCode.Unauthorized), "and the tokens of the winner went with it");
        Assert.That((await oauth.RefreshAsync(winner["refresh_token"]!.GetValue<string>(), code.ClientId)).Status, Is.EqualTo(HttpStatusCode.BadRequest));
    }

    [Test]
    public async Task TwoRotationsOfTheSameRefreshToken_BothReadItUnspent_OneWins_AndTheGrantEndsWithTheWinnersTokens()
    {
        var race = new CommandRace(IsSpendOfAToken, IsLookupOfAToken, releaseWhenExecuted: true);
        using var host = HostWith(race);
        var oauth = new OAuthClientHelper(host);
        var code = await oauth.GetCodeAsync(await host.Factory.RegisterOrganizerAsync());
        var (_, first) = await oauth.ExchangeAsync(code);
        var refresh = first["refresh_token"]!.GetValue<string>();

        race.Armed = true;
        var results = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => Task.Run(() => oauth.RefreshAsync(refresh, code.ClientId))));
        race.Armed = false;

        Assert.That(race.Overlapped, Is.True, "both rotations read the refresh token before either spent it");
        Assert.That(results.Select(r => r.Status), Is.EquivalentTo(new[] { HttpStatusCode.OK, HttpStatusCode.BadRequest }));
        Assert.That(OAuthClientHelper.ErrorOf(results.Single(r => r.Status != HttpStatusCode.OK).Body), Is.EqualTo("invalid_grant"));
        Assert.That(await RevokedReasonAsync(host, code.ClientId), Is.EqualTo(OAuthTokenReasons.RefreshReuse));
        var winner = results.Single(r => r.Status == HttpStatusCode.OK).Body;
        Assert.That(await McpStatusAsync(host, winner["access_token"]!.GetValue<string>()), Is.EqualTo(HttpStatusCode.Unauthorized), "the new access token went with the grant");
        Assert.That(await McpStatusAsync(host, first["access_token"]!.GetValue<string>()), Is.EqualTo(HttpStatusCode.Unauthorized));
    }

    [Test]
    public async Task TwoApprovalsOfTheSameRequest_BothReadItOpen_OneGetsTheCode_TheOtherIsToldItIsGone()
    {
        var race = new CommandRace(
            hold: sql => sql.StartsWith("UPDATE \"OAuthAuthorizationRequests\"", StringComparison.Ordinal),
            release: sql => sql.StartsWith("SELECT", StringComparison.Ordinal) && sql.Contains("FROM \"OAuthAuthorizationRequests\"", StringComparison.Ordinal),
            releaseWhenExecuted: true);
        using var host = HostWith(race);
        var oauth = new OAuthClientHelper(host);
        var user = await host.Factory.RegisterOrganizerAsync();
        var clientId = await oauth.RegisterAsync();
        var requestId = OAuthClientHelper.RequestIdOf(await oauth.AuthorizeAsync(clientId, OAuthClientHelper.NewVerifier()));

        race.Armed = true;
        var results = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => Task.Run(() => OAuthClientHelper.ApproveAsync(user, requestId))));
        race.Armed = false;

        Assert.That(race.Overlapped, Is.True, "both approvals read the request as open before either consumed it");
        Assert.That(results.Select(r => r.StatusCode), Is.EquivalentTo(new[] { HttpStatusCode.OK, HttpStatusCode.NotFound }));
        Assert.That(await WithDbAsync(host, db => db.McpTokens.CountAsync(t => t.Grant.ClientId == clientId && t.Type == McpTokenType.Code)), Is.EqualTo(1), "one request, one code");
        Assert.That(await WithDbAsync(host, db => db.McpGrants.CountAsync(g => g.ClientId == clientId)), Is.EqualTo(1), "and one grant: the loser's transaction left nothing");
    }

    [Test]
    public async Task TwoFirstSightsOfTheSameMetadataClient_BothInsertIt_TheLoserUsesTheRowOfTheWinner()
    {
        var race = new CommandRace(
            hold: sql => sql.StartsWith("INSERT INTO \"OAuthClients\"", StringComparison.Ordinal),
            release: sql => sql.StartsWith("INSERT INTO \"OAuthClients\"", StringComparison.Ordinal),
            releaseWhenExecuted: false);
        using var host = HostWith(race);
        var oauth = new OAuthClientHelper(host);
        var url = $"https://client-{Guid.NewGuid():N}.example/race.json";
        host.Metadata.Documents[url] = ("application/json", () =>
            $$"""{"client_id":"{{url}}","client_name":"Race client","redirect_uris":["{{McpTestHost.LoopbackRedirect}}"],"token_endpoint_auth_method":"none"}""");

        race.Armed = true;
        var responses = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => Task.Run(() => oauth.AuthorizeAsync(url, OAuthClientHelper.NewVerifier()))));
        race.Armed = false;

        Assert.That(race.Overlapped, Is.True, "both requests had downloaded the document and were about to insert the client when the first was let go");
        var requestIds = responses.Select(OAuthClientHelper.RequestIdOf).ToList();
        Assert.That(requestIds.Distinct().Count(), Is.EqualTo(2), "both got a consent page of their own: the unique violation of the loser was not an error");
        Assert.That(await WithDbAsync(host, db => db.OAuthClients.CountAsync(c => c.ClientId == url)), Is.EqualTo(1));
    }

    /// <summary>The reasons the loser of a race ends a grant with (the constants of the token service, spelled out so that a rename shows in the test).</summary>
    private static class OAuthTokenReasons
    {
        public const string CodeReuse = "code_reuse";
        public const string RefreshReuse = "refresh_reuse";
    }
}
