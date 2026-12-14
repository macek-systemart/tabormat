using Microsoft.Extensions.Options;
using Tabormat.Api.Mcp;
using Tabormat.Application.Settings;

namespace Tabormat.Tests.OAuth;

/// <summary>
/// The budget of the effects outside Tabormat that the write tools cause (D-120): the e-mails an hour of one user, counted in recipients. It belongs to the user, not to a grant, and a call
/// that does not fit is refused as a whole.
/// </summary>
[TestFixture]
public class McpWriteLimitsTests
{
    private static McpRateLimiter Limiter(int emailsPerHour = 10) =>
        new(Options.Create(new McpSettings { EmailEffectsPerUserPerHour = emailsPerHour }));

    [Test]
    public void TheEmailBudget_IsSpentInRecipients_NotInCalls()
    {
        using var limiter = Limiter(emailsPerHour: 10);
        var user = Guid.NewGuid();

        Assert.That(limiter.TryAcquireEmail(user, 8, out _), Is.True, "one call with eight recipients costs eight");
        Assert.That(limiter.TryAcquireEmail(user, 3, out _), Is.False, "three more do not fit");
        Assert.That(limiter.TryAcquireEmail(user, 2, out _), Is.True, "the refusal spent nothing, two still fit");
        Assert.That(limiter.TryAcquireEmail(user, 1, out _), Is.False);
    }

    [Test]
    public void ACallThatDoesNotFit_IsRefusedAsAWhole_AndSpendsNothing()
    {
        using var limiter = Limiter(emailsPerHour: 5);
        var user = Guid.NewGuid();

        Assert.That(limiter.TryAcquireEmail(user, 6, out _), Is.False);
        Assert.That(limiter.TryAcquireEmail(user, 5, out _), Is.True, "the whole budget is still there");
    }

    [Test]
    public void ACountAboveTheWholeBudget_IsRefused_NotCutToIt()
    {
        using var limiter = Limiter(emailsPerHour: 5);

        Assert.That(limiter.TryAcquireEmail(Guid.NewGuid(), 500, out _), Is.False, "the e-mails are real: the count has to be the true one");
    }

    [Test]
    public void NoRecipients_CostNothing_AndAreNeverRefused()
    {
        using var limiter = Limiter(emailsPerHour: 1);
        var user = Guid.NewGuid();

        Assert.That(limiter.TryAcquireEmail(user, 0, out _), Is.True);
        Assert.That(limiter.TryAcquireEmail(user, 1, out _), Is.True);
        Assert.That(limiter.TryAcquireEmail(user, 0, out _), Is.True);
    }

    [Test]
    public void TheEmailBudget_IsPerUser()
    {
        using var limiter = Limiter(emailsPerHour: 2);
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();

        Assert.That(limiter.TryAcquireEmail(first, 2, out _), Is.True);
        Assert.That(limiter.TryAcquireEmail(first, 1, out _), Is.False);
        Assert.That(limiter.TryAcquireEmail(second, 2, out _), Is.True);
    }

    [Test]
    public void ARefusedEmailCall_SaysWhenToTryAgain()
    {
        using var limiter = Limiter(emailsPerHour: 1);
        var user = Guid.NewGuid();
        limiter.TryAcquireEmail(user, 1, out _);

        Assert.That(limiter.TryAcquireEmail(user, 1, out var retryAfter), Is.False);
        Assert.That(retryAfter, Is.Not.Null.And.GreaterThan(TimeSpan.Zero).And.LessThanOrEqualTo(TimeSpan.FromHours(1)));
    }
}
