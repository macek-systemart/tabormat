using Microsoft.AspNetCore.Http;
using Tabormat.Api.Hosting;

namespace Tabormat.Tests.Api;

/// <summary>Which requests the API answers with index.html: GET and HEAD of a route of the application, never a path of the API and never a file.</summary>
[TestFixture]
public class FrontendPageRequestTests
{
    private static bool IsPage(string method, string path) =>
        FrontendHosting.IsPageRequest(new DefaultHttpContext { Request = { Method = method, Path = path } });

    [TestCase("GET", "/")]
    [TestCase("HEAD", "/")]
    [TestCase("GET", "/auth/login")]
    [TestCase("HEAD", "/organizer/camps/3f2c8a2e-6b1f-4c53-a3f0-1d0a8a3a9f10/edit")]
    [TestCase("GET", "/pripojeni-ai")]
    [TestCase("GET", "/apiary")]
    [TestCase("GET", "/healthy")]
    [TestCase("GET", "/oauthors")]
    [TestCase("GET", "/organizer/api", Description = "an API prefix that is not the first segment")]
    [TestCase("GET", "/apiary;x", Description = "another word that starts the same, with a parameter")]
    [TestCase("GET", "/organizer;x/camps")]
    [TestCase("GET", "/organizer%2Fcamps", Description = "not an API prefix: the page and its router decide")]
    public void ARouteOfTheApplication_IsAnsweredByThePage(string method, string path)
    {
        Assert.That(IsPage(method, path), Is.True);
    }

    [TestCase("GET", "/api")]
    [TestCase("GET", "/api/")]
    [TestCase("GET", "/api/does-not-exist")]
    [TestCase("GET", "/API/Does-Not-Exist/deeper")]
    [TestCase("HEAD", "/health")]
    [TestCase("GET", "/alive")]
    [TestCase("GET", "/mcp")]
    [TestCase("GET", "/oauth/authorize")]
    [TestCase("GET", "/.well-known/oauth-authorization-server")]
    [TestCase("GET", "/openapi/v1.json")]
    [TestCase("GET", "/scalar/v1")]
    [TestCase("GET", "/API")]
    [TestCase("HEAD", "/api")]
    [TestCase("HEAD", "/api/does-not-exist")]
    public void APathOfTheApi_IsNeverThePage(string method, string path)
    {
        Assert.That(IsPage(method, path), Is.False);
    }

    // What reads as a path of the API once it is decoded or cleaned of its parameters; the page would answer 200 with HTML where the router says 401 or 404.
    [TestCase("GET", "//api/x", Description = "an empty first segment")]
    [TestCase("GET", "//api")]
    [TestCase("GET", "//")]
    [TestCase("HEAD", "//organizer/camps")]
    [TestCase("GET", "/api;x")]
    [TestCase("GET", "/api;x/y")]
    [TestCase("GET", "/health;jsessionid=1")]
    [TestCase("GET", "/%61pi/x", Description = "a decoded letter")]
    [TestCase("GET", "/%41PI/x")]
    [TestCase("GET", "/api%2Fx", Description = "a decoded slash")]
    [TestCase("GET", "/api%2fx")]
    [TestCase("GET", "/%2Ewell-known/x", Description = "a decoded dot")]
    [TestCase("GET", "/mcp%3Bx")]
    public void WhatLooksLikeAPathOfTheApi_IsNeverThePage(string method, string path)
    {
        Assert.That(IsPage(method, path), Is.False);
    }

    [TestCase("GET", "/missing.js")]
    [TestCase("GET", "/api.json", Description = "a file, not the API")]
    [TestCase("HEAD", "/api.json")]
    [TestCase("GET", "/_framework/missing.wasm")]
    [TestCase("GET", "/organizer/logo.png")]
    public void AFileThatIsNotThere_IsNotThePage(string method, string path)
    {
        Assert.That(IsPage(method, path), Is.False);
    }

    [TestCase("POST")]
    [TestCase("PUT")]
    [TestCase("PATCH")]
    [TestCase("DELETE")]
    [TestCase("OPTIONS")]
    public void AnythingButAGetOrAHead_IsLeftToTheRouter(string method)
    {
        Assert.That(IsPage(method, "/organizer/camps"), Is.False);
    }
}
