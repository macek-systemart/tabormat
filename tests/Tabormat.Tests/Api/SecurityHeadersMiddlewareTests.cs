using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Hosting;
using Moq;
using Tabormat.Api.Middleware;

namespace Tabormat.Tests.Api;

/// <summary>B1/D-041: security headers of every API response; HSTS only over https outside Development and E2E.</summary>
[TestFixture]
public class SecurityHeadersMiddlewareTests
{
    private static async Task<HttpContext> InvokeAsync(
        string environment, string path = "/api/camps", string scheme = "http", string? authorization = null,
        string? ownCacheControl = null)
    {
        var env = new Mock<IHostEnvironment>();
        env.SetupGet(e => e.EnvironmentName).Returns(environment);
        var context = new DefaultHttpContext();
        context.Request.Path = path;
        context.Request.Scheme = scheme;
        if (authorization is not null)
        {
            context.Request.Headers.Authorization = authorization;
        }
        var middleware = new SecurityHeadersMiddleware(ctx =>
        {
            if (ownCacheControl is not null)
            {
                ctx.Response.Headers.CacheControl = ownCacheControl;
            }
            return Task.CompletedTask;
        }, env.Object);

        await middleware.InvokeAsync(context);

        return context;
    }

    [TestCase("Production")]
    [TestCase("Staging")]
    [TestCase("Development")]
    [TestCase("E2E")]
    public async Task Response_CarriesTheApiSecurityHeaders(string environment)
    {
        var headers = (await InvokeAsync(environment)).Response.Headers;

        Assert.That(headers.XContentTypeOptions.ToString(), Is.EqualTo("nosniff"));
        Assert.That(headers["Referrer-Policy"].ToString(), Is.EqualTo("strict-origin-when-cross-origin"));
        Assert.That(headers.XFrameOptions.ToString(), Is.EqualTo("DENY"));
        Assert.That(headers.ContentSecurityPolicy.ToString(), Is.EqualTo("default-src 'none'; frame-ancestors 'none'"));
        Assert.That(headers["Permissions-Policy"].ToString(), Is.EqualTo("camera=(), microphone=(), geolocation=(), payment=(), usb=()"));
    }

    [TestCase("Production", "https", true)]
    [TestCase("Staging", "https", true)]
    [TestCase("Production", "http", false, Description = "HSTS is ignored over plain http")]
    [TestCase("Development", "https", false)]
    [TestCase("E2E", "https", false)]
    public async Task Hsts_IsSentOnlyOverHttpsOutsideDevelopmentAndE2E(string environment, string scheme, bool expected)
    {
        var headers = (await InvokeAsync(environment, scheme: scheme)).Response.Headers;

        Assert.That(headers.ContainsKey("Strict-Transport-Security"), Is.EqualTo(expected));
        if (expected)
        {
            // The domain belongs to the organization running the box (it may be its apex domain), not to Tabormat: no includeSubDomains.
            Assert.That(headers.StrictTransportSecurity.ToString(), Is.EqualTo("max-age=31536000"));
        }
    }

    [Test]
    public async Task AuthenticatedRequest_ResponseIsNotCached()
    {
        var headers = (await InvokeAsync("Production", authorization: "Bearer token")).Response.Headers;

        Assert.That(headers.CacheControl.ToString(), Is.EqualTo("no-store"));
    }

    [Test]
    public async Task AnonymousRequest_ResponseKeepsItsDefaultCaching()
    {
        var headers = (await InvokeAsync("Production")).Response.Headers;

        Assert.That(headers.ContainsKey("Cache-Control"), Is.False);
    }

    [Test]
    public async Task Endpoint_CanOverrideNoStoreWithItsOwnCaching()
    {
        var headers = (await InvokeAsync("Production", authorization: "Bearer token", ownCacheControl: "private, max-age=60"))
            .Response.Headers;

        Assert.That(headers.CacheControl.ToString(), Is.EqualTo("private, max-age=60"));
    }

    [TestCase("Development", "/scalar/v1", false)]
    [TestCase("Development", "/api/camps", true)]
    [TestCase("Production", "/scalar/v1", true)]
    public async Task Csp_SkipsOnlyTheDevelopmentScalarPage(string environment, string path, bool expected)
    {
        var headers = (await InvokeAsync(environment, path)).Response.Headers;

        Assert.That(headers.ContainsKey("Content-Security-Policy"), Is.EqualTo(expected));
        Assert.That(headers.XContentTypeOptions.ToString(), Is.EqualTo("nosniff"));
    }
}
