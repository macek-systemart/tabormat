using System.Net;
using System.Text;
using Tabormat.Api.IntegrationTests.Infrastructure;

namespace Tabormat.Api.IntegrationTests;

// B12: the FallbackPolicy requires an authenticated user for every endpoint that does not say otherwise, so the
// intentionally anonymous ones (health probes, auth, the first-run setup, the catalog of event types) must say it explicitly.
// An empty JSON body makes the model validation answer 400, which is only
// reachable after authorization passed; a policy rejection would be 401.
public class AnonymousAccessTests
{
    [TestCase("/health")]
    [TestCase("/alive")]
    [TestCase("/api/system/version")]
    [TestCase("/api/system/instance")]
    [TestCase("/api/system/branding.css")]
    [TestCase("/api/system/manifest.webmanifest")]
    [TestCase("/api/system/catalog")]
    [TestCase("/api/system/features")]
    public async Task AnonymousGet_OfIntentionallyPublicEndpoint_IsNotRejected(string path)
    {
        using var factory = new TabormatApiFactory();

        var response = await factory.CreateClient().GetAsync(path);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
    }

    [TestCase("/api/auth/register")]
    [TestCase("/api/auth/verify-email")]
    [TestCase("/api/auth/resend-code")]
    [TestCase("/api/auth/login")]
    [TestCase("/api/auth/forgot-password")]
    [TestCase("/api/auth/reset-password")]
    [TestCase("/api/auth/refresh")]
    [TestCase("/api/auth/google/complete")]
    [TestCase("/api/auth/passkey/complete")]
    [TestCase("/api/setup/smtp-test")]
    [TestCase("/api/setup/complete")]
    public async Task AnonymousPost_OfIntentionallyPublicEndpoint_ReachesTheAction(string path)
    {
        using var factory = new TabormatApiFactory();
        using var body = new StringContent("{}", Encoding.UTF8, "application/json");

        var response = await factory.CreateClient().PostAsync(path, body);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
    }

    // The check of a reset link takes its token in the body (B-155); an empty body is an invalid link, not a bad request.
    [Test]
    public async Task AnonymousPost_OfTheResetLinkCheck_AnswersThatTheLinkIsInvalid()
    {
        using var factory = new TabormatApiFactory();
        using var body = new StringContent("{}", Encoding.UTF8, "application/json");

        var response = await factory.CreateClient().PostAsync("/api/auth/reset-password/validate", body);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(await response.Content.ReadAsStringAsync(), Is.EqualTo("{\"isValid\":false}"));
    }

    [TestCase("/api/auth/me")]
    [TestCase("/api/health-insurance-companies")]
    public async Task AnonymousGet_OfProtectedEndpoint_IsUnauthorized(string path)
    {
        using var factory = new TabormatApiFactory();

        var response = await factory.CreateClient().GetAsync(path);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
    }
}
