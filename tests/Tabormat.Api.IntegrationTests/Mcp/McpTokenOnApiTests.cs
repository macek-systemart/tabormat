using System.Net;
using System.Net.Http.Headers;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Tabormat.Api.IntegrationTests.Infrastructure;
using Tabormat.Api.Mcp;

namespace Tabormat.Api.IntegrationTests.Mcp;

/// <summary>
/// An MCP access token is a credential of <c>/mcp</c> and of nothing else (D-108): the REST API of the SPA (<c>/api</c>) must answer 401 to it on every protected
/// route, whatever the role of its user and the access it was granted. Two checks hold the door shut from both sides: the policies behind the endpoints never name
/// the MCP scheme (so a policy added later cannot open one), and a real token is sent to every protected route of the API (so a wiring mistake that the policies do
/// not show, such as another default scheme, is caught as well).
/// </summary>
[TestFixture]
public class McpTokenOnApiTests
{
    private McpTestHost _host = null!;
    private OAuthClientHelper _oauth = null!;

    [OneTimeSetUp]
    public void SetUp()
    {
        _host = new McpTestHost();
        _oauth = new OAuthClientHelper(_host);
    }

    [OneTimeTearDown]
    public void TearDown() => _host.Dispose();

    private static readonly string[] ProtocolPrefixes = ["mcp", "oauth", ".well-known"];

    private sealed record Route(string Method, string Path, RouteEndpoint Endpoint);

    /// <summary>The routes of the SPA's API that are not anonymous: what the fallback policy or an <c>[Authorize]</c> protects.</summary>
    private IReadOnlyList<RouteEndpoint> ApiEndpoints() =>
        [.. _host.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Where(endpoint => !ProtocolPrefixes.Any(prefix => (endpoint.RoutePattern.RawText ?? "").TrimStart('/').StartsWith(prefix, StringComparison.OrdinalIgnoreCase)))
            .Where(endpoint => endpoint.Metadata.GetMetadata<IAllowAnonymous>() is null)];

    private static string Concrete(RoutePattern pattern) =>
        "/" + Regex.Replace((pattern.RawText ?? "").TrimStart('/'), @"\{\*?(?<name>[^}:?=]+)(?<constraint>:[^}]*)?\??\}",
            match => match.Groups["constraint"].Value.Contains("guid", StringComparison.OrdinalIgnoreCase) ? Guid.NewGuid().ToString()
                : match.Groups["constraint"].Value.Contains("int", StringComparison.OrdinalIgnoreCase) ? "1"
                : "x");

    private static IEnumerable<Route> Routes(IEnumerable<RouteEndpoint> endpoints) =>
        endpoints.SelectMany(endpoint => (endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods ?? [])
            .Where(method => method is "GET" or "POST" or "PUT" or "PATCH" or "DELETE")
            .Select(method => new Route(method, Concrete(endpoint.RoutePattern), endpoint)));

    [Test]
    public async Task NoPolicyBehindARouteOfTheApi_NamesTheMcpScheme_AndNeitherDoTheDefaultAndTheFallbackPolicy()
    {
        var provider = _host.Services.GetRequiredService<IAuthorizationPolicyProvider>();
        var offenders = new List<string>();

        void Check(string what, AuthorizationPolicy? policy)
        {
            if (policy is not null && policy.AuthenticationSchemes.Contains(McpAuth.Scheme))
            {
                offenders.Add(what);
            }
        }

        Check("default policy", await provider.GetDefaultPolicyAsync());
        Check("fallback policy", await provider.GetFallbackPolicyAsync());
        foreach (var endpoint in ApiEndpoints())
        {
            foreach (var data in endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>())
            {
                if (data.AuthenticationSchemes?.Split(',').Select(s => s.Trim()).Contains(McpAuth.Scheme) == true)
                {
                    offenders.Add($"{endpoint.RoutePattern.RawText}: attribute names the scheme");
                }

                if (!string.IsNullOrEmpty(data.Policy))
                {
                    Check($"{endpoint.RoutePattern.RawText}: policy {data.Policy}", await provider.GetPolicyAsync(data.Policy));
                }
            }
        }

        Assert.That(offenders, Is.Empty, "a route of the SPA's API must not accept the token of an AI client");
        Assert.That(ApiEndpoints().Count, Is.GreaterThan(100), "the sweep found the API (a smaller number means the routes were not enumerated)");
    }

    [Test]
    public void TheMcpScheme_IsNotTheDefaultOfAuthentication()
    {
        var options = _host.Services.GetRequiredService<IOptions<AuthenticationOptions>>().Value;

        Assert.That(new[] { options.DefaultScheme, options.DefaultAuthenticateScheme, options.DefaultChallengeScheme, options.DefaultForbidScheme }, Has.None.EqualTo(McpAuth.Scheme),
            "a route with no scheme of its own is authenticated with the default scheme: it must be the JWT of the SPA");
    }

    [Test]
    public async Task ARealMcpTokenOfEveryRoleAndAccess_IsA401_OnEveryProtectedRouteOfTheApi()
    {
        var organizer = await _host.Factory.RegisterOrganizerAsync();
        var parent = await _host.Factory.RegisterParentAsync();
        var admin = await _host.Factory.LoginAdminAsync();
        var tokens = new List<(string Who, string Access)>
        {
            ("organizer write", (await _oauth.ObtainTokensAsync(organizer, "write")).Access),
            ("parent read", (await _oauth.ObtainTokensAsync(parent, "read")).Access),
            ("admin write", (await _oauth.ObtainTokensAsync(admin, "write")).Access),
        };
        var routes = Routes(ApiEndpoints()).DistinctBy(route => (route.Method, route.Endpoint.RoutePattern.RawText)).ToList();
        var notRefused = new List<string>();
        var protectedCount = 0;

        foreach (var route in routes)
        {
            using var anonymous = Send(route, null);
            var anonymousStatus = (await _host.NoRedirect.SendAsync(anonymous)).StatusCode;
            if (anonymousStatus != HttpStatusCode.Unauthorized)
            {
                // Not behind the fallback policy after all (it answers a request without credentials differently); nothing to compare the token with.
                continue;
            }

            protectedCount++;
            foreach (var (who, token) in tokens)
            {
                using var withToken = Send(route, token);
                var status = (await _host.NoRedirect.SendAsync(withToken)).StatusCode;
                if (status != HttpStatusCode.Unauthorized)
                {
                    notRefused.Add($"{route.Method} {route.Path} with the token of {who}: {(int)status}");
                }
            }
        }

        Assert.That(notRefused, Is.Empty, "the MCP token opened a route of the SPA's API");
        Assert.That(protectedCount, Is.GreaterThan(100), "most routes of the API are protected, and the sweep reached them");
    }

    private static HttpRequestMessage Send(Route route, string? token)
    {
        var request = new HttpRequestMessage(new HttpMethod(route.Method), route.Path);
        if (route.Method is "POST" or "PUT" or "PATCH")
        {
            request.Content = new StringContent("{}", System.Text.Encoding.UTF8, "application/json");
        }

        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        return request;
    }
}
