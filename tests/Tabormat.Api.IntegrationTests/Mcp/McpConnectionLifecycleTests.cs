using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Security;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Data;
using Tabormat.Infrastructure.OAuth;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests.Mcp;

/// <summary>
/// The life of a connection of an AI application (D-108, review round of stage M1): what makes a grant live and what the user sees of it, what ends it (the
/// account changing, the account going away, a newer consent of the same application, the cap of connections) and when the client counts as used. Everything is
/// driven through the real endpoints with the real tokens; the clock is the test's.
/// </summary>
[TestFixture]
public class McpConnectionLifecycleTests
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

    private async Task<T> WithDbAsync<T>(Func<TabormatDbContext, Task<T>> action)
    {
        await using var scope = _host.Services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<TabormatDbContext>());
    }

    private static async Task<JsonArray> ListAsync(ApiSession user) => (await user.Client.GetFromJsonAsync<JsonArray>("/api/mcp/grants"))!;

    /// <summary>The list straight from the service: the JWT of a user whose password or account has changed no longer opens the endpoint.</summary>
    private async Task<IReadOnlyList<McpGrantResponse>> ListOfAsync(Guid userId)
    {
        await using var scope = _host.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IMcpGrantService>().ListAsync(userId, CancellationToken.None);
    }

    private async Task<(string Access, string Refresh, string ClientId)> ConnectAsync(ApiSession user, string? clientId = null, string access = "write")
    {
        var code = await _oauth.GetCodeAsync(user, access, clientId: clientId);
        var (status, tokens) = await _oauth.ExchangeAsync(code);
        Assert.That(status, Is.EqualTo(HttpStatusCode.OK), tokens.ToJsonString());
        return (tokens["access_token"]!.GetValue<string>(), tokens["refresh_token"]!.GetValue<string>(), code.ClientId);
    }

    private Task<string?> RevokedReasonAsync(string clientId, Guid userId) =>
        WithDbAsync(db => db.McpGrants.AsNoTracking().Where(g => g.ClientId == clientId && g.UserId == userId).Select(g => g.RevokedReason).SingleAsync());

    // --- what makes a grant live, and what the list shows -----------------------------------------------------------------------

    [Test]
    public async Task AGrantIsListedOnlyWhileItHoldsATokenThatWorks()
    {
        var user = await _host.Factory.RegisterOrganizerAsync();
        var pending = await _host.Factory.RegisterOrganizerAsync();
        await ConnectAsync(user);
        await _oauth.GetCodeAsync(pending);

        Assert.That(await ListOfAsync(user.UserId), Has.Count.EqualTo(1));
        Assert.That(await ListOfAsync(pending.UserId), Is.Empty, "a consent whose code has not been exchanged is not a connection yet");

        _host.Time.Advance(McpToken.RefreshLifetime + TimeSpan.FromMinutes(1));

        Assert.That(await ListOfAsync(user.UserId), Is.Empty, "30 days on, the refresh token has expired: the grant is dead and there is nothing to disconnect");
    }

    [Test]
    public async Task TheList_HidesAGrantWhoseAccountNoLongerMatchesIt_BeforeAnyTokenIsUsed()
    {
        var stamp = await _host.Factory.RegisterOrganizerAsync();
        var role = await _host.Factory.RegisterParentAsync();
        var deleted = await _host.Factory.RegisterParentAsync();
        await ConnectAsync(stamp);
        await ConnectAsync(role);
        await ConnectAsync(deleted);

        // Plain updates of the rows: they bypass the revocation that a save of the user does, so only the filter of the list can hide the grants.
        await WithDbAsync(db => db.Users.Where(u => u.Id == stamp.UserId).ExecuteUpdateAsync(s => s.SetProperty(u => u.SecurityStamp, Guid.NewGuid())));
        await WithDbAsync(db => db.Users.Where(u => u.Id == role.UserId).ExecuteUpdateAsync(s => s.SetProperty(u => u.Role, UserRole.Organizer)));
        await WithDbAsync(db => db.Users.Where(u => u.Id == deleted.UserId).ExecuteUpdateAsync(s => s.SetProperty(u => u.DeletedAt, DateTime.UtcNow)));

        Assert.That(await WithDbAsync(db => db.McpGrants.CountAsync(g => g.UserId == stamp.UserId && g.RevokedAt == null)), Is.EqualTo(1), "nothing has revoked them yet");
        Assert.That(await ListOfAsync(stamp.UserId), Is.Empty, "a new password (another security stamp)");
        Assert.That(await ListOfAsync(role.UserId), Is.Empty, "another role");
        Assert.That(await ListOfAsync(deleted.UserId), Is.Empty, "a deleted account");
    }

    // --- what ends a grant ----------------------------------------------------------------------------------------------------

    [Test]
    public async Task AChangeOfThePassword_RevokesTheGrantInTheSameSave_AndAResetDoesToo()
    {
        var changed = await _host.Factory.RegisterOrganizerAsync();
        var reset = await _host.Factory.RegisterParentAsync();
        var (_, _, changedClient) = await ConnectAsync(changed);
        var (resetAccess, resetRefresh, resetClient) = await ConnectAsync(reset);
        Assert.That(await McpStatusAsync(resetAccess), Is.EqualTo(HttpStatusCode.OK), "the connection works until the password is reset");

        var change = await changed.Client.PostAsJsonAsync("/api/auth/change-password",
            new ChangePasswordRequest { CurrentPassword = Sessions.Password, NewPassword = "Nove-Heslo-456!" });
        Assert.That(change.StatusCode, Is.EqualTo(HttpStatusCode.OK), await change.Content.ReadAsStringAsync());
        var anonymous = _host.Factory.CreateClient();
        // The connection already sent the user a notice (D-112), so the e-mail of the reset is the one after it.
        var token = await PasswordResetTests.RequestResetTokenAsync(_host.Factory, anonymous, reset.Email, expectedEmailCount: _host.Factory.EmailQueue.EmailsTo(reset.Email).Count() + 1);
        var resetResponse = await anonymous.PostAsJsonAsync("/api/auth/reset-password", new ResetPasswordRequest { Token = token, NewPassword = "Obnovene-Heslo-789!" });
        Assert.That(resetResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK), await resetResponse.Content.ReadAsStringAsync());

        // Revoked by the save that changed the password, before any token of the grant was presented.
        Assert.That(await RevokedReasonAsync(changedClient, changed.UserId), Is.EqualTo(McpGrant.AccountChangedReason));
        Assert.That(await RevokedReasonAsync(resetClient, reset.UserId), Is.EqualTo(McpGrant.AccountChangedReason));
        Assert.That(await ListOfAsync(changed.UserId), Is.Empty);
        Assert.That(await McpStatusAsync(resetAccess), Is.EqualTo(HttpStatusCode.Unauthorized), "a reset password ends what an application holds, at the MCP endpoint too");
        Assert.That((await _oauth.RefreshAsync(resetRefresh, resetClient)).Status, Is.EqualTo(HttpStatusCode.BadRequest), "and nothing can be refreshed");
    }

    [Test]
    public async Task ARoleChangedAndChangedBack_DoesNotBringTheGrantBack()
    {
        var user = await _host.Factory.RegisterParentAsync();
        var (access, refresh, clientId) = await ConnectAsync(user);
        Assert.That(await McpStatusAsync(access), Is.EqualTo(HttpStatusCode.OK));

        await WithDbAsync(db => db.Users.Where(u => u.Id == user.UserId).ExecuteUpdateAsync(s => s.SetProperty(u => u.Role, UserRole.Organizer)));
        Assert.That(await McpStatusAsync(access), Is.EqualTo(HttpStatusCode.Unauthorized), "what was consented to in one role is not valid in another");
        await WithDbAsync(db => db.Users.Where(u => u.Id == user.UserId).ExecuteUpdateAsync(s => s.SetProperty(u => u.Role, UserRole.Parent)));

        Assert.That(await McpStatusAsync(access), Is.EqualTo(HttpStatusCode.Unauthorized), "the old role is back, the grant is not: it was revoked, not paused");
        Assert.That((await _oauth.RefreshAsync(refresh, clientId)).Status, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await RevokedReasonAsync(clientId, user.UserId), Is.EqualTo(McpGrant.AccountChangedReason));
    }

    [Test]
    public async Task ARoleChangedAndChangedBackWithNoRequestBetween_IsRevokedByTheSaveOfTheUser()
    {
        var user = await _host.Factory.RegisterParentAsync();
        var (access, _, clientId) = await ConnectAsync(user);

        // Nothing presents a token while the role is another one: only the save of the user can end the grant.
        await WithDbAsync(async db =>
        {
            var row = await db.Users.SingleAsync(u => u.Id == user.UserId);
            row.Role = UserRole.Organizer;
            await db.SaveChangesAsync();
            row.Role = UserRole.Parent;
            await db.SaveChangesAsync();
            return 0;
        });

        Assert.That(await RevokedReasonAsync(clientId, user.UserId), Is.EqualTo(McpGrant.AccountChangedReason));
        Assert.That(await McpStatusAsync(access), Is.EqualTo(HttpStatusCode.Unauthorized));
    }

    [Test]
    public async Task ASaveThatDoesNotTouchTheRoleOrTheStamp_LeavesTheGrantAlone()
    {
        var user = await _host.Factory.RegisterParentAsync();
        var (access, _, _) = await ConnectAsync(user);

        await WithDbAsync(async db =>
        {
            var row = await db.Users.SingleAsync(u => u.Id == user.UserId);
            row.UpdatedAt = DateTime.UtcNow;
            await db.SaveChangesAsync();
            return 0;
        });

        Assert.That(await McpStatusAsync(access), Is.EqualTo(HttpStatusCode.OK));
    }

    [Test]
    public async Task ADeletedAccount_TakesItsGrantsAndTheirTokensWithIt()
    {
        var user = await _host.Factory.RegisterParentAsync();
        var (access, _, _) = await ConnectAsync(user);
        await ConnectAsync(user);

        using var delete = new HttpRequestMessage(HttpMethod.Delete, "/api/account") { Content = JsonContent.Create(new DeleteAccountRequest { Password = Sessions.Password }) };
        var deleted = await user.Client.SendAsync(delete);

        Assert.That(deleted.StatusCode, Is.EqualTo(HttpStatusCode.NoContent), await deleted.Content.ReadAsStringAsync());
        Assert.That(await WithDbAsync(db => db.McpGrants.CountAsync(g => g.UserId == user.UserId)), Is.Zero, "the grants are deleted with the account, not left for the cleanup");
        Assert.That(await WithDbAsync(db => db.McpTokens.CountAsync(t => t.Grant.UserId == user.UserId)), Is.Zero);
        Assert.That(await McpStatusAsync(access), Is.EqualTo(HttpStatusCode.Unauthorized));
    }

    // --- idle ---------------------------------------------------------------------------------------------------------------------

    [Test]
    public async Task AGrantIdleForThirtyDays_IsDead_EvenWithATokenThatHasNotExpired()
    {
        var user = await _host.Factory.RegisterOrganizerAsync();
        var (access, refresh, clientId) = await ConnectAsync(user);
        await WithDbAsync(db => db.McpGrants.Where(g => g.UserId == user.UserId)
            .ExecuteUpdateAsync(s => s.SetProperty(g => g.LastUsedAt, _host.Time.GetUtcNow().UtcDateTime - TimeSpan.FromDays(29))));
        Assert.That(await McpStatusAsync(access), Is.EqualTo(HttpStatusCode.OK), "29 days without use is still a live connection");

        await WithDbAsync(db => db.McpGrants.Where(g => g.UserId == user.UserId)
            .ExecuteUpdateAsync(s => s.SetProperty(g => g.LastUsedAt, _host.Time.GetUtcNow().UtcDateTime - TimeSpan.FromDays(31))));

        Assert.That(await McpStatusAsync(access), Is.EqualTo(HttpStatusCode.Unauthorized), "the access token has not expired, the grant has gone idle");
        var (status, body) = await _oauth.RefreshAsync(refresh, clientId);
        Assert.That(status, Is.EqualTo(HttpStatusCode.BadRequest), "and neither does the refresh token, which has not expired either, bring it back");
        Assert.That(OAuthClientHelper.ErrorOf(body), Is.EqualTo("invalid_grant"));
    }

    // --- the newest consent wins ----------------------------------------------------------------------------------------------

    [Test]
    public async Task ANewConsent_DoesNotEndTheOlderConnection_UntilItsCodeIsExchanged()
    {
        var user = await _host.Factory.RegisterOrganizerAsync();
        var clientId = await _oauth.RegisterAsync();
        var (firstAccess, _, _) = await ConnectAsync(user, clientId, access: "read");

        var second = await _oauth.GetCodeAsync(user, "write", clientId: clientId);
        Assert.That(await McpStatusAsync(firstAccess), Is.EqualTo(HttpStatusCode.OK), "approving costs the user nothing: a code that never arrives replaces nothing");

        var (status, secondTokens) = await _oauth.ExchangeAsync(second);
        Assert.That(status, Is.EqualTo(HttpStatusCode.OK));

        Assert.That(await McpStatusAsync(firstAccess), Is.EqualTo(HttpStatusCode.Unauthorized), "the exchange of the new code is what replaces the old connection");
        Assert.That(await McpStatusAsync(secondTokens["access_token"]!.GetValue<string>()), Is.EqualTo(HttpStatusCode.OK));
        var grants = await WithDbAsync(db => db.McpGrants.AsNoTracking().Where(g => g.UserId == user.UserId && g.ClientId == clientId)
            .Select(g => new { g.RevokedAt, g.RevokedReason }).ToListAsync());
        Assert.That(grants.Count(g => g.RevokedAt == null), Is.EqualTo(1));
        Assert.That(grants.Single(g => g.RevokedAt != null).RevokedReason, Is.EqualTo(OAuthTokenService.RevokedReplaced));
        Assert.That(await ListAsync(user), Has.Count.EqualTo(1));
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task TwoConsentsOfTheSameInstant_TheNewerOneSurvives_InEitherOrderOfTheExchanges(bool exchangeTheNewerFirst)
    {
        var user = await _host.Factory.RegisterOrganizerAsync();
        var clientId = await _oauth.RegisterAsync();
        var a = await _oauth.GetCodeAsync(user, clientId: clientId, advanceClock: false);
        var b = await _oauth.GetCodeAsync(user, clientId: clientId, advanceClock: false);
        var grantOf = new Dictionary<string, Guid>();
        foreach (var code in new[] { a, b })
        {
            var hash = OAuthTokens.Hash(code.Code);
            grantOf[code.Code] = await WithDbAsync(db => db.McpTokens.AsNoTracking().Where(t => t.TokenHash == hash).Select(t => t.GrantId).SingleAsync());
        }

        // The fake clock has not moved between the two consents, so only the id tells them apart.
        var grants = await WithDbAsync(db => db.McpGrants.AsNoTracking().Where(g => g.UserId == user.UserId && g.ClientId == clientId).Select(g => new { g.Id, g.CreatedAt }).ToListAsync());
        Assert.That(grants.Select(g => g.CreatedAt).Distinct().Count(), Is.EqualTo(1), "both consents carry the same instant");
        var byOrder = grants.OrderBy(g => g.CreatedAt).ThenBy(g => g.Id).Select(g => g.Id).Last();
        var (newer, older) = grantOf[a.Code] == byOrder ? (a, b) : (b, a);

        var first = exchangeTheNewerFirst ? newer : older;
        var second = exchangeTheNewerFirst ? older : newer;
        var firstResult = await _oauth.ExchangeAsync(first);
        var secondResult = await _oauth.ExchangeAsync(second);

        var live = await WithDbAsync(db => db.McpGrants.AsNoTracking().Where(g => g.UserId == user.UserId && g.ClientId == clientId && g.RevokedAt == null).Select(g => g.Id).ToListAsync());
        Assert.That(live, Is.EqualTo(new[] { byOrder }), "whatever the order of the exchanges, the newer consent is the connection that is left");
        if (exchangeTheNewerFirst)
        {
            Assert.That(firstResult.Status, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(secondResult.Status, Is.EqualTo(HttpStatusCode.BadRequest), "the older consent was replaced before its code was exchanged");
            Assert.That(OAuthClientHelper.ErrorOf(secondResult.Body), Is.EqualTo("invalid_grant"));
        }
        else
        {
            Assert.That(firstResult.Status, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(secondResult.Status, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(await McpStatusAsync(firstResult.Body["access_token"]!.GetValue<string>()), Is.EqualTo(HttpStatusCode.Unauthorized));
        }

        Assert.That(await McpStatusAsync((exchangeTheNewerFirst ? firstResult : secondResult).Body["access_token"]!.GetValue<string>()), Is.EqualTo(HttpStatusCode.OK));
    }

    [Test]
    public async Task ANewConsentOfAnotherApplication_DoesNotReplaceAnything()
    {
        var user = await _host.Factory.RegisterOrganizerAsync();
        var (firstAccess, _, _) = await ConnectAsync(user);

        var (secondAccess, _, _) = await ConnectAsync(user);

        Assert.That(await McpStatusAsync(firstAccess), Is.EqualTo(HttpStatusCode.OK));
        Assert.That(await McpStatusAsync(secondAccess), Is.EqualTo(HttpStatusCode.OK));
        Assert.That(await ListAsync(user), Has.Count.EqualTo(2));
    }

    // --- the cap of connections ---------------------------------------------------------------------------------------------

    private static McpTestHost HostWithCap(int cap) => new(new Dictionary<string, string?> { ["Mcp:MaxGrantsPerUser"] = cap.ToString() });

    [Test]
    public async Task TheCapOfConnections_RefusesAConsent_AndTheRequestStaysOpenForWhenTheUserHasMadeRoom()
    {
        using var host = HostWithCap(2);
        var oauth = new OAuthClientHelper(host);
        var user = await host.Factory.RegisterOrganizerAsync();
        await oauth.ObtainTokensAsync(user);
        await oauth.ObtainTokensAsync(user);
        var requestId = OAuthClientHelper.RequestIdOf(await oauth.AuthorizeAsync(await oauth.RegisterAsync(), OAuthClientHelper.NewVerifier()));

        var refused = await OAuthClientHelper.ApproveAsync(user, requestId);

        Assert.That(refused.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
        Assert.That((await refused.Content.ReadFromJsonAsync<JsonObject>())!["error"]!.GetValue<string>(), Does.Contain("nejvyšší").And.Contain("(2)"), "in Czech, with the number");
        var grants = (await user.Client.GetFromJsonAsync<JsonArray>("/api/mcp/grants"))!;
        Assert.That((await user.Client.DeleteAsync($"/api/mcp/grants/{grants[0]!["id"]!.GetValue<string>()}")).StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
        var approved = await OAuthClientHelper.ApproveAsync(user, requestId);
        Assert.That(approved.StatusCode, Is.EqualTo(HttpStatusCode.OK), "the request was not spent by the refusal");
    }

    [Test]
    public async Task AtTheCap_ConnectingTheSameApplicationAgainIsStillAllowed()
    {
        using var host = HostWithCap(1);
        var oauth = new OAuthClientHelper(host);
        var user = await host.Factory.RegisterOrganizerAsync();
        var code = await oauth.GetCodeAsync(user);
        Assert.That((await oauth.ExchangeAsync(code)).Status, Is.EqualTo(HttpStatusCode.OK));

        var again = await oauth.GetCodeAsync(user, clientId: code.ClientId);

        var (status, _) = await oauth.ExchangeAsync(again);
        Assert.That(status, Is.EqualTo(HttpStatusCode.OK), "the new connection replaces the old one, so it does not count against the cap");
    }

    [Test]
    public async Task TheCap_IsHeldAtTheExchangeToo_WhenTwoConsentsWereGivenBeforeEitherWasExchanged()
    {
        using var host = HostWithCap(2);
        var oauth = new OAuthClientHelper(host);
        var user = await host.Factory.RegisterOrganizerAsync();
        await oauth.ObtainTokensAsync(user);
        var b = await oauth.GetCodeAsync(user);
        var c = await oauth.GetCodeAsync(user);

        var first = await oauth.ExchangeAsync(b);
        var second = await oauth.ExchangeAsync(c);

        Assert.That(first.Status, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(second.Status, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(OAuthClientHelper.ErrorOf(second.Body), Is.EqualTo("invalid_grant"));
        await using var scope = host.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TabormatDbContext>();
        Assert.That(await db.McpGrants.Where(g => g.ClientId == c.ClientId).Select(g => g.RevokedReason).SingleAsync(), Is.EqualTo(OAuthTokenService.RevokedLimit));
        Assert.That(await db.McpGrants.CountAsync(g => g.UserId == user.UserId && g.RevokedAt == null), Is.EqualTo(2));
    }

    // --- when the client counts as used --------------------------------------------------------------------------------------

    private Task<DateTime?> ClientLastUsedAsync(string clientId) =>
        WithDbAsync(db => db.OAuthClients.AsNoTracking().Where(c => c.ClientId == clientId).Select(c => c.LastUsedAt).SingleAsync());

    [Test]
    public async Task TheClientIsUsed_WhenItsTokensAre_AndNotWhenAnybodyAsksToAuthorize()
    {
        var user = await _host.Factory.RegisterOrganizerAsync();
        var clientId = await _oauth.RegisterAsync();

        var verifier = OAuthClientHelper.NewVerifier();
        var requestId = OAuthClientHelper.RequestIdOf(await _oauth.AuthorizeAsync(clientId, verifier));
        Assert.That(await ClientLastUsedAsync(clientId), Is.Null, "an authorization request is something anybody can make for any client");

        var redirect = await OAuthClientHelper.RedirectOf(await OAuthClientHelper.ApproveAsync(user, requestId));
        var code = new OAuthClientHelper.Authorized(clientId, System.Web.HttpUtility.ParseQueryString(redirect.Query)["code"]!, verifier);
        var (_, tokens) = await _oauth.ExchangeAsync(code);
        var afterExchange = await ClientLastUsedAsync(clientId);
        Assert.That(afterExchange, Is.EqualTo(_host.Time.GetUtcNow().UtcDateTime).Within(TimeSpan.FromSeconds(1)), "the exchange of the code");

        _host.Time.Advance(TimeSpan.FromMinutes(10));
        var (_, refreshed) = await _oauth.RefreshAsync(tokens["refresh_token"]!.GetValue<string>(), clientId);
        var afterRefresh = await ClientLastUsedAsync(clientId);
        Assert.That(afterRefresh, Is.GreaterThan(afterExchange!.Value), "the rotation of the refresh token");

        _host.Time.Advance(TimeSpan.FromMinutes(10));
        await McpStatusAsync(refreshed["access_token"]!.GetValue<string>());
        Assert.That(await ClientLastUsedAsync(clientId), Is.GreaterThan(afterRefresh!.Value), "a call to the MCP server (at most once in five minutes)");
    }
}
