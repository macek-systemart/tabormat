using System.Threading.RateLimiting;

namespace Tabormat.Api.ApiKeys;

/// <summary>
/// The requests of one key of the REST API per minute (<c>RateLimiting:ApiKeyPermitLimit</c>): by key, not by address, because the address of a service that runs automations is shared by strangers. A
/// refused request costs a permit too. Per process like the other limits; the application runs as one instance.
/// </summary>
public sealed class ApiKeyRateLimiter(int permitLimit) : IDisposable
{
    public const int DefaultPermitLimit = 120;

    private readonly PartitionedRateLimiter<Guid> _limiter = PartitionedRateLimiter.Create<Guid, Guid>(
        keyId => RateLimitPartition.GetFixedWindowLimiter(keyId, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = permitLimit,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0,
        }));

    /// <summary>False (and when to try again) when the key used up its requests of this minute.</summary>
    public bool TryAcquire(Guid keyId, out TimeSpan? retryAfter)
    {
        using var lease = _limiter.AttemptAcquire(keyId);
        retryAfter = !lease.IsAcquired && lease.TryGetMetadata(MetadataName.RetryAfter, out var after) ? after : null;
        return lease.IsAcquired;
    }

    public void Dispose() => _limiter.Dispose();
}
