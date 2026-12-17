using Microsoft.Net.Http.Headers;
using Tabormat.Api.ApiKeys;

namespace Tabormat.Api.Middleware;

/// <summary>
/// Defense-in-depth headers for every response (D-041). The API only returns JSON and files, never a page, so its
/// CSP forbids everything and framing; the files of the frontend (the one origin serves both) overwrite the CSP with the policy of the frontend
/// (<see cref="Hosting.FrontendContentSecurityPolicy"/>). Responses to authenticated requests carry <c>Cache-Control: no-store</c>
/// (personal data of children and invoices must not stay in a shared or browser cache); an endpoint that wants its own
/// caching simply overwrites the header. HSTS only outside Development and E2E (plain http there) and only for https
/// requests (behind the reverse proxy the scheme comes from X-Forwarded-Proto, see UseForwardedHeaders).
/// </summary>
public class SecurityHeadersMiddleware
{
    public const string ContentSecurityPolicy = "default-src 'none'; frame-ancestors 'none'";
    // No includeSubDomains: the domain is the organization's (it may be its apex domain), whose other subdomains Tabormat does not run.
    public const string StrictTransportSecurity = "max-age=31536000";
    public const string PermissionsPolicy = "camera=(), microphone=(), geolocation=(), payment=(), usb=()";

    // Scalar (Development only) is a page with its own scripts and styles; it would not render under the API policy.
    private static readonly PathString ScalarPath = new("/scalar");

    private readonly RequestDelegate _next;
    private readonly bool _sendHsts;
    private readonly bool _isDevelopment;

    public SecurityHeadersMiddleware(RequestDelegate next, IHostEnvironment environment)
    {
        _next = next;
        _isDevelopment = environment.IsDevelopment();
        _sendHsts = !_isDevelopment && !environment.IsEnvironment("E2E");
    }

    public Task InvokeAsync(HttpContext context)
    {
        var headers = context.Response.Headers;
        headers.XContentTypeOptions = "nosniff";
        headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
        headers["Permissions-Policy"] = PermissionsPolicy;

        if (!(_isDevelopment && context.Request.Path.StartsWithSegments(ScalarPath)))
        {
            headers.XFrameOptions = "DENY";
            headers.ContentSecurityPolicy = ContentSecurityPolicy;
        }

        if (_sendHsts && context.Request.IsHttps)
        {
            headers.StrictTransportSecurity = StrictTransportSecurity;
        }

        if (context.Request.Headers.ContainsKey(HeaderNames.Authorization) || context.Request.Headers.ContainsKey(ApiKeyAuth.Header))
        {
            headers.CacheControl = "no-store";
        }

        return _next(context);
    }
}
