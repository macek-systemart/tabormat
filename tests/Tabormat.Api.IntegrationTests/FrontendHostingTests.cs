using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Tabormat.Api.Hosting;
using Tabormat.Api.IntegrationTests.Infrastructure;

namespace Tabormat.Api.IntegrationTests;

// The API serves the frontend (Blazor WebAssembly) from the same origin: the files, index.html for every route of the application, and the headers of the
// frontend (D-041). The routes of the API must never fall back to the page: an unknown /api/x is not a 200 with HTML.
public partial class FrontendHostingTests
{
    /// <summary>A host that serves the static web assets of the referenced frontend project (a host of another environment than Development does not by itself).</summary>
    private sealed class FrontendFactory : TabormatApiFactory
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.UseStaticWebAssets();
        }
    }

    private static HttpClient HttpsClient(TabormatApiFactory factory) =>
        factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });

    [GeneratedRegex("""<script type="importmap">(?<body>.*?)</script>""", RegexOptions.Singleline)]
    private static partial Regex ImportMap();

    private static string HashOfTheImportMapIn(string html)
    {
        var body = ImportMap().Match(html).Groups["body"].Value.Replace("\r\n", "\n");
        Assert.That(body, Is.Not.Empty, "index.html carries the importmap of the published frontend");
        return $"'sha256-{Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(body)))}'";
    }

    [TestCase("/")]
    [TestCase("/index.html")]
    [TestCase("/auth/login")]
    [TestCase("/organizer/camps")]
    [TestCase("/organizer/camps/3f2c8a2e-6b1f-4c53-a3f0-1d0a8a3a9f10/edit")]
    [TestCase("/setup")]
    [TestCase("/pripojeni-ai")]
    public async Task EveryRouteOfTheApplication_ServesIndexHtml_WithTheHeadersOfTheFrontend(string path)
    {
        using var factory = new FrontendFactory();

        var response = await HttpsClient(factory).GetAsync(path);
        var html = await response.Content.ReadAsStringAsync();

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(response.Content.Headers.ContentType?.MediaType, Is.EqualTo("text/html"));
            Assert.That(html, Does.Contain("<div id=\"app\">"));
            Assert.That(response.Headers.GetValues("X-Content-Type-Options"), Is.EqualTo(new[] { "nosniff" }));
            Assert.That(response.Headers.GetValues("X-Frame-Options"), Is.EqualTo(new[] { "DENY" }));
            Assert.That(response.Headers.GetValues("Referrer-Policy"), Is.EqualTo(new[] { "strict-origin-when-cross-origin" }));
            Assert.That(response.Headers.GetValues("Strict-Transport-Security"), Is.EqualTo(new[] { "max-age=31536000" }));
            Assert.That(response.Headers.GetValues("Permissions-Policy"), Is.EqualTo(new[] { "camera=(), microphone=(), geolocation=(), payment=(), usb=()" }));
            Assert.That(response.Headers.CacheControl?.NoCache, Is.True, "the page names the files of its build and is asked for again");
        });
    }

    [Test]
    public async Task IndexHtml_CarriesTheCspOfTheFrontend_WithTheHashOfTheImportMapItServes()
    {
        using var factory = new FrontendFactory();

        var response = await HttpsClient(factory).GetAsync("/organizer/camps");
        var html = await response.Content.ReadAsStringAsync();
        var csp = response.Headers.GetValues("Content-Security-Policy").Single();

        var directives = csp.Split("; ").ToDictionary(d => d.Split(' ')[0], d => d);
        Assert.Multiple(() =>
        {
            Assert.That(directives["script-src"], Is.EqualTo($"script-src 'self' 'wasm-unsafe-eval' {HashOfTheImportMapIn(html)}"),
                "a stale hash makes the browser block the importmap and the application does not load");
            Assert.That(directives["script-src"], Does.Not.Contain("unsafe-inline"));
            Assert.That(directives["default-src"], Is.EqualTo("default-src 'self'"));
            Assert.That(directives["connect-src"], Is.EqualTo("connect-src 'self'"), "the API is the same origin");
            Assert.That(directives["frame-ancestors"], Is.EqualTo("frame-ancestors 'none'"));
            Assert.That(directives["object-src"], Is.EqualTo("object-src 'none'"));
        });
    }

    [Test]
    public async Task StaticFiles_CarryTheCspOfTheFrontend_AndTheirOwnContentType()
    {
        using var factory = new FrontendFactory();
        var client = HttpsClient(factory);
        var index = await (await client.GetAsync("/")).Content.ReadAsStringAsync();
        var runtime = Regex.Match(index, """src="(?<path>_framework/dotnet\.[A-Za-z0-9]+\.js)"|href="(?<path>_framework/dotnet\.[A-Za-z0-9]+\.js)""");
        Assert.That(runtime.Success, Is.True, "index.html names the fingerprinted runtime");
        var icu = Regex.Match(index, @"\./(?<path>_framework/icudt[^""]*\.dat)");

        var favicon = await client.GetAsync("/favicon.svg");
        var script = await client.GetAsync("/" + runtime.Groups["path"].Value);

        Assert.Multiple(() =>
        {
            Assert.That(favicon.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(favicon.Content.Headers.ContentType?.MediaType, Is.EqualTo("image/svg+xml"));
            Assert.That(script.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(script.Content.Headers.ContentType?.MediaType, Is.EqualTo("text/javascript"));
            Assert.That(favicon.Headers.GetValues("Content-Security-Policy").Single(), Does.StartWith("default-src 'self'; script-src 'self' 'wasm-unsafe-eval' 'sha256-"));
            Assert.That(script.Headers.CacheControl?.NoCache ?? false, Is.False, "a fingerprinted file is never stale");
        });
        if (icu.Success)
        {
            var data = await client.GetAsync("/" + icu.Groups["path"].Value);
            Assert.That(data.StatusCode, Is.EqualTo(HttpStatusCode.OK), "the ICU data (.dat) of the runtime is served");
        }
    }

    // 1.1.0 called a function of tabormat.js that the copy of 1.0.0 in the browser did not have: without Cache-Control the browser guesses how long a copy is good.
    [Test]
    public async Task EveryFileWithoutAFingerprint_IsAskedForAgain_SoAnUpdateNeverRunsWithAnOldOne()
    {
        using var factory = new FrontendFactory();
        var client = HttpsClient(factory);
        var index = await client.GetStringAsync("/");
        var named = Regex.Matches(index, """(?:src|href)="/?(?<path>(?!_framework/|api/)[^"#:]+\.[^"#:]+)" """.Trim()).Select(m => m.Groups["path"].Value);
        string[] paths = [.. named, "js/rich-text.js", "js/passkey.js"];
        Assert.That(paths, Has.Some.StartsWith("js/tabormat.js").And.Some.StartsWith("css/app.css").And.Some.StartsWith("fonts/").And.Some.StartsWith("favicon"));

        foreach (var path in paths)
        {
            var response = await client.GetAsync("/" + path);

            Assert.Multiple(() =>
            {
                Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), path);
                Assert.That(response.Headers.CacheControl?.NoCache, Is.True, path);
                Assert.That(response.Headers.ETag, Is.Not.Null, $"{path}: a copy that is still good costs a 304");
            });
        }
    }

    [Test]
    public async Task ApiResponse_KeepsItsOwnStrictCsp_NextToTheHeadersOfTheFrontend()
    {
        using var factory = new FrontendFactory();

        var response = await HttpsClient(factory).GetAsync("/api/system/version");

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(response.Headers.GetValues("Content-Security-Policy"), Is.EqualTo(new[] { "default-src 'none'; frame-ancestors 'none'" }));
            Assert.That(response.Headers.GetValues("Permissions-Policy"), Is.EqualTo(new[] { "camera=(), microphone=(), geolocation=(), payment=(), usb=()" }));
            Assert.That(response.Headers.GetValues("Strict-Transport-Security"), Is.EqualTo(new[] { "max-age=31536000" }));
        });
    }

    [Test]
    public async Task UnknownApiPath_IsA404WithoutAPage_NotIndexHtml()
    {
        using var factory = new FrontendFactory();
        var organizer = await factory.RegisterOrganizerAsync();

        var response = await organizer.Client.GetAsync("/api/does-not-exist");

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That(response.Content.Headers.ContentType?.MediaType, Is.Not.EqualTo("text/html"));
        });
    }

    [TestCase("api")]
    [TestCase("health")]
    [TestCase("alive")]
    [TestCase("mcp")]
    [TestCase("oauth")]
    [TestCase(".well-known")]
    [TestCase("openapi")]
    [TestCase("scalar")]
    public async Task NoPathOfTheApi_FallsBackToThePage(string prefix)
    {
        using var factory = new FrontendFactory();
        var organizer = await factory.RegisterOrganizerAsync();

        foreach (var path in new[] { $"/{prefix}/does-not-exist", $"/{prefix.ToUpperInvariant()}/does-not-exist/deeper" })
        {
            var response = await organizer.Client.GetAsync(path);
            var body = await response.Content.ReadAsStringAsync();

            Assert.Multiple(() =>
            {
                Assert.That(response.StatusCode, Is.Not.EqualTo(HttpStatusCode.OK), path);
                Assert.That(response.Content.Headers.ContentType?.MediaType, Is.Not.EqualTo("text/html"), path);
                Assert.That(body, Does.Not.Contain("<div id=\"app\">"), path);
            });
        }
    }

    // What only looks like a path of the API (an empty first segment, a parameter, a percent-encoded letter or slash) must not get the page either, whatever
    // the router makes of it: an anonymous caller is told 401, a signed-in one 404, never a 200 with HTML.
    [TestCase("/%61pi/neexistuje")]
    [TestCase("//api/neexistuje")]
    [TestCase("/api;x/neexistuje")]
    [TestCase("/api%2Fneexistuje")]
    [TestCase("//health")]
    public async Task WhatLooksLikeAPathOfTheApi_IsNotThePage(string path)
    {
        using var factory = new FrontendFactory();
        var organizer = await factory.RegisterOrganizerAsync();
        var uri = new Uri(organizer.Client.BaseAddress!.GetLeftPart(UriPartial.Authority) + path);

        foreach (var client in new[] { organizer.Client, factory.CreateClient() })
        {
            var response = await client.GetAsync(uri);
            var body = await response.Content.ReadAsStringAsync();

            Assert.Multiple(() =>
            {
                Assert.That(response.Content.Headers.ContentType?.MediaType, Is.Not.EqualTo("text/html"), path);
                Assert.That(body, Does.Not.Contain("<div id=\"app\">"), path);
            });
        }
    }

    [TestCase("/missing.js")]
    [TestCase("/_framework/missing.wasm")]
    [TestCase("/js/missing.js")]
    public async Task AMissingFile_IsNotThePage(string path)
    {
        using var factory = new FrontendFactory();
        var organizer = await factory.RegisterOrganizerAsync();

        var response = await organizer.Client.GetAsync(path);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
    }

    [Test]
    public async Task OnlyAGetOrHeadOfARouteOfTheApplication_ServesThePage()
    {
        using var factory = new FrontendFactory();
        var organizer = await factory.RegisterOrganizerAsync();

        var post = await organizer.Client.PostAsync("/organizer/camps", new StringContent("{}", Encoding.UTF8, "application/json"));
        var head = await organizer.Client.SendAsync(new HttpRequestMessage(HttpMethod.Head, "/organizer/camps"));

        Assert.Multiple(() =>
        {
            Assert.That(post.StatusCode, Is.Not.EqualTo(HttpStatusCode.OK));
            Assert.That(head.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        });
    }

    // The page takes only GET and HEAD of a path of the application and leaves the rest to the router (a fallback endpoint limited to GET made it answer 405
    // to a write on any path nobody serves, an unknown /api/x included).
    [TestCase("POST")]
    [TestCase("PUT")]
    [TestCase("PATCH")]
    [TestCase("DELETE")]
    public async Task AWriteToAnUnknownPathOfTheApi_IsA404ForASignedInCaller_AndA401ForAnAnonymousOne(string method)
    {
        using var factory = new FrontendFactory();
        var organizer = await factory.RegisterOrganizerAsync();
        var path = "/api/does-not-exist";

        var signedIn = await organizer.Client.SendAsync(new HttpRequestMessage(new HttpMethod(method), path));
        var anonymous = await HttpsClient(factory).SendAsync(new HttpRequestMessage(new HttpMethod(method), path));

        Assert.Multiple(() =>
        {
            Assert.That(signedIn.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            Assert.That(anonymous.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized), "the fallback policy of the API, as before the frontend was served by it");
        });
    }

    [Test]
    public void EveryRouteOfTheApi_StartsWithAPrefixThePageLeavesAlone()
    {
        using var factory = new FrontendFactory();

        var firstSegments = factory.Services.GetServices<EndpointDataSource>()
            .SelectMany(source => source.Endpoints)
            .OfType<RouteEndpoint>()
            .Select(endpoint => endpoint.RoutePattern.RawText!.TrimStart('/').Split('/')[0])
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        Assert.That(firstSegments, Is.Not.Empty);
        Assert.That(firstSegments, Is.All.Matches<string>(segment => FrontendHosting.ApiPathPrefixes.Contains(segment, StringComparer.OrdinalIgnoreCase)),
            "a new route outside these prefixes would be taken by the page, index.html (FrontendHosting.ApiPathPrefixes)");
    }
}
