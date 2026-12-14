using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Domain.Entities;
using Tabormat.Infrastructure.Data;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.IntegrationTests.Mcp;

/// <summary>
/// What ends a connection of an AI application and what the user sees of it (D-108): a change of the password, of the role or the deletion of the account end
/// every grant of the user at once, the user disconnects an application from the list and only the owner does. The idle grant, the revocation of a grant by the
/// save of the user and the cap of connections are in <see cref="McpConnectionLifecycleTests"/>. Every check goes through the real endpoints with the real tokens.
/// </summary>
[TestFixture]
public class McpGrantTests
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

    // --- what ends a grant ----------------------------------------------------------------------------------------------------

    [Test]
    public async Task APasswordChange_EndsTheGrantsOfTheUserAtOnce()
    {
        var user = await _host.Factory.RegisterOrganizerAsync();
        var (access, refresh, clientId) = await ConnectAsync(user);
        Assert.That(await McpStatusAsync(access), Is.EqualTo(HttpStatusCode.OK));

        var change = await user.Client.PostAsJsonAsync("/api/auth/change-password",
            new ChangePasswordRequest { CurrentPassword = Sessions.Password, NewPassword = "Nove-Heslo-456!" });

        Assert.That(change.StatusCode, Is.EqualTo(HttpStatusCode.OK), await change.Content.ReadAsStringAsync());
        Assert.That(await McpStatusAsync(access), Is.EqualTo(HttpStatusCode.Unauthorized), "a stolen session of the AI client does not survive a new password");
        var (status, body) = await _oauth.RefreshAsync(refresh, clientId);
        Assert.That(status, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(OAuthClientHelper.ErrorOf(body), Is.EqualTo("invalid_grant"));
    }

    [Test]
    public async Task AChangeOfTheRole_EndsTheGrant()
    {
        var user = await _host.Factory.RegisterParentAsync();
        var (access, refresh, clientId) = await ConnectAsync(user);
        Assert.That(await McpStatusAsync(access), Is.EqualTo(HttpStatusCode.OK));

        await WithDbAsync(async db => await db.Users.Where(u => u.Id == user.UserId).ExecuteUpdateAsync(s => s.SetProperty(u => u.Role, UserRole.Organizer)));

        Assert.That(await McpStatusAsync(access), Is.EqualTo(HttpStatusCode.Unauthorized), "what was consented to in one role is not valid in another");
        Assert.That((await _oauth.RefreshAsync(refresh, clientId)).Status, Is.EqualTo(HttpStatusCode.BadRequest));
    }

    [Test]
    public async Task ADeletedAccount_EndsTheGrant()
    {
        var user = await _host.Factory.RegisterParentAsync();
        var (access, refresh, clientId) = await ConnectAsync(user);
        Assert.That(await McpStatusAsync(access), Is.EqualTo(HttpStatusCode.OK));

        using var delete = new HttpRequestMessage(HttpMethod.Delete, "/api/account") { Content = JsonContent.Create(new DeleteAccountRequest { Password = Sessions.Password }) };
        var deleted = await user.Client.SendAsync(delete);

        Assert.That(deleted.StatusCode, Is.EqualTo(HttpStatusCode.NoContent), await deleted.Content.ReadAsStringAsync());
        Assert.That(await McpStatusAsync(access), Is.EqualTo(HttpStatusCode.Unauthorized));
        Assert.That((await _oauth.RefreshAsync(refresh, clientId)).Status, Is.EqualTo(HttpStatusCode.BadRequest));
    }

    // --- the list and the disconnection ---------------------------------------------------------------------------------------

    [Test]
    public async Task TheList_ShowsTheOwnApplicationsOnly()
    {
        var a = await _host.Factory.RegisterOrganizerAsync();
        var b = await _host.Factory.RegisterParentAsync();
        var clientId = await _oauth.RegisterAsync(name: "Můj asistent");
        await ConnectAsync(a, clientId: clientId);
        await ConnectAsync(b);

        var listA = (await a.Client.GetFromJsonAsync<JsonArray>("/api/mcp/grants"))!;

        Assert.That(listA, Has.Count.EqualTo(1));
        var grant = listA[0]!;
        Assert.That(grant["clientName"]!.GetValue<string>(), Is.EqualTo("Můj asistent"));
        Assert.That(grant["source"]!.GetValue<string>(), Is.EqualTo("Dcr"));
        Assert.That(grant["access"]!.GetValue<string>(), Is.EqualTo("Write"));
        Assert.That(grant["lastUsedAt"], Is.Null, "never used yet");
        Assert.That(grant.ToJsonString(), Does.Not.Contain("tmat").And.Not.Contain(clientId), "no token and no technical id of the client");
        Assert.That((await b.Client.GetFromJsonAsync<JsonArray>("/api/mcp/grants"))!, Has.Count.EqualTo(1));
        Assert.That((await _host.NoRedirect.GetAsync("/api/mcp/grants")).StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
    }

    // D-119, D-120: the list tells a registered stranger from a known application the way the consent page did, from the snapshot the grant keeps of the client at the consent.
    private async Task<McpGrantResponse> ListedAsync(ApiSession user) =>
        (await user.Client.GetFromJsonAsync<List<McpGrantResponse>>("/api/mcp/grants"))!.Single();

    [Test]
    public async Task TheList_ADynamicallyRegisteredClient_IsUnverified_HasNoSourceHost_AndReturnsToThisComputer()
    {
        var user = await _host.Factory.RegisterOrganizerAsync();
        await ConnectAsync(user, clientId: await _oauth.RegisterAsync(name: "Claude"));

        var grant = await ListedAsync(user);

        Assert.That(grant.VerifiedVendor, Is.False, "whatever its name");
        Assert.That(grant.ClientIdHost, Is.Null, "it registered itself: there is no document it could be traced to");
        Assert.That(grant.ReturnHosts, Is.EqualTo(new[] { "127.0.0.1" }));
        Assert.That(grant.ValidUntil, Is.EqualTo(grant.CreatedAt.AddDays(180)), "the end of the connection is the consent plus 180 days");
    }

    [Test]
    public async Task TheList_AMetadataDocumentOfAKnownVendor_IsVerified_AndNamesItsHost()
    {
        var user = await _host.Factory.RegisterOrganizerAsync();
        var clientId = "https://claude.ai/oauth/mcp-oauth-client-metadata";
        _host.Metadata.Documents[clientId] = ("application/json", () =>
            $$"""{"client_id":"{{clientId}}","client_name":"Claude","redirect_uris":["{{McpTestHost.LoopbackRedirect}}"],"token_endpoint_auth_method":"none"}""");
        await ConnectAsync(user, clientId: clientId);

        var grant = await ListedAsync(user);

        Assert.That(grant.VerifiedVendor, Is.True);
        Assert.That(grant.ClientIdHost, Is.EqualTo("claude.ai"));
        Assert.That(grant.Source, Is.EqualTo(OAuthClientSource.Cimd));
    }

    [Test]
    public async Task TheList_AMetadataDocumentOfAnUnknownHost_IsUnverified_ButNamesItsHost()
    {
        var user = await _host.Factory.RegisterOrganizerAsync();
        var clientId = "https://claude.ai.evil.example/client.json";
        _host.Metadata.Documents[clientId] = ("application/json", () =>
            $$"""{"client_id":"{{clientId}}","client_name":"Claude","redirect_uris":["{{McpTestHost.LoopbackRedirect}}"],"token_endpoint_auth_method":"none"}""");
        await ConnectAsync(user, clientId: clientId);

        var grant = await ListedAsync(user);

        Assert.That(grant.VerifiedVendor, Is.False, "a host that only contains the name of a verified one is another host");
        Assert.That(grant.ClientIdHost, Is.EqualTo("claude.ai.evil.example"), "the user can see where the name came from");
    }

    [Test]
    public async Task TheList_AClientThatReturnsToAServer_NamesTheHostOfTheReturnAddress()
    {
        var user = await _host.Factory.RegisterOrganizerAsync();
        var remote = new OAuthClientHelper(_host, "https://claude.ai/api/mcp/auth_callback");
        var code = await remote.GetCodeAsync(user);
        Assert.That((await remote.ExchangeAsync(code)).Status, Is.EqualTo(HttpStatusCode.OK));

        var grant = await ListedAsync(user);

        Assert.That(grant.ReturnHosts, Is.EqualTo(new[] { "claude.ai" }));
        Assert.That(grant.VerifiedVendor, Is.False, "the host of the return address does not make a registered client a verified one");
    }

    [Test]
    public async Task TheList_TheVerifiedHostsOfTheOperator_AreAppliedWhenTheConsentIsGiven()
    {
        using var host = new McpTestHost(new Dictionary<string, string?> { ["Mcp:VerifiedClientHosts:0"] = "partner.example" });
        var oauth = new OAuthClientHelper(host);
        var user = await host.Factory.RegisterOrganizerAsync();
        var clientId = "https://partner.example/client.json";
        host.Metadata.Documents[clientId] = ("application/json", () =>
            $$"""{"client_id":"{{clientId}}","client_name":"Partner","redirect_uris":["{{McpTestHost.LoopbackRedirect}}"],"token_endpoint_auth_method":"none"}""");
        await oauth.ExchangeAsync(await oauth.GetCodeAsync(user, clientId: clientId));

        var grant = (await user.Client.GetFromJsonAsync<List<McpGrantResponse>>("/api/mcp/grants"))!.Single();

        Assert.That(grant.VerifiedVendor, Is.True);
        Assert.That(grant.ClientIdHost, Is.EqualTo("partner.example"));
    }

    [Test]
    public async Task Disconnecting_EndsTheGrantAtOnce_AndOnlyTheOwnerMayDoIt()
    {
        var owner = await _host.Factory.RegisterOrganizerAsync();
        var other = await _host.Factory.RegisterParentAsync();
        var (access, refresh, clientId) = await ConnectAsync(owner);
        var grantId = Guid.Parse((await owner.Client.GetFromJsonAsync<JsonArray>("/api/mcp/grants"))![0]!["id"]!.GetValue<string>());

        var foreign = await other.Client.DeleteAsync($"/api/mcp/grants/{grantId}");
        var anonymous = await _host.NoRedirect.DeleteAsync($"/api/mcp/grants/{grantId}");

        Assert.That(foreign.StatusCode, Is.EqualTo(HttpStatusCode.NotFound), "the grant of another user answers like a missing one");
        Assert.That(anonymous.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
        Assert.That(await McpStatusAsync(access), Is.EqualTo(HttpStatusCode.OK), "a refused attempt changed nothing");

        var own = await owner.Client.DeleteAsync($"/api/mcp/grants/{grantId}");
        var again = await owner.Client.DeleteAsync($"/api/mcp/grants/{grantId}");

        Assert.That(own.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
        Assert.That(again.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        Assert.That(await McpStatusAsync(access), Is.EqualTo(HttpStatusCode.Unauthorized), "the access token stops working at once, not when it expires");
        Assert.That((await _oauth.RefreshAsync(refresh, clientId)).Status, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await owner.Client.GetFromJsonAsync<JsonArray>("/api/mcp/grants"), Is.Empty);
    }

    [Test]
    public async Task Disconnecting_WithAnIdThatIsNotAGuid_IsNotFound()
    {
        var user = await _host.Factory.RegisterOrganizerAsync();

        var response = await user.Client.DeleteAsync("/api/mcp/grants/not-a-guid");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
    }

    // --- the use of a grant ---------------------------------------------------------------------------------------------------

    [Test]
    public async Task TheUseOfAGrant_IsWrittenDownAtMostOnceInFiveMinutes()
    {
        var user = await _host.Factory.RegisterOrganizerAsync();
        var (access, _, _) = await ConnectAsync(user);
        Assert.That(await LastUsedAsync(user), Is.Null);

        await McpStatusAsync(access);
        var first = await LastUsedAsync(user);
        _host.Time.Advance(TimeSpan.FromMinutes(4));
        await McpStatusAsync(access);
        var withinFive = await LastUsedAsync(user);
        _host.Time.Advance(TimeSpan.FromMinutes(2));
        await McpStatusAsync(access);
        var afterSix = await LastUsedAsync(user);

        Assert.That(first, Is.Not.Null);
        Assert.That(withinFive, Is.EqualTo(first), "a busy client does not write to the database on every request");
        Assert.That(afterSix, Is.GreaterThan(first!.Value));
        Assert.That(afterSix, Is.EqualTo(_host.Time.GetUtcNow().UtcDateTime).Within(TimeSpan.FromSeconds(1)));
    }

    [Test]
    public async Task TheListedUse_IsTheOneThatWasWritten_NotTheMomentOfTheLastRequest()
    {
        var user = await _host.Factory.RegisterOrganizerAsync();
        var (access, _, _) = await ConnectAsync(user);
        await McpStatusAsync(access);
        var written = await LastUsedAsync(user);
        _host.Time.Advance(TimeSpan.FromMinutes(4));
        await McpStatusAsync(access);

        var listed = (await user.Client.GetFromJsonAsync<JsonArray>("/api/mcp/grants"))![0]!["lastUsedAt"]!.GetValue<DateTime>();

        Assert.That(written, Is.Not.Null);
        Assert.That(listed, Is.EqualTo(written!.Value).Within(TimeSpan.FromMilliseconds(1)),
            "the user is shown the use that was written down (four minutes old here), which is what the 30 days of disuse are counted from");
    }

    private async Task<DateTime?> LastUsedAsync(ApiSession user) =>
        await WithDbAsync(async db => await db.McpGrants.AsNoTracking().Where(g => g.UserId == user.UserId).Select(g => g.LastUsedAt).SingleAsync());

    private async Task<(string Access, string Refresh, string ClientId)> ConnectAsync(ApiSession user, string? clientId = null)
    {
        var code = await _oauth.GetCodeAsync(user, clientId: clientId);
        var (status, tokens) = await _oauth.ExchangeAsync(code);
        Assert.That(status, Is.EqualTo(HttpStatusCode.OK), tokens.ToJsonString());
        return (tokens["access_token"]!.GetValue<string>(), tokens["refresh_token"]!.GetValue<string>(), code.ClientId);
    }
}
