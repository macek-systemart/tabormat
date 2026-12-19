using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Infrastructure.OAuth;
using Tabormat.Shared.DTOs;

namespace Tabormat.Api.IntegrationTests.Mcp;

/// <summary>
/// The consent to an AI application gives it lasting access to the account, so it needs the password: a sign-in of the last 15 minutes (the <c>auth_time</c> of the
/// access token, which a refresh does not carry) or the password in the body, checked like the one of a login (D-119). The tests sign in for real and move the clock
/// of the host, so the claim, its mapping on the principal and the check are tried together.
/// </summary>
[TestFixture]
public class McpFreshAuthTests
{
    private const string WrongPassword = "Not-The-Password-1!";

    private static async Task<(string RequestId, OAuthClientHelper Oauth)> OpenRequestAsync(McpTestHost host)
    {
        var oauth = new OAuthClientHelper(host);
        var requestId = OAuthClientHelper.RequestIdOf(await oauth.AuthorizeAsync(await oauth.RegisterAsync(), OAuthClientHelper.NewVerifier()));
        return (requestId, oauth);
    }

    private static Task<HttpResponseMessage> PostApproveAsync(ApiSession user, string requestId, object body) =>
        user.Client.PostAsJsonAsync($"/api/oauth/requests/{requestId}/approve", body);

    private static async Task<JsonObject> BodyOf(HttpResponseMessage response) => (await response.Content.ReadFromJsonAsync<JsonObject>())!;

    private static async Task<bool> PasswordRequiredAsync(ApiSession user, string requestId) =>
        (await user.Client.GetFromJsonAsync<JsonObject>($"/api/oauth/requests/{requestId}"))!["passwordRequired"]!.GetValue<bool>();

    // --- a recent sign-in ---------------------------------------------------------------------------------------------------

    [Test]
    public async Task Approve_RightAfterTheSignIn_NeedsNoPassword()
    {
        using var host = new McpTestHost();
        var user = await host.Factory.RegisterOrganizerAsync();
        var (requestId, _) = await OpenRequestAsync(host);

        Assert.That(await PasswordRequiredAsync(user, requestId), Is.False, "the page shows no password field");
        var approved = await PostApproveAsync(user, requestId, new { access = "read" });

        Assert.That(approved.StatusCode, Is.EqualTo(HttpStatusCode.OK), await approved.Content.ReadAsStringAsync());
    }

    // A login (not the verification of the e-mail) gives the same: the token of a login carries the moment of the sign-in too.
    [Test]
    public async Task Approve_AfterALogin_NeedsNoPassword()
    {
        using var host = new McpTestHost();
        var registered = await host.Factory.RegisterOrganizerAsync();
        host.Time.Advance(TimeSpan.FromHours(2));
        var user = await host.Factory.LoginAsync(registered.Email, Sessions.Password);
        var (requestId, _) = await OpenRequestAsync(host);

        var approved = await PostApproveAsync(user, requestId, new { access = "read" });

        Assert.That(approved.StatusCode, Is.EqualTo(HttpStatusCode.OK), await approved.Content.ReadAsStringAsync());
    }

