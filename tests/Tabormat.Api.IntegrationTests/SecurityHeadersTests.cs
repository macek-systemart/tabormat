using System.Net;
using Tabormat.Api.IntegrationTests.Infrastructure;

namespace Tabormat.Api.IntegrationTests;

// B1/D-041: the headers come from the real pipeline, also on error responses (401) and for authenticated requests.
public class SecurityHeadersTests
{
    [TestCase("/api/system/version", HttpStatusCode.OK)]
    [TestCase("/api/auth/me", HttpStatusCode.Unauthorized)]
    public async Task ApiResponse_CarriesSecurityHeaders(string path, HttpStatusCode expectedStatus)
    {
        using var factory = new TabormatApiFactory();

        var response = await factory.CreateClient().GetAsync(path);

        Assert.That(response.StatusCode, Is.EqualTo(expectedStatus));
        Assert.That(response.Headers.GetValues("X-Content-Type-Options"), Is.EqualTo(new[] { "nosniff" }));
        Assert.That(response.Headers.GetValues("X-Frame-Options"), Is.EqualTo(new[] { "DENY" }));
        Assert.That(response.Headers.GetValues("Referrer-Policy"), Is.EqualTo(new[] { "strict-origin-when-cross-origin" }));
        Assert.That(response.Headers.GetValues("Content-Security-Policy"),
            Is.EqualTo(new[] { "default-src 'none'; frame-ancestors 'none'" }));
    }

    [Test]
    public async Task AuthenticatedApiResponse_IsNotCached()
    {
        using var factory = new TabormatApiFactory();
        var organizer = await factory.RegisterOrganizerAsync();

        var response = await organizer.Client.GetAsync("/api/auth/me");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(response.Headers.CacheControl?.NoStore, Is.True);
    }

    [Test]
    public async Task AnonymousApiResponse_IsNotForcedToNoStore()
    {
        using var factory = new TabormatApiFactory();

        var response = await factory.CreateClient().GetAsync("/api/system/version");

        Assert.That(response.Headers.CacheControl?.NoStore ?? false, Is.False);
    }
}
