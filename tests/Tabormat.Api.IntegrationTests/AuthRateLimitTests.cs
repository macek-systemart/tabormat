using System.Net;
using System.Net.Http.Json;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Shared.DTOs;

namespace Tabormat.Api.IntegrationTests;

// Regrese: limiter "auth" byl jedno globální okno pro všechny klienty — 10 požadavků za minutu od kohokoli
// zablokovalo přihlášení celé platformě. Limit teď platí pro klientskou IP.
public class AuthRateLimitTests
{
    private TabormatApiFactory _factory = null!;

    [OneTimeSetUp]
    public void SetUp() =>
        _factory = new TabormatApiFactory(new Dictionary<string, string?> { ["RateLimiting:AuthPermitLimit"] = "3" });

    [OneTimeTearDown]
    public void TearDown() => _factory.Dispose();

    [Test]
    public async Task Limit_IsPerClientIp_SoOneClientCannotLockOutOthers()
    {
        var attacker = _factory.CreateClient();
        attacker.DefaultRequestHeaders.Add(TabormatApiFactory.ClientIpHeader, "203.0.113.10");
        var victim = _factory.CreateClient();
        victim.DefaultRequestHeaders.Add(TabormatApiFactory.ClientIpHeader, "198.51.100.20");
        var badLogin = new LoginRequest { Email = "nobody@tabormat.test", Password = "wrong-password" };

        for (var i = 0; i < 3; i++)
        {
            var allowed = await attacker.PostAsJsonAsync("/api/auth/login", badLogin);
            Assert.That(allowed.StatusCode, Is.Not.EqualTo(HttpStatusCode.TooManyRequests));
        }
        var blocked = await attacker.PostAsJsonAsync("/api/auth/login", badLogin);
        Assert.That(blocked.StatusCode, Is.EqualTo(HttpStatusCode.TooManyRequests));

        await _factory.EnsureAdminAsync();
        var victimLogin = await victim.PostAsJsonAsync("/api/auth/login",
            new LoginRequest { Email = TabormatApiFactory.AdminEmail, Password = TabormatApiFactory.AdminPassword });
        Assert.That(victimLogin.StatusCode, Is.EqualTo(HttpStatusCode.OK));
    }

    // Regrese (security#5, gdpr-email#10): anonymní reset-password neměl rate limit, takže šlo neomezeně
    // posílat požadavky s náhodným tokenem.
    [Test]
    public async Task ResetPassword_IsRateLimitedPerClientIp()
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Add(TabormatApiFactory.ClientIpHeader, "203.0.113.30");
        var request = new ResetPasswordRequest { Token = "neplatny-token", NewPassword = "Nove-Heslo-123!" };

        for (var i = 0; i < 3; i++)
        {
            var allowed = await client.PostAsJsonAsync("/api/auth/reset-password", request);
            Assert.That(allowed.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        }
        var blocked = await client.PostAsJsonAsync("/api/auth/reset-password", request);
        Assert.That(blocked.StatusCode, Is.EqualTo(HttpStatusCode.TooManyRequests));
    }

    // B-030: the anonymous check of a reset link shares the "auth" limit, so it cannot be used to try tokens without end.
    [Test]
    public async Task ValidateResetLink_IsRateLimitedPerClientIp()
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Add(TabormatApiFactory.ClientIpHeader, "203.0.113.40");

        for (var i = 0; i < 3; i++)
        {
            var allowed = await client.PostAsJsonAsync("/api/auth/reset-password/validate", new ValidateResetPasswordTokenRequest { Token = "neplatny-token" });
            Assert.That(allowed.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        }
        var blocked = await client.PostAsJsonAsync("/api/auth/reset-password/validate", new ValidateResetPasswordTokenRequest { Token = "neplatny-token" });
        Assert.That(blocked.StatusCode, Is.EqualTo(HttpStatusCode.TooManyRequests));
    }

    // D-059: the anonymous code check and „Poslat nový kód“ share the "auth" limit per client network, so codes cannot be
    // tried (on top of the 5 attempts per code) nor e-mails sent without end from one network.
    [TestCase("/api/auth/verify-email", "203.0.113.50")]
    [TestCase("/api/auth/resend-code", "203.0.113.51")]
    public async Task EmailVerificationEndpoints_AreRateLimitedPerClientIp(string path, string ip)
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Add(TabormatApiFactory.ClientIpHeader, ip);
        var body = new VerifyEmailRequest { Email = "nobody-rl@tabormat.test", Code = "123456", Password = "Nejake-Heslo-1" };

        for (var i = 0; i < 3; i++)
        {
            var allowed = await client.PostAsJsonAsync(path, body);
            Assert.That(allowed.StatusCode, Is.Not.EqualTo(HttpStatusCode.TooManyRequests));
        }
        var blocked = await client.PostAsJsonAsync(path, body);
        Assert.That(blocked.StatusCode, Is.EqualTo(HttpStatusCode.TooManyRequests));
    }

    // The anonymous ceremony of a passkey sign-in shares the "auth" limit per client network: its start stores a challenge, its end checks a signature.
    [TestCase("/api/auth/passkey/options", "203.0.113.60")]
    [TestCase("/api/auth/passkey/complete", "203.0.113.61")]
    public async Task PasskeySignIn_IsRateLimitedPerClientIp(string path, string ip)
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Add(TabormatApiFactory.ClientIpHeader, ip);
        var body = new PasskeySignInRequest { RequestId = "neplatna-zadost", AssertionJson = "{}" };

        for (var i = 0; i < 3; i++)
        {
            var allowed = await client.PostAsJsonAsync(path, body);
            Assert.That(allowed.StatusCode, Is.Not.EqualTo(HttpStatusCode.TooManyRequests));
        }
        var blocked = await client.PostAsJsonAsync(path, body);
        Assert.That(blocked.StatusCode, Is.EqualTo(HttpStatusCode.TooManyRequests));
    }

    [Test]
    public async Task Health_IsAvailable()
    {
        var response = await _factory.CreateClient().GetAsync("/health");
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
    }

    [Test]
    public async Task Ipv6_ClientsInTheSameSlash64_ShareOneBucket()
    {
        var first = _factory.CreateClient();
        first.DefaultRequestHeaders.Add(TabormatApiFactory.ClientIpHeader, "2001:db8:1:2::10");
        var sameNetwork = _factory.CreateClient();
        sameNetwork.DefaultRequestHeaders.Add(TabormatApiFactory.ClientIpHeader, "2001:db8:1:2:ffff::99");
        var badLogin = new LoginRequest { Email = "nobody6@tabormat.test", Password = "wrong-password" };

        for (var i = 0; i < 3; i++)
        {
            await first.PostAsJsonAsync("/api/auth/login", badLogin);
        }
        var rotated = await sameNetwork.PostAsJsonAsync("/api/auth/login", badLogin);
        Assert.That(rotated.StatusCode, Is.EqualTo(HttpStatusCode.TooManyRequests));
    }

    [TestCase("203.0.113.7", "203.0.113.7")]
    [TestCase("::ffff:203.0.113.7", "203.0.113.7")]
    [TestCase("2001:db8:aaaa:bbbb:1:2:3:4", "2001:db8:aaaa:bbbb::/64")]
    public void PartitionKey_NormalizesAddresses(string input, string expected)
    {
        Assert.That(Tabormat.Application.Services.ClientNetwork.PartitionKey(System.Net.IPAddress.Parse(input)), Is.EqualTo(expected));
    }
}
