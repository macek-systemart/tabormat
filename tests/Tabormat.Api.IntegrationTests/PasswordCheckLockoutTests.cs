using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Time.Testing;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Services;
using Tabormat.Shared.DTOs;

namespace Tabormat.Api.IntegrationTests;

// Audit B3: change-password and the self-service account deletion verified the current password with no limit, so a
// stolen access token (XSS, a shared device) gave an unlimited password oracle that bypassed the login lockout, and every
// wrong attempt cost a BCrypt (work factor 12). Both now reserve their attempts in the same counters as the login
// (LoginLockout: 5 failures per network and e-mail, 20 per account, 15 minutes); a locked attempt is refused with 429
// before any verification. The per-user rate limit is PasswordCheckRateLimitTests; the limit is raised here
// (TabormatApiFactory) so that it cannot satisfy these tests instead of the lockout.
public class PasswordCheckLockoutTests
{
    private const string WrongPassword = "Spatne-Heslo-123!";
    private const string NewPassword = "Zmenene-Heslo-123!";
    private const string AttackerNetwork = "203.0.113.80";
    private const string OtherNetwork = "198.51.100.80";

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(DateTime.UtcNow.Date, TimeSpan.Zero));
    private readonly CountingPasswordHasher _hasher = new();
    private TabormatApiFactory _factory = null!;

    [OneTimeSetUp]
    public void SetUp() => _factory = new TabormatApiFactory(configureServices: services =>
    {
        services.RemoveAll<TimeProvider>();
        services.AddSingleton<TimeProvider>(_time);
        services.RemoveAll<IPasswordHasher>();
        services.AddSingleton<IPasswordHasher>(_hasher);
    });

    [OneTimeTearDown]
    public void TearDown() => _factory.Dispose();

    // The sixth attempt is refused although the password is right, from the same network, and costs no BCrypt;
    // another network of the same account is not locked, and the lock ends after 15 minutes.
    [Test]
    public async Task ChangePassword_SixthAttemptFromTheSameNetwork_IsRefusedEvenWithTheRightPassword()
    {
        var parent = await _factory.RegisterParentAsync();
        for (var i = 0; i < 5; i++)
        {
            var failed = await ChangePasswordAsync(parent, WrongPassword, AttackerNetwork);
            Assert.That(failed.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest), $"pokus {i + 1}");
        }
        var verifiedBefore = _hasher.VerifyPasswordCalls;

        var locked = await ChangePasswordAsync(parent, Sessions.Password, AttackerNetwork);

        Assert.That(locked.StatusCode, Is.EqualTo(HttpStatusCode.TooManyRequests));
        Assert.That(await locked.Content.ReadAsStringAsync(), Does.Contain(PasswordConfirmationService.LockedMessage));
        Assert.That(_hasher.VerifyPasswordCalls, Is.EqualTo(verifiedBefore), "zamčený pokus heslo vůbec neověřuje");
        Assert.That((await LoginAsync(parent.Email, Sessions.Password, OtherNetwork)).StatusCode, Is.EqualTo(HttpStatusCode.OK));

        _time.Advance(LoginLockout.NetworkLockoutDuration);
        Assert.That((await ChangePasswordAsync(parent, Sessions.Password, AttackerNetwork)).StatusCode, Is.EqualTo(HttpStatusCode.OK),
            "po 15 minutách zámek skončí");
    }

    // One counter for the login and for the password checks: failures of either add up, a lock applies to both.
    [Test]
    public async Task ChangePassword_UsesTheSameCountersAsTheLogin()
    {
        var parent = await _factory.RegisterParentAsync();
        for (var i = 0; i < 5; i++)
        {
            await ChangePasswordAsync(parent, WrongPassword, AttackerNetwork);
        }

        var loginFromTheLockedNetwork = await LoginAsync(parent.Email, Sessions.Password, AttackerNetwork);
        var loginFromAnotherNetwork = await LoginAsync(parent.Email, Sessions.Password, OtherNetwork);

        Assert.That(loginFromTheLockedNetwork.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized), "pokusy změny hesla zamkly i přihlášení");
        Assert.That(loginFromAnotherNetwork.StatusCode, Is.EqualTo(HttpStatusCode.OK));
    }

    // The right password refunds its attempt: a user is not locked out by his own earlier typos. The fifth attempt
    // would lock the network for 15 minutes; its success clears the network instead.
    [Test]
    public async Task ChangePassword_RightPassword_ResetsTheNetworkCounter()
    {
        var parent = await _factory.RegisterParentAsync();
        for (var i = 0; i < 4; i++)
        {
            await ChangePasswordAsync(parent, WrongPassword, AttackerNetwork);
        }

        var changed = await ChangePasswordAsync(parent, Sessions.Password, AttackerNetwork);
        Assert.That(changed.StatusCode, Is.EqualTo(HttpStatusCode.OK), await changed.Content.ReadAsStringAsync());

        // The change rotated the security stamp: the session continues with the fresh access token from the response.
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue(
            "Bearer", (await changed.Content.ReadFromJsonAsync<LoginResponse>())!.Token);
        var fresh = parent with { Client = client };
        for (var i = 0; i < 5; i++)
        {
            var again = await ChangePasswordAsync(fresh, WrongPassword, AttackerNetwork);
            Assert.That(again.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest), $"po úspěšném ověření se počítá znovu, pokus {i + 1}");
        }
    }

    [Test]
    public async Task DeleteAccount_SixthAttemptFromTheSameNetwork_IsRefusedAndTheAccountSurvives()
    {
        var parent = await _factory.RegisterParentAsync();
        for (var i = 0; i < 5; i++)
        {
            var failed = await DeleteAccountAsync(parent, WrongPassword, AttackerNetwork);
            Assert.That(failed.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest), $"pokus {i + 1}");
        }
        var verifiedBefore = _hasher.VerifyPasswordCalls;

        var locked = await DeleteAccountAsync(parent, Sessions.Password, AttackerNetwork);

        Assert.That(locked.StatusCode, Is.EqualTo(HttpStatusCode.TooManyRequests));
        Assert.That(await locked.Content.ReadAsStringAsync(), Does.Contain(PasswordConfirmationService.LockedMessage));
        Assert.That(_hasher.VerifyPasswordCalls, Is.EqualTo(verifiedBefore), "zamčený pokus heslo vůbec neověřuje");
        Assert.That((await LoginAsync(parent.Email, Sessions.Password, OtherNetwork)).StatusCode, Is.EqualTo(HttpStatusCode.OK));

        var fromTheOwnersNetwork = await DeleteAccountAsync(parent, Sessions.Password, OtherNetwork);
        Assert.That(fromTheOwnersNetwork.StatusCode, Is.EqualTo(HttpStatusCode.NoContent), "jiná síť zamčená není");
    }

    // Wrong attempts at the account deletion and at the change of password share one budget.
    [Test]
    public async Task DeleteAccount_AndChangePassword_ShareTheCounters()
    {
        var parent = await _factory.RegisterParentAsync();
        for (var i = 0; i < 3; i++)
        {
            await ChangePasswordAsync(parent, WrongPassword, AttackerNetwork);
        }
        for (var i = 0; i < 2; i++)
        {
            await DeleteAccountAsync(parent, WrongPassword, AttackerNetwork);
        }

        Assert.That((await ChangePasswordAsync(parent, Sessions.Password, AttackerNetwork)).StatusCode, Is.EqualTo(HttpStatusCode.TooManyRequests));
        Assert.That((await DeleteAccountAsync(parent, Sessions.Password, AttackerNetwork)).StatusCode, Is.EqualTo(HttpStatusCode.TooManyRequests));
    }

    private Task<HttpResponseMessage> ChangePasswordAsync(ApiSession session, string currentPassword, string clientIp, string newPassword = NewPassword) =>
        SendAsync(session, HttpMethod.Post, "/api/auth/change-password", clientIp,
            JsonContent.Create(new ChangePasswordRequest { CurrentPassword = currentPassword, NewPassword = newPassword }));

    private Task<HttpResponseMessage> DeleteAccountAsync(ApiSession session, string password, string clientIp) =>
        SendAsync(session, HttpMethod.Delete, "/api/account", clientIp, JsonContent.Create(new DeleteAccountRequest { Password = password }));

    private static Task<HttpResponseMessage> SendAsync(ApiSession session, HttpMethod method, string url, string clientIp, HttpContent content)
    {
        var request = new HttpRequestMessage(method, url) { Content = content };
        request.Headers.Add(TabormatApiFactory.ClientIpHeader, clientIp);
        return session.Client.SendAsync(request);
    }

    private Task<HttpResponseMessage> LoginAsync(string email, string password, string clientIp)
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Add(TabormatApiFactory.ClientIpHeader, clientIp);
        return client.PostAsJsonAsync("/api/auth/login", new LoginRequest { Email = email, Password = password });
    }
}
