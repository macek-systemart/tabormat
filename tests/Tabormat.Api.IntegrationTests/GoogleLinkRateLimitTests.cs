using System.Net;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Api.RateLimiting;

namespace Tabormat.Api.IntegrationTests;

// The start of linking a Google account stores a one-time request on the server and reads the secret of the Google client, so it has a budget of its own per
// user ("google-link-start"): the budget follows the account, and one parent's starts do not use up another's. The Google client is the single setting of the
// instance, hence the database of the tests' own.
[NonParallelizable]
public class GoogleLinkRateLimitTests
{
    private IsolatedDatabase _database = null!;
    private TabormatApiFactory _factory = null!;

    [OneTimeSetUp]
    public async Task SetUp()
    {
        _database = new IsolatedDatabase("google_link_limit");
        _factory = new TabormatApiFactory(new Dictionary<string, string?>
        {
            [_database.Setting.Key] = _database.Setting.Value,
            ["RateLimiting:GoogleLinkStartPermitLimit"] = "2",
        });
        await GoogleFlow.SaveClientAsync(await _factory.RegisterOrganizerAsync());
    }

    [OneTimeTearDown]
    public async Task TearDown()
    {
        _factory.Dispose();
        await _database.DisposeAsync();
    }

    private static Task<HttpResponseMessage> StartAsync(ApiSession parent, string ip)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/account/external-logins/google");
        request.Headers.Add(TabormatApiFactory.ClientIpHeader, ip);
        return parent.Client.SendAsync(request);
    }

    [Test]
    public async Task StartingTheLinking_ThirdTimeOfAParent_Is429_AnotherParentIsNotLimited()
    {
        var parent = await _factory.RegisterParentAsync();
        var bystander = await _factory.RegisterParentAsync();
        for (var i = 0; i < 2; i++)
        {
            Assert.That((await StartAsync(parent, $"203.0.113.{200 + i}")).StatusCode, Is.EqualTo(HttpStatusCode.OK), $"start {i + 1}");
        }

        var refused = await StartAsync(parent, "203.0.113.210");

        Assert.Multiple(async () =>
        {
            Assert.That(refused.StatusCode, Is.EqualTo(HttpStatusCode.TooManyRequests), "a new address shares the budget");
            Assert.That(await refused.ErrorAsync(), Is.EqualTo(GoogleLinkRateLimits.StartError));
            Assert.That((await StartAsync(bystander, "203.0.113.200")).StatusCode, Is.EqualTo(HttpStatusCode.OK));
        });
    }
}
