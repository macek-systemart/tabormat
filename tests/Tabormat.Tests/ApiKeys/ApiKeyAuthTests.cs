using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Tabormat.Api.ApiKeys;

namespace Tabormat.Tests.ApiKeys;

/// <summary>Where a key is read from and when the request belongs to the scheme of the keys; the values are no real keys, only their prefix matters here.</summary>
[TestFixture]
public class ApiKeyAuthTests
{
    private static HttpRequest Request(string path, string? authorization = null, params string[] header)
    {
        var request = new DefaultHttpContext().Request;
        request.Path = path;
        if (authorization is not null)
        {
            request.Headers.Authorization = authorization;
        }

        if (header.Length > 0)
        {
            request.Headers[ApiKeyAuth.Header] = header;
        }

        return request;
    }

    [TestCase("Bearer tbm_one", null, ExpectedResult = "tbm_one")]
    [TestCase("bearer   tbm_one ", null, ExpectedResult = "tbm_one")]
    [TestCase(null, "tbm_one", ExpectedResult = "tbm_one")]
    [TestCase("Bearer tbm_one", "tbm_one", ExpectedResult = "tbm_one", TestName = "TheSameKeyTwice_IsOneKey")]
    [TestCase("Basic dXNlcjpwYXNz", "tbm_one", ExpectedResult = "tbm_one", TestName = "TheBasicSignInOfAProxy_StaysOutOfIt")]
    [TestCase("Bearer tbm_one", "a key of another service", ExpectedResult = "tbm_one", TestName = "AForeignXApiKey_StaysOutOfIt")]
    [TestCase("Bearer tbm_one", "tbm_two", ExpectedResult = null, TestName = "TwoKeys_AreNotChosenFrom")]
    [TestCase("Bearer a.jwt.token", "tbm_one", ExpectedResult = null, TestName = "AKeyNextToAnotherToken_IsNotChosenFrom")]
    public string? TheKeyOfARequest(string? authorization, string? header)
    {
        var request = Request("/api/Camps", authorization, header is null ? [] : [header]);

        Assert.That(ApiKeyAuth.SelectScheme(request.HttpContext), Is.EqualTo(ApiKeyAuth.Scheme));
        return ApiKeyAuth.KeyOf(request);
    }

    [TestCase("/api/Camps", "Bearer a.jwt.token", null)]
    [TestCase("/api/Camps", "Bearer tbma_mcp-token", null)]
    [TestCase("/api/Camps", null, "a key of another service")]
    [TestCase("/api/Camps", null, null)]
    [TestCase("/mcp", "Bearer tbm_one", null)]
    [TestCase("/mcp", null, "tbm_one")]
    [TestCase("/apis", "Bearer tbm_one", null)]
    public void ARequestWithoutAKey_OrOutsideTheApi_IsReadAsBefore(string path, string? authorization, string? header)
    {
        var request = Request(path, authorization, header is null ? [] : [header]);

        Assert.That(ApiKeyAuth.SelectScheme(request.HttpContext), Is.Null);
    }

    [Test]
    public void TheClaimsOfAKey_CountOnlyInItsOwnScheme()
    {
        Claim[] claims = [new(ApiKeyAuth.KeyIdClaim, Guid.NewGuid().ToString())];

        Assert.Multiple(() =>
        {
            Assert.That(ApiKeyAuth.KeyIdOf(new ClaimsPrincipal(new ClaimsIdentity(claims, ApiKeyAuth.Scheme))), Is.Not.Null);
            Assert.That(ApiKeyAuth.HidesSensitiveData(new ClaimsPrincipal(new ClaimsIdentity(claims, ApiKeyAuth.Scheme))), Is.True);
            Assert.That(ApiKeyAuth.KeyIdOf(new ClaimsPrincipal(new ClaimsIdentity(claims, "Bearer"))), Is.Null);
            Assert.That(ApiKeyAuth.HidesSensitiveData(new ClaimsPrincipal(new ClaimsIdentity(claims, "Bearer"))), Is.False);
            Assert.That(ApiKeyAuth.HidesSensitiveData(new ClaimsPrincipal(new ClaimsIdentity())), Is.False);
        });
    }
}