    // The window is closed at its end: the last moment of it still approves, the first moment after it does not.
    [Test]
    public async Task Approve_TheWindowOfFifteenMinutes_EndsWhereItSaysItDoes()
    {
        using var host = new McpTestHost();
        var user = await host.Factory.RegisterOrganizerAsync();

        // A request lives ten minutes, the window is fifteen: the request is opened late in the window, so it outlives it.
        host.Time.Advance(TimeSpan.FromMinutes(14) + TimeSpan.FromSeconds(55));
        var (requestId, _) = await OpenRequestAsync(host);
        Assert.That(await PasswordRequiredAsync(user, requestId), Is.False);

        host.Time.Advance(TimeSpan.FromSeconds(10));
        Assert.That(await PasswordRequiredAsync(user, requestId), Is.True);
        var refused = await PostApproveAsync(user, requestId, new { access = "read" });
        Assert.That(refused.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
    }

    [Test]
    public async Task Approve_ARecentSignIn_DoesNotLookAtAPasswordSentAlong_AndCountsNoFailure()
    {
        using var host = new McpTestHost();
        var user = await host.Factory.RegisterOrganizerAsync();
        var (requestId, _) = await OpenRequestAsync(host);

        var approved = await PostApproveAsync(user, requestId, new { access = "read", password = WrongPassword });

        Assert.That(approved.StatusCode, Is.EqualTo(HttpStatusCode.OK), "a wrong password is no reason to refuse what needs none");
    }

    // --- an older sign-in -----------------------------------------------------------------------------------------------------

    [TestCase("organizer")]
    [TestCase("parent")]
    public async Task Approve_AnOlderSignIn_WithoutThePassword_Is403WithReauth_AndTheRequestStaysOpen(string role)
    {
        using var host = new McpTestHost();
        var user = role == "parent" ? await host.Factory.RegisterParentAsync() : await host.Factory.RegisterOrganizerAsync();
        host.Time.Advance(TimeSpan.FromMinutes(16));
        var (requestId, _) = await OpenRequestAsync(host);

        Assert.That(await PasswordRequiredAsync(user, requestId), Is.True, "the page shows the password field at once");
        var refused = await PostApproveAsync(user, requestId, new { access = "read" });
        var body = await BodyOf(refused);

        Assert.That(refused.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
        Assert.That(body["error"]!.GetValue<string>(), Is.EqualTo(OAuthConsentService.ReauthRequiredError));
        Assert.That(body["reauth"]!.GetValue<bool>(), Is.True, "the page tells a refused password from every other refusal by this");

        var approved = await PostApproveAsync(user, requestId, new { access = "read", password = Sessions.Password });
        Assert.That(approved.StatusCode, Is.EqualTo(HttpStatusCode.OK), "the refusal spent nothing: the same request is approved with the password");
    }

    // An account made by the sign-in with Google has no password to give: past the window only a new sign-in approves, a password sent along is not tried,
    // and the page learns it from the request (it offers „Přihlásit se znovu“ instead of the password field).
    [Test]
    public async Task Approve_AnAccountWithoutAPassword_AfterAnOlderSignIn_Is403WithSignInAgain_EvenWithAPassword()
    {
        using var host = new McpTestHost();
        var user = await host.Factory.RegisterParentAsync();
        await host.Factory.WithDbAsync(db => db.Users.Where(u => u.Id == user.UserId).ExecuteUpdateAsync(set => set.SetProperty(u => u.HasPassword, false)));
        host.Time.Advance(TimeSpan.FromMinutes(16));
        var (requestId, _) = await OpenRequestAsync(host);

        var request = (await user.Client.GetFromJsonAsync<JsonObject>($"/api/oauth/requests/{requestId}"))!;
        var refused = await PostApproveAsync(user, requestId, new { access = "read", password = Sessions.Password });
        var body = await BodyOf(refused);

        Assert.That(request["signInAgainRequired"]!.GetValue<bool>(), Is.True);
        Assert.That(refused.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
        Assert.That(body["error"]!.GetValue<string>(), Is.EqualTo(OAuthConsentService.SignInAgainError));
    }

    [Test]
    public async Task Approve_AnAccountWithoutAPassword_RightAfterTheSignIn_Approves()
    {
        using var host = new McpTestHost();
        var user = await host.Factory.RegisterParentAsync();
        await host.Factory.WithDbAsync(db => db.Users.Where(u => u.Id == user.UserId).ExecuteUpdateAsync(set => set.SetProperty(u => u.HasPassword, false)));
        var (requestId, _) = await OpenRequestAsync(host);

        var request = (await user.Client.GetFromJsonAsync<JsonObject>($"/api/oauth/requests/{requestId}"))!;
        var approved = await PostApproveAsync(user, requestId, new { access = "read" });

        Assert.That(request["signInAgainRequired"]!.GetValue<bool>(), Is.False);
        Assert.That(approved.StatusCode, Is.EqualTo(HttpStatusCode.OK), await approved.Content.ReadAsStringAsync());
    }

    [Test]
    public async Task Approve_AnOlderSignIn_WithAWrongPassword_Is403WithReauth_AndTheRequestStaysOpen()
    {
        using var host = new McpTestHost();
        var user = await host.Factory.RegisterOrganizerAsync();
        host.Time.Advance(TimeSpan.FromMinutes(16));
        var (requestId, _) = await OpenRequestAsync(host);

        var refused = await PostApproveAsync(user, requestId, new { access = "read", password = WrongPassword });
        var body = await BodyOf(refused);

        Assert.That(refused.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
        Assert.That(body["error"]!.GetValue<string>(), Is.EqualTo(OAuthConsentService.WrongPasswordError));
        Assert.That(body["reauth"]!.GetValue<bool>(), Is.True);
        Assert.That((await OAuthClientHelper.ApproveAsync(user, requestId)).StatusCode, Is.EqualTo(HttpStatusCode.OK), "the right password then approves");
    }

    // The wrong passwords of the approval count in the counters of the login, so the lockout is the one of the login: after the fifth wrong one even the right
    // password is refused (429) for the lockout, and it is still the answer of the password field, not of a lost session.
    [Test]
    public async Task Approve_WrongPasswordsOfAnOlderSignIn_AreCountedLikeThoseOfALogin_AndLockTheNetwork()
    {
        using var host = new McpTestHost();
        var user = await host.Factory.RegisterOrganizerAsync();
        user.Client.DefaultRequestHeaders.Add(TabormatApiFactory.ClientIpHeader, "203.0.113.77");
        host.Time.Advance(TimeSpan.FromMinutes(16));
        var (requestId, _) = await OpenRequestAsync(host);

        for (var attempt = 1; attempt <= Tabormat.Application.Services.LoginLockout.MaxFailuresPerNetwork; attempt++)
        {
            var wrong = await PostApproveAsync(user, requestId, new { access = "read", password = WrongPassword });
            Assert.That(wrong.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden), $"attempt {attempt}");
        }

        var locked = await PostApproveAsync(user, requestId, new { access = "read", password = Sessions.Password });
        var body = await BodyOf(locked);
        Assert.That(locked.StatusCode, Is.EqualTo((HttpStatusCode)429), "the right password does not get through a lockout");
        Assert.That(body["reauth"]!.GetValue<bool>(), Is.True);
        Assert.That(body["error"]!.GetValue<string>(), Is.EqualTo(OAuthConsentService.PasswordLockedError), "the approval has its own sentence: the lock outlasts the request (B-404)");
        Assert.That(body["error"]!.GetValue<string>(), Does.Not.Contain("15 minut"));

        // The same counters stop a login from the same network: the approval is no side door for guessing the password.
        var login = await host.Factory.CreateClient().SendAsync(
            WithIp(HttpMethod.Post, "/api/auth/login", "203.0.113.77", JsonContent.Create(new LoginRequest { Email = user.Email, Password = Sessions.Password })));
        Assert.That(login.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized), "even the right password does not log in from the locked network: one lockout for both");
    }

    // A refresh proves that the refresh token is held, not that the password was typed: the access token it issues has no auth_time, so a stolen session cannot
    // approve an application by renewing itself, however recently it was renewed.
    [Test]
    public async Task Approve_WithAnAccessTokenFromARefresh_IsNotARecentSignIn()
    {
        using var host = new McpTestHost();
        var registered = await host.Factory.RegisterOrganizerAsync();
        var anonymous = host.Factory.CreateClient();
        var login = (await (await anonymous.PostAsJsonAsync("/api/auth/login", new LoginRequest { Email = registered.Email, Password = Sessions.Password }))
            .Content.ReadFromJsonAsync<LoginResponse>())!;
        var refreshed = await anonymous.PostAsJsonAsync("/api/auth/refresh", new RefreshTokenRequest { RefreshToken = login.RefreshToken });
        Assert.That(refreshed.StatusCode, Is.EqualTo(HttpStatusCode.OK), await refreshed.Content.ReadAsStringAsync());
        var token = (await refreshed.Content.ReadFromJsonAsync<LoginResponse>())!.Token;
        var client = host.Factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var viaRefresh = registered with { Client = client, Password = Sessions.Password };
        var (requestId, _) = await OpenRequestAsync(host);

        Assert.That(await PasswordRequiredAsync(viaRefresh, requestId), Is.True, "the login a moment ago does not carry over to the token of the refresh");
        var refused = await PostApproveAsync(viaRefresh, requestId, new { access = "read" });
        Assert.That(refused.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));

        var approved = await PostApproveAsync(viaRefresh, requestId, new { access = "read", password = Sessions.Password });
        Assert.That(approved.StatusCode, Is.EqualTo(HttpStatusCode.OK), "with the password the same session approves");
    }

    // The 403 of the approval is the only one the frontend must not answer with a refresh: it is 403, never 401.
    [Test]
    public async Task Approve_TheRefusalForTheSignIn_IsNeverA401()
    {
        using var host = new McpTestHost();
        var user = await host.Factory.RegisterOrganizerAsync();
        host.Time.Advance(TimeSpan.FromDays(1));
        var (requestId, _) = await OpenRequestAsync(host);

        var refused = await PostApproveAsync(user, requestId, new { access = "read" });

        Assert.That(refused.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
    }

    // --- what needs no password -----------------------------------------------------------------------------------------------

    [Test]
    public async Task Deny_NeedsNoPassword_EvenOfAnOlderSignIn()
    {
        using var host = new McpTestHost();
        var user = await host.Factory.RegisterOrganizerAsync();
        host.Time.Advance(TimeSpan.FromMinutes(30));
        var (requestId, _) = await OpenRequestAsync(host);

        var denied = await OAuthClientHelper.DenyAsync(user, requestId);

        Assert.That(denied.StatusCode, Is.EqualTo(HttpStatusCode.OK), "to say no never asks for anything");
    }

    [Test]
    public async Task Approve_ARequestThatIsGone_Is404_BeforeAnythingIsAskedAboutThePassword()
    {
        using var host = new McpTestHost();
        var user = await host.Factory.RegisterOrganizerAsync();
        host.Time.Advance(TimeSpan.FromMinutes(30));

        var gone = await PostApproveAsync(user, new string('a', 43), new { access = "read" });

        Assert.That(gone.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
    }

    [Test]
    public async Task Approve_APasswordLongerThanTheFieldAllows_IsAModelError()
    {
        using var host = new McpTestHost();
        var user = await host.Factory.RegisterOrganizerAsync();
        var (requestId, _) = await OpenRequestAsync(host);

        var refused = await PostApproveAsync(user, requestId, new { access = "read", password = new string('x', 513) });

        Assert.That(refused.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
    }

    private static HttpRequestMessage WithIp(HttpMethod method, string uri, string ip, HttpContent content)
    {
        var request = new HttpRequestMessage(method, uri) { Content = content };
        request.Headers.Add(TabormatApiFactory.ClientIpHeader, ip);
        return request;
    }
}
