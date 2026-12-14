using System.Threading.RateLimiting;
using Microsoft.Extensions.Options;
using Tabormat.Application.Settings;

namespace Tabormat.Api.Mcp;

/// <summary>
/// The limits of what one connected AI application may do (D-108), by grant, not by address: a connector of a vendor calls from the servers of the vendor,
/// where many users share a few addresses, and an address would limit the wrong party. Every request to <c>/mcp</c> costs one permit of the read budget
/// (<c>Mcp:ReadPermitLimit</c> per minute) and a tool built from many queries costs more of it (<see cref="McpReadCostAttribute"/>); a call of a tool that writes
/// costs one more of the write budget (<c>Mcp:WritePermitLimit</c> per minute). A partition lives as long as its window is busy (the limiter drops idle ones), so the number of grants does not grow it.
/// </summary>
public sealed class McpRateLimiter : IDisposable
{
    private readonly PartitionedRateLimiter<Guid> _read;
    private readonly PartitionedRateLimiter<Guid> _write;
    private readonly PartitionedRateLimiter<Guid> _email;
    private readonly int _readPermitLimit;
    private readonly int _emailPermitLimit;

    public McpRateLimiter(IOptions<McpSettings> settings)
    {
        _readPermitLimit = settings.Value.ReadPermitLimit;
        _read = Create(_readPermitLimit);
        _write = Create(settings.Value.WritePermitLimit);

        // The e-mails the tools of one user may cause (D-120): by user, not by grant (a second connected application must not double it), counted in recipients, per hour.
        _emailPermitLimit = settings.Value.EmailEffectsPerUserPerHour;
        _email = PartitionedRateLimiter.Create<Guid, Guid>(userId => RateLimitPartition.GetFixedWindowLimiter(userId, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = _emailPermitLimit,
            Window = TimeSpan.FromHours(1),
            QueueLimit = 0,
        }));
    }

    private static PartitionedRateLimiter<Guid> Create(int permitLimit) =>
        PartitionedRateLimiter.Create<Guid, Guid>(grantId => RateLimitPartition.GetFixedWindowLimiter(grantId, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = permitLimit,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0,
        }));

    /// <summary>A request to <c>/mcp</c>; false (and when to retry) when the grant used up the read budget of this minute.</summary>
    public bool TryAcquireRequest(Guid grantId, out TimeSpan? retryAfter) => TryAcquire(_read, grantId, out retryAfter);

    /// <summary>
    /// <paramref name="permits"/> more of the read budget, for a tool that costs more than its request; false (and when to retry) when the grant has less of this minute
    /// left, and then nothing is spent. A cost above the whole limit is the whole limit (a limiter refuses to hand out more than it has, which would be an exception
    /// instead of an answer), so with a small limit a costly tool runs once a minute instead of never.
    /// </summary>
    public bool TryAcquireRead(Guid grantId, int permits, out TimeSpan? retryAfter) =>
        TryAcquire(_read, grantId, Math.Min(permits, _readPermitLimit), out retryAfter);

    /// <summary>A call of a tool that writes; false (and when to retry) when the grant used up the write budget of this minute.</summary>
    public bool TryAcquireWrite(Guid grantId, out TimeSpan? retryAfter) => TryAcquire(_write, grantId, out retryAfter);

    /// <summary>
    /// <paramref name="recipients"/> e-mails the tools of the user cause; false (and when to retry) when the user has less of this hour left, and then nothing is spent. Unlike
    /// the read budget a count above the whole limit is refused, not cut: the e-mails are real, so the count has to be the true one.
    /// </summary>
    public bool TryAcquireEmail(Guid userId, int recipients, out TimeSpan? retryAfter)
    {
        retryAfter = null;
        if (recipients <= 0)
        {
            return true;
        }

        return recipients <= _emailPermitLimit && TryAcquire(_email, userId, recipients, out retryAfter);
    }

    private static bool TryAcquire(PartitionedRateLimiter<Guid> limiter, Guid grantId, out TimeSpan? retryAfter) =>
        TryAcquire(limiter, grantId, 1, out retryAfter);

    private static bool TryAcquire(PartitionedRateLimiter<Guid> limiter, Guid grantId, int permits, out TimeSpan? retryAfter)
    {
        using var lease = limiter.AttemptAcquire(grantId, permits);
        if (lease.IsAcquired)
        {
            retryAfter = null;
            return true;
        }

        retryAfter = lease.TryGetMetadata(MetadataName.RetryAfter, out var after) ? after : null;
        return false;
    }

    public void Dispose()
    {
        _read.Dispose();
        _write.Dispose();
        _email.Dispose();
    }
}
