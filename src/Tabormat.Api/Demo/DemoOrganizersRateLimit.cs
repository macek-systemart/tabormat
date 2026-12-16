using System.Globalization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using Tabormat.Application.Demo;
using Tabormat.Application.Services;
using Tabormat.Application.Settings;

namespace Tabormat.Api.Demo;

/// <summary>
/// The limit of making trial organizations on the demo: <c>Demo:TrialOrganizersPerHour</c> from one network (<see cref="ClientNetwork"/>), a refusal is
/// <c>429</c> with the Czech <c>{ "error": "…" }</c> and <c>Retry-After</c>. Outside a demo nothing is counted: the endpoint is a 404 there, always the same.
/// </summary>
public sealed class DemoOrganizersRateLimit : IRateLimiterPolicy<string>
{
    public const string Name = "demo-organizers";

    public const string Error = "Z vaší sítě se za poslední hodinu založilo příliš mnoho zkušebních organizací. Zkuste to prosím později, nebo použijte ukázkový účet pořadatele.";

    public Func<OnRejectedContext, CancellationToken, ValueTask>? OnRejected => async (context, cancellationToken) =>
    {
        var response = context.HttpContext.Response;
        response.StatusCode = StatusCodes.Status429TooManyRequests;
        if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
        {
            response.Headers.RetryAfter = Math.Ceiling(retryAfter.TotalSeconds).ToString(CultureInfo.InvariantCulture);
        }

        await response.WriteAsJsonAsync(new { error = Error }, cancellationToken);
    };

    public RateLimitPartition<string> GetPartition(HttpContext httpContext)
    {
        if (!httpContext.RequestServices.GetRequiredService<IDemoMode>().IsEnabled)
        {
            return RateLimitPartition.GetNoLimiter("no-demo");
        }

        var limit = httpContext.RequestServices.GetRequiredService<IOptions<DemoSettings>>().Value.TrialOrganizersPerHour;
        return RateLimitPartition.GetFixedWindowLimiter($"{Name}:{ClientNetwork.PartitionKey(httpContext.Connection.RemoteIpAddress)}", _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = limit,
            Window = TimeSpan.FromHours(1),
            QueueLimit = 0,
        });
    }
}
