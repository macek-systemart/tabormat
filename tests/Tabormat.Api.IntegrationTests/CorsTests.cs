using System.Net;
using Tabormat.Api.IntegrationTests.Infrastructure;

namespace Tabormat.Api.IntegrationTests;

// Regrese: API (api.tabormat.cz) a frontend (app.tabormat.cz) jsou různé originy. Bez Access-Control-Expose-Headers
// prohlížeč fetchi skryje Content-Disposition a každý stažený soubor (faktura, export) dostal generický název.
public class CorsTests
{
    private const string FrontendOrigin = "http://localhost:15081"; // Frontend:BaseUrl in TabormatApiFactory

    [Test]
    public async Task CrossOriginResponse_ExposesContentDisposition()
    {
        using var factory = new TabormatApiFactory();
        var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/system/version");
        request.Headers.Add("Origin", FrontendOrigin);

        var response = await client.SendAsync(request);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(response.Headers.TryGetValues("Access-Control-Allow-Origin", out var allowOrigin), Is.True);
        Assert.That(allowOrigin, Does.Contain(FrontendOrigin));
        Assert.That(response.Headers.TryGetValues("Access-Control-Expose-Headers", out var exposed), Is.True,
            "Access-Control-Expose-Headers is missing");
        Assert.That(string.Join(",", exposed!), Does.Contain("Content-Disposition").IgnoreCase);
    }
}
