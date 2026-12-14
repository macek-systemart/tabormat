using System.Security.Claims;
using System.Text.Json;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Tabormat.Api.RateLimiting;

namespace Tabormat.Tests.Api;

/// <summary>
/// The limits of the mailbox that cost something per request (E3a review, D-098): the budget of a fixed window per user (the replies have theirs in
/// <see cref="InboxReplyBudget"/> since D-120) and the downloads of attachments (a number of them at the same time per user, each holds a decoded part in memory).
/// </summary>
[TestFixture]
public class UserRateLimiterPolicyTests
{
    private const string FixedWindowName = "test-fixed-window";

    private static DefaultHttpContext SignedIn(Guid userId) => new()
    {
        User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, userId.ToString())], "test"))
    };

    private static RateLimiter LimiterOf(RateLimitPartition<string> partition) => partition.Factory(partition.PartitionKey);

    [Test]
    public void FixedWindow_AfterThePermitLimit_RefusesTheSameUserOnly()
    {
        var policy = UserRateLimiterPolicy.FixedWindow(FixedWindowName, 2, TimeSpan.FromHours(1), "x");
        var user = Guid.NewGuid();

        using var limiter = LimiterOf(policy.GetPartition(SignedIn(user)));
        using var first = limiter.AttemptAcquire();
        using var second = limiter.AttemptAcquire();
        using var third = limiter.AttemptAcquire();
        using var other = LimiterOf(policy.GetPartition(SignedIn(Guid.NewGuid()))).AttemptAcquire();

        Assert.Multiple(() =>
        {
            Assert.That(first.IsAcquired, Is.True);
            Assert.That(second.IsAcquired, Is.True);
            Assert.That(third.IsAcquired, Is.False, "the third reply of the hour");
            Assert.That(other.IsAcquired, Is.True, "the budget is the user's own");
        });
    }

    [Test]
    public void Concurrency_AllowsAnotherRequestOnceOneFinished()
    {
        var policy = UserRateLimiterPolicy.Concurrency(InboxRateLimits.Download, 1, "x");
        using var limiter = LimiterOf(policy.GetPartition(SignedIn(Guid.NewGuid())));

        var running = limiter.AttemptAcquire();
        using var refused = limiter.AttemptAcquire();
        running.Dispose();
        using var afterwards = limiter.AttemptAcquire();

        Assert.Multiple(() =>
        {
            Assert.That(refused.IsAcquired, Is.False, "two at the same time");
            Assert.That(afterwards.IsAcquired, Is.True, "one after the other");
        });
    }

    [Test]
    public void GetPartition_WithoutASignedInUser_IsNotLimited()
    {
        var policy = UserRateLimiterPolicy.FixedWindow(FixedWindowName, 1, TimeSpan.FromHours(1), "x");

        using var limiter = LimiterOf(policy.GetPartition(new DefaultHttpContext()));

        Assert.That(Enumerable.Range(0, 5).All(_ =>
        {
            using var lease = limiter.AttemptAcquire();
            return lease.IsAcquired;
        }), Is.True, "the authorization refuses him before anything is spent; no 429 instead of the 401");
    }

    [Test]
    public void TwoPolicies_DoNotShareTheBudgetOfAUser()
    {
        var user = Guid.NewGuid();
        var reply = UserRateLimiterPolicy.FixedWindow(FixedWindowName, 1, TimeSpan.FromHours(1), "x");
        var download = UserRateLimiterPolicy.FixedWindow(InboxRateLimits.Download, 1, TimeSpan.FromHours(1), "x");

        Assert.That(reply.GetPartition(SignedIn(user)).PartitionKey, Is.Not.EqualTo(download.GetPartition(SignedIn(user)).PartitionKey));
    }

    [Test]
    public async Task OnRejected_Is429WithTheCzechErrorAndRetryAfter()
    {
        var policy = UserRateLimiterPolicy.FixedWindow(FixedWindowName, 1, TimeSpan.FromHours(1), InboxRateLimits.ReplyError);
        var context = SignedIn(Guid.NewGuid());
        context.Response.Body = new MemoryStream();
        using var limiter = LimiterOf(policy.GetPartition(context));
        using var allowed = limiter.AttemptAcquire();
        using var refused = limiter.AttemptAcquire();

        await policy.OnRejected!(new OnRejectedContext { HttpContext = context, Lease = refused }, CancellationToken.None);

        context.Response.Body.Position = 0;
        using var body = await JsonDocument.ParseAsync(context.Response.Body);
        Assert.Multiple(() =>
        {
            Assert.That(context.Response.StatusCode, Is.EqualTo(StatusCodes.Status429TooManyRequests));
            Assert.That(body.RootElement.GetProperty("error").GetString(), Is.EqualTo(InboxRateLimits.ReplyError));
            Assert.That(int.Parse(context.Response.Headers.RetryAfter.ToString()), Is.InRange(1, 3600));
        });
    }
}
