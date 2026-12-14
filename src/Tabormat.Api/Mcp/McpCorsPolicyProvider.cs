using Microsoft.AspNetCore.Cors.Infrastructure;
using Microsoft.Extensions.Options;
using Tabormat.Application.Settings;

namespace Tabormat.Api.Mcp;

/// <summary>
/// CORS of the endpoints an AI application may reach from a browser (D-108): <c>/mcp</c>, the metadata under <c>/.well-known</c> and the token, registration
/// and revocation endpoints. A web client such as the inspector of the MCP project or a web version of an assistant calls them cross-origin; their origins
/// are the list <c>Mcp:AllowedOrigins</c>, the same list <see cref="McpOriginMiddleware"/> enforces for <c>/mcp</c>. Everything else keeps the policy of the SPA
/// (its own origin only). No credentials are allowed: the endpoints use a bearer token, never a cookie. <c>/oauth/authorize</c> is a navigation of the
/// browser, not a request of a script, and has no CORS.
/// </summary>
public sealed class McpCorsPolicyProvider : ICorsPolicyProvider
{
    private static readonly PathString[] ProtocolPaths =
        [McpEndpoints.Path, new("/.well-known"), new("/oauth/token"), new("/oauth/register"), new("/oauth/revoke")];

    private readonly DefaultCorsPolicyProvider _spa;
    private readonly CorsPolicy _protocol;

    public McpCorsPolicyProvider(IOptions<CorsOptions> corsOptions, IOptions<McpSettings> settings)
    {
        _spa = new DefaultCorsPolicyProvider(corsOptions);
        _protocol = new CorsPolicyBuilder()
            .WithOrigins(settings.Value.AllowedOrigins)
            .WithMethods("GET", "POST", "DELETE", "OPTIONS")
            .WithHeaders("Authorization", "Content-Type", "Accept", "MCP-Protocol-Version", "Mcp-Session-Id", "Last-Event-ID")
            .WithExposedHeaders("WWW-Authenticate", "Mcp-Session-Id")
            .SetPreflightMaxAge(TimeSpan.FromHours(1))
            .Build();
    }

    public Task<CorsPolicy?> GetPolicyAsync(HttpContext context, string? policyName) =>
        ProtocolPaths.Any(path => context.Request.Path.StartsWithSegments(path))
            ? Task.FromResult<CorsPolicy?>(_protocol)
            : _spa.GetPolicyAsync(context, policyName);
}
