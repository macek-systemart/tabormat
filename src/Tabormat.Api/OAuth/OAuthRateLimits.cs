using System.Globalization;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using Tabormat.Application.Services;
using Tabormat.Application.Settings;
using Tabormat.Infrastructure.OAuth;

namespace Tabormat.Api.OAuth;

/// <summary>
/// The limits of the OAuth protocol endpoints (D-108), by the network of the client (IPv6 by its /64, <see cref="ClientNetwork"/>): these endpoints are
/// anonymous, and the registration and the authorization write to the database. The limits are the <c>Mcp:*PermitLimit</c> settings per minute. The token
/// endpoint is called by the servers of a vendor on behalf of all its users, so its limit is generous and meant to stop abuse, not to ration a user; for the
/// networks the operator lists as a vendor's (<c>Mcp:TrustedNetworks</c>) every limit here is <c>Mcp:TrustedNetworkFactor</c> times higher (D-112). The answer of
/// a refused request is <c>429</c> with <c>Retry-After</c>.
/// </summary>
public static class OAuthRateLimits
{
    public const string Authorize = "oauth-authorize";
    public const string Token = "oauth-token";
    public const string Register = "oauth-register";
    public const string Revoke = "oauth-revoke";

    /// <summary>The anonymous address of a signed document link (D-113), <c>GET api/mcp/links/{token}</c>.</summary>
    public const string Link = "mcp-link";

    public static void AddPolicies(RateLimiterOptions options)
    {
        options.AddPolicy(Authorize, new NetworkPolicy(Authorize, settings => settings.AuthorizePermitLimit));
        options.AddPolicy(Token, new NetworkPolicy(Token, settings => settings.TokenPermitLimit));
        options.AddPolicy(Register, new NetworkPolicy(Register, settings => settings.RegisterPermitLimit));
        options.AddPolicy(Revoke, new NetworkPolicy(Revoke, settings => settings.RevokePermitLimit));
        options.AddPolicy(Link, new NetworkPolicy(Link, settings => settings.LinkPermitLimit));
    }

    private sealed class NetworkPolicy(string name, Func<McpSettings, int> permitLimit) : IRateLimiterPolicy<string>
    {
        public Func<OnRejectedContext, CancellationToken, ValueTask>? OnRejected => async (context, cancellationToken) =>
        {
            var response = context.HttpContext.Response;
            response.StatusCode = StatusCodes.Status429TooManyRequests;
            if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
            {
                response.Headers.RetryAfter = Math.Ceiling(retryAfter.TotalSeconds).ToString(CultureInfo.InvariantCulture);
            }

            await response.WriteAsJsonAsync(new RateLimitedDocument("rate_limited", "Too many requests. Try again later."), cancellationToken);
        };

        public RateLimitPartition<string> GetPartition(HttpContext httpContext)
        {
            var limit = permitLimit(httpContext.RequestServices.GetRequiredService<IOptions<McpSettings>>().Value)
                * httpContext.RequestServices.GetRequiredService<McpTrustedNetworks>().FactorFor(httpContext.Connection.RemoteIpAddress);
            return RateLimitPartition.GetFixedWindowLimiter($"{name}:{ClientNetwork.PartitionKey(httpContext.Connection.RemoteIpAddress)}", _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = limit,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
            });
        }
    }

    private sealed record RateLimitedDocument(
        [property: JsonPropertyName("error")] string Error,
        [property: JsonPropertyName("error_description")] string ErrorDescription);
}
