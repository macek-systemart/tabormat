using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Infrastructure.Data;
using Tabormat.Application.Security;
using Tabormat.Infrastructure.OAuth;
using Tabormat.Shared.DTOs;

namespace Tabormat.Api.IntegrationTests.Mcp;

/// <summary>
/// The request of a consent belongs to the first signed-in user who touches it (D-120, B-371): the id in the address of the page is a secret, but a link that was forwarded or a
/// screen that was shared must not let one user open the request and another decide it. To everybody else an open request is as missing as one that never was, the same
/// 404, before anything is said about a password; the user it belongs to can still read it, approve it and deny it, from any number of tabs.
/// </summary>
[TestFixture]
public class McpConsentBindingTests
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

    private async Task<string> OpenRequestAsync() =>
        OAuthClientHelper.RequestIdOf(await _oauth.AuthorizeAsync(await _oauth.RegisterAsync(), OAuthClientHelper.NewVerifier()));

    private static Task<HttpResponseMessage> ReadAsync(ApiSession user, string requestId) => user.Client.GetAsync($"/api/oauth/requests/{requestId}");

    private static Task<HttpResponseMessage> ApproveWithoutPasswordAsync(ApiSession user, string requestId) =>
        user.Client.PostAsJsonAsync($"/api/oauth/requests/{requestId}/approve", new { access = "read" });

    private static async Task<string> ErrorOfAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonObject>())!["error"]!.GetValue<string>();

    /// <summary>The user the request is bound to in the database; null while nobody has touched it.</summary>
    private async Task<Guid?> BoundUserOfAsync(string requestId)
    {
        var hash = OAuthTokens.Hash(requestId);
        await using var scope = _host.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TabormatDbContext>();
        return await db.OAuthAuthorizationRequests.AsNoTracking().Where(r => r.IdHash == hash).Select(r => r.UserId).SingleAsync();
    }

    // --- who reads it first -----------------------------------------------------------------------------------------------------

    [Test]
    public async Task Read_TheFirstUserToOpenIt_OwnsIt_AndAnotherUserGetsTheAnswerForAMissingRequest()
    {
        var owner = await _host.Factory.RegisterOrganizerAsync();
        var stranger = await _host.Factory.RegisterParentAsync();
        var requestId = await OpenRequestAsync();
        Assert.That(await BoundUserOfAsync(requestId), Is.Null, "nobody has touched it yet");

        var first = await ReadAsync(owner, requestId);
        var second = await ReadAsync(stranger, requestId);
        var missing = await ReadAsync(stranger, new string('a', 43));

        Assert.That(first.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(await BoundUserOfAsync(requestId), Is.EqualTo(owner.UserId));
        Assert.That(second.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        Assert.That(missing.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        Assert.That(await ErrorOfAsync(second), Is.EqualTo(OAuthConsentService.RequestGoneError).And.EqualTo(await ErrorOfAsync(missing)),
            "the same words as for a request that never was, so the answer says nothing about whose it is");
        Assert.That(await BoundUserOfAsync(requestId), Is.EqualTo(owner.UserId), "the stranger did not take it over");
    }

    [Test]
    public async Task Read_TheOwnerFromASecondTab_ReadsItAgain_AndItStaysTheirs()
    {
        var owner = await _host.Factory.RegisterOrganizerAsync();
        var requestId = await OpenRequestAsync();

        Assert.That((await ReadAsync(owner, requestId)).StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That((await ReadAsync(owner, requestId)).StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(await BoundUserOfAsync(requestId), Is.EqualTo(owner.UserId));
    }

    [Test]
    public async Task Read_AnExpiredRequest_AndAForeignOne_AreTheSame404()
    {
        var owner = await _host.Factory.RegisterOrganizerAsync();
        var stranger = await _host.Factory.RegisterParentAsync();
        var foreign = await OpenRequestAsync();
        await ReadAsync(owner, foreign);
        var expired = await OpenRequestAsync();
        await ReadAsync(owner, expired);

        var ofForeign = await ReadAsync(stranger, foreign);
        _host.Time.Advance(TimeSpan.FromMinutes(11));
        var ofExpired = await ReadAsync(owner, expired);

        Assert.That(ofForeign.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        Assert.That(ofExpired.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        Assert.That(await ErrorOfAsync(ofForeign), Is.EqualTo(await ErrorOfAsync(ofExpired)));
    }

    // --- who decides ------------------------------------------------------------------------------------------------------------

    [Test]
    public async Task Approve_ByAnotherUser_Is404_BeforeAnythingIsAskedAboutThePassword_AndTheRequestStaysOpenForItsOwner()
    {
        var owner = await _host.Factory.RegisterOrganizerAsync();
        var stranger = await _host.Factory.RegisterParentAsync();
        // Both sign-ins are older than the window of the password: the stranger would be asked for it (403) if the request were theirs to approve.
        _host.Time.Advance(TimeSpan.FromMinutes(16));
        var requestId = await OpenRequestAsync();
        await ReadAsync(owner, requestId);

        var refused = await ApproveWithoutPasswordAsync(stranger, requestId);
        var refusedWithPassword = await OAuthClientHelper.ApproveAsync(stranger, requestId);

        Assert.That(refused.StatusCode, Is.EqualTo(HttpStatusCode.NotFound), "not 403 with the reauth: the password field is for the owner only");
        Assert.That(await ErrorOfAsync(refused), Is.EqualTo(OAuthConsentService.RequestGoneError));
        Assert.That(refusedWithPassword.StatusCode, Is.EqualTo(HttpStatusCode.NotFound), "not even the right password of the stranger approves it");

        var approved = await OAuthClientHelper.ApproveAsync(owner, requestId);
        Assert.That(approved.StatusCode, Is.EqualTo(HttpStatusCode.OK), "the refusals spent nothing: the owner approves the same request");
    }

    [Test]
    public async Task Approve_ByAnotherUser_ConnectsNothingToThem_AndTheGrantIsTheOwners()
    {
        var owner = await _host.Factory.RegisterOrganizerAsync();
        var stranger = await _host.Factory.RegisterParentAsync();
        var verifier = OAuthClientHelper.NewVerifier();
        var clientId = await _oauth.RegisterAsync();
        var requestId = OAuthClientHelper.RequestIdOf(await _oauth.AuthorizeAsync(clientId, verifier));
        await ReadAsync(owner, requestId);

        Assert.That((await OAuthClientHelper.ApproveAsync(stranger, requestId)).StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        var redirect = await OAuthClientHelper.RedirectOf(await OAuthClientHelper.ApproveAsync(owner, requestId));
        var code = System.Web.HttpUtility.ParseQueryString(redirect.Query)["code"]!;
        var exchanged = await _oauth.ExchangeAsync(new OAuthClientHelper.Authorized(clientId, code, verifier));

        Assert.That(exchanged.Status, Is.EqualTo(HttpStatusCode.OK));
        Assert.That((await owner.Client.GetFromJsonAsync<List<McpGrantResponse>>("/api/mcp/grants"))!, Has.Count.EqualTo(1));
        Assert.That((await stranger.Client.GetFromJsonAsync<List<McpGrantResponse>>("/api/mcp/grants"))!, Is.Empty);
    }

    [Test]
    public async Task Deny_ByAnotherUser_Is404_AndDoesNotSpendTheRequest()
    {
        var owner = await _host.Factory.RegisterOrganizerAsync();
        var stranger = await _host.Factory.RegisterParentAsync();
        var requestId = await OpenRequestAsync();
        await ReadAsync(owner, requestId);

        var refused = await OAuthClientHelper.DenyAsync(stranger, requestId);

        Assert.That(refused.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        Assert.That(await ErrorOfAsync(refused), Is.EqualTo(OAuthConsentService.RequestGoneError));
        Assert.That((await ReadAsync(owner, requestId)).StatusCode, Is.EqualTo(HttpStatusCode.OK), "a stranger cannot close somebody else's request");
        var denied = await OAuthClientHelper.DenyAsync(owner, requestId);
        Assert.That(denied.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That((await OAuthClientHelper.RedirectOf(denied)).Query, Does.Contain("error=access_denied"));
    }

    // --- the first touch is the one that binds, whatever it is -----------------------------------------------------------------

    [Test]
    public async Task Approve_AsTheFirstTouch_BindsTheRequest_AndAnotherUserCannotReadItAfterwards()
    {
        var owner = await _host.Factory.RegisterOrganizerAsync();
        var stranger = await _host.Factory.RegisterParentAsync();
        var requestId = await OpenRequestAsync();

        Assert.That((await OAuthClientHelper.ApproveAsync(owner, requestId)).StatusCode, Is.EqualTo(HttpStatusCode.OK), "a client of the API that never reads it first is not turned away");
        Assert.That(await BoundUserOfAsync(requestId), Is.EqualTo(owner.UserId));
        Assert.That((await ReadAsync(stranger, requestId)).StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
    }

    [Test]
    public async Task Deny_AsTheFirstTouch_BindsTheRequest()
    {
        var owner = await _host.Factory.RegisterOrganizerAsync();
        var stranger = await _host.Factory.RegisterParentAsync();
        var requestId = await OpenRequestAsync();

        Assert.That((await OAuthClientHelper.DenyAsync(owner, requestId)).StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(await BoundUserOfAsync(requestId), Is.EqualTo(owner.UserId));
        Assert.That((await OAuthClientHelper.DenyAsync(stranger, requestId)).StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
    }

    // Of two users who open the same request at the same moment exactly one gets it: the binding is one conditional update, not a read and a write.
    [Test]
    public async Task Read_TwoUsersAtTheSameMoment_OneOwnsItAndTheOtherNothing()
    {
        var one = await _host.Factory.RegisterOrganizerAsync();
        var other = await _host.Factory.RegisterParentAsync();

        for (var round = 0; round < 8; round++)
        {
            var requestId = await OpenRequestAsync();

            var statuses = await Task.WhenAll(ReadAsync(one, requestId), ReadAsync(other, requestId));
            var codes = statuses.Select(r => r.StatusCode).OrderBy(c => (int)c).ToArray();

            Assert.That(codes, Is.EqualTo(new[] { HttpStatusCode.OK, HttpStatusCode.NotFound }), $"round {round}: exactly one of them opens it");
            var winner = statuses[0].StatusCode == HttpStatusCode.OK ? one : other;
            Assert.That(await BoundUserOfAsync(requestId), Is.EqualTo(winner.UserId));
        }
    }

    [Test]
    public async Task Approve_TwoUsersAtTheSameMoment_OnlyOneConsentIsGiven()
    {
        var one = await _host.Factory.RegisterOrganizerAsync();
        var other = await _host.Factory.RegisterParentAsync();
        var requestId = await OpenRequestAsync();

        var results = await Task.WhenAll(OAuthClientHelper.ApproveAsync(one, requestId), OAuthClientHelper.ApproveAsync(other, requestId));

        Assert.That(results.Count(r => r.StatusCode == HttpStatusCode.OK), Is.EqualTo(1));
        Assert.That(results.Count(r => r.StatusCode == HttpStatusCode.NotFound), Is.EqualTo(1));
    }
}
