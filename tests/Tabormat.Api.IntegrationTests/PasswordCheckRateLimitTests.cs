using System.Net;
using System.Net.Http.Json;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Shared.DTOs;

namespace Tabormat.Api.IntegrationTests;

// Audit B3: besides the lockout (PasswordCheckLockoutTests), change-password and DELETE api/account have the rate limit
// policy "password-check", partitioned per user: the budget follows the account (not the IP address an attacker can
// rotate) and one user's attempts do not use up another's. It counts every request, so the limit is set to 3 here,
// below the lockout threshold of 5 failures, to tell the two protections apart.
public class PasswordCheckRateLimitTests
{
    private const string WrongPassword = "Spatne-Heslo-123!";

    private TabormatApiFactory _factory = null!;

    [OneTimeSetUp]
    public void SetUp() => _factory = new TabormatApiFactory(new Dictionary<string, string?>
    {
        ["RateLimiting:PasswordCheckPermitLimit"] = "3",
    });

    [OneTimeTearDown]
    public void TearDown() => _factory.Dispose();

    [Test]
    public async Task ChangePassword_FourthRequestOfAUser_IsRefusedWith429()
    {
        var parent = await _factory.RegisterParentAsync();
        for (var i = 0; i < 3; i++)
        {
            Assert.That((await ChangePasswordAsync(parent, "203.0.113.90")).StatusCode, Is.EqualTo(HttpStatusCode.BadRequest), $"pokus {i + 1}");
        }

        Assert.That((await ChangePasswordAsync(parent, "203.0.113.90")).StatusCode, Is.EqualTo(HttpStatusCode.TooManyRequests));
    }

    // The budget belongs to the user: rotating the address does not give a new one, and another user on the very same
    // address is not affected. Needs the rate limiter to run after the authentication (it reads the user's identity).
    [Test]
    public async Task ChangePassword_LimitIsPerUser_NotPerAddress()
    {
        var attacked = await _factory.RegisterParentAsync();
        var bystander = await _factory.RegisterParentAsync();
        for (var i = 0; i < 3; i++)
        {
            await ChangePasswordAsync(attacked, $"203.0.113.{100 + i}");
        }

        Assert.That((await ChangePasswordAsync(attacked, "203.0.113.150")).StatusCode, Is.EqualTo(HttpStatusCode.TooManyRequests),
            "the same user from a new address shares his budget");
        Assert.That((await ChangePasswordAsync(bystander, "203.0.113.100")).StatusCode, Is.EqualTo(HttpStatusCode.BadRequest),
            "another user from an address the first one used is not limited");
    }

    // An unauthenticated request (e.g. with an expired access token) is refused 401 by the authorization before any
    // password is checked; the limit must not turn that 401, which makes the frontend refresh the token and retry, into 429.
    [Test]
    public async Task ChangePassword_UnauthenticatedRequests_AreNotLimited_AndKeepTheir401()
    {
        for (var i = 0; i < 6; i++)
        {
            var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/change-password")
            {
                Content = JsonContent.Create(new ChangePasswordRequest { CurrentPassword = WrongPassword, NewPassword = "Zmenene-Heslo-123!" }),
            };
            request.Headers.Add(TabormatApiFactory.ClientIpHeader, "203.0.113.170");
            Assert.That((await _factory.CreateClient().SendAsync(request)).StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized), $"požadavek {i + 1}");
        }
    }

    // One budget for both actions: the account deletion is not a second chance to guess the password.
    [Test]
    public async Task DeleteAccount_SharesTheBudgetWithChangePassword()
    {
        var parent = await _factory.RegisterParentAsync();
        for (var i = 0; i < 3; i++)
        {
            await ChangePasswordAsync(parent, "203.0.113.160");
        }

        var delete = new HttpRequestMessage(HttpMethod.Delete, "/api/account") { Content = JsonContent.Create(new DeleteAccountRequest { Password = WrongPassword }) };
        delete.Headers.Add(TabormatApiFactory.ClientIpHeader, "203.0.113.160");

        Assert.That((await parent.Client.SendAsync(delete)).StatusCode, Is.EqualTo(HttpStatusCode.TooManyRequests));
    }

    private static Task<HttpResponseMessage> ChangePasswordAsync(ApiSession session, string clientIp)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/change-password")
        {
            Content = JsonContent.Create(new ChangePasswordRequest { CurrentPassword = WrongPassword, NewPassword = "Zmenene-Heslo-123!" }),
        };
        request.Headers.Add(TabormatApiFactory.ClientIpHeader, clientIp);
        return session.Client.SendAsync(request);
    }
}
