using System.Net;
using Tabormat.Api.IntegrationTests.Infrastructure;

namespace Tabormat.Api.IntegrationTests;

// The start of adding a passkey keeps a ceremony on the server, so it has a budget of its own per user ("passkey-register"): the budget follows the
// account, and one parent's starts do not use up another's.
public class PasskeyRateLimitTests
{
    private TabormatApiFactory _factory = null!;

    [OneTimeSetUp]
    public void SetUp() => _factory = new TabormatApiFactory(new Dictionary<string, string?> { ["RateLimiting:PasskeyRegisterPermitLimit"] = "2" });

    [OneTimeTearDown]
    public void TearDown() => _factory.Dispose();

    private static Task<HttpResponseMessage> StartAsync(ApiSession parent, string ip)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/account/passkeys/options");
        request.Headers.Add(TabormatApiFactory.ClientIpHeader, ip);
        return parent.Client.SendAsync(request);
    }

    [Test]
    public async Task StartingToAddAPasskey_ThirdTimeOfAParent_Is429_AnotherParentIsNotLimited()
    {
        var parent = await _factory.RegisterParentAsync();
        var bystander = await _factory.RegisterParentAsync();
        for (var i = 0; i < 2; i++)
        {
            Assert.That((await StartAsync(parent, $"203.0.113.{200 + i}")).StatusCode, Is.EqualTo(HttpStatusCode.OK), $"start {i + 1}");
        }

        Assert.That((await StartAsync(parent, "203.0.113.210")).StatusCode, Is.EqualTo(HttpStatusCode.TooManyRequests), "a new address shares the budget");
        Assert.That((await StartAsync(bystander, "203.0.113.200")).StatusCode, Is.EqualTo(HttpStatusCode.OK));
    }
}
