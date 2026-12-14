using Microsoft.Extensions.Time.Testing;
using Tabormat.Application.Security;

namespace Tabormat.Tests.Application;

/// <summary>
/// B-193: the registration of an address with an account and the forgotten password each send an e-mail to the address anyone types in. The limit of the IP
/// address does not stop a requester with many addresses, so the mailbox of somebody else could be filled; at most three of a kind go to one address an hour.
/// </summary>
[TestFixture]
public class AccountMailLimiterTests
{
    private FakeTimeProvider _time = null!;
    private AccountMailLimiter _limiter = null!;

    [SetUp]
    public void SetUp()
    {
        _time = new FakeTimeProvider(new DateTimeOffset(2026, 12, 11, 8, 0, 0, TimeSpan.Zero));
        _limiter = new AccountMailLimiter(_time);
    }

    [Test]
    public void ThreeOfAKindGoToOneAddressInAnHour_TheFourthDoesNot()
    {
        var taken = Enumerable.Range(0, 4).Select(_ => _limiter.TryAcquire(AccountMail.PasswordReset, "rodic@example.com")).ToList();

        Assert.That(taken, Is.EqualTo(new[] { true, true, true, false }));
    }

    [Test]
    public void TheAddressIsOneWhateverItsCaseAndSpaces()
    {
        _limiter.TryAcquire(AccountMail.PasswordReset, "rodic@example.com");
        _limiter.TryAcquire(AccountMail.PasswordReset, "Rodic@Example.com");
        _limiter.TryAcquire(AccountMail.PasswordReset, "  RODIC@EXAMPLE.COM ");

        Assert.That(_limiter.TryAcquire(AccountMail.PasswordReset, "rodic@example.COM"), Is.False);
    }

    [Test]
    public void TheKindsAndTheAddressesHaveTheirOwnLimits()
    {
        for (var i = 0; i < AccountMailLimiter.PerHour; i++)
        {
            _limiter.TryAcquire(AccountMail.PasswordReset, "rodic@example.com");
        }

        Assert.Multiple(() =>
        {
            Assert.That(_limiter.TryAcquire(AccountMail.ExistingAccountNotice, "rodic@example.com"), Is.True);
            Assert.That(_limiter.TryAcquire(AccountMail.PasswordReset, "jiny@example.com"), Is.True);
        });
    }

    [Test]
    public void TheHourSlides_ASlotComesBackAnHourAfterItWasTaken()
    {
        _limiter.TryAcquire(AccountMail.ExistingAccountNotice, "rodic@example.com");
        _time.Advance(TimeSpan.FromMinutes(20));
        _limiter.TryAcquire(AccountMail.ExistingAccountNotice, "rodic@example.com");
        _limiter.TryAcquire(AccountMail.ExistingAccountNotice, "rodic@example.com");

        _time.Advance(TimeSpan.FromMinutes(39));
        Assert.That(_limiter.TryAcquire(AccountMail.ExistingAccountNotice, "rodic@example.com"), Is.False, "59 minutes after the first");

        _time.Advance(TimeSpan.FromMinutes(1));
        Assert.Multiple(() =>
        {
            Assert.That(_limiter.TryAcquire(AccountMail.ExistingAccountNotice, "rodic@example.com"), Is.True, "an hour after the first");
            Assert.That(_limiter.TryAcquire(AccountMail.ExistingAccountNotice, "rodic@example.com"), Is.False, "the other two are 40 minutes old");
        });
    }

    [Test]
    public void ASlotGivenBack_CanBeTakenAgain_AndTheOthersKeepTheirTimes()
    {
        _limiter.TryAcquire(AccountMail.PasswordReset, "rodic@example.com");
        _time.Advance(TimeSpan.FromMinutes(30));
        _limiter.TryAcquire(AccountMail.PasswordReset, "rodic@example.com");
        _limiter.TryAcquire(AccountMail.PasswordReset, "rodic@example.com");

        _limiter.Release(AccountMail.PasswordReset, "rodic@example.com");

        Assert.That(_limiter.TryAcquire(AccountMail.PasswordReset, "rodic@example.com"), Is.True);
        Assert.That(_limiter.TryAcquire(AccountMail.PasswordReset, "rodic@example.com"), Is.False);
        _time.Advance(TimeSpan.FromMinutes(30));
        Assert.That(_limiter.TryAcquire(AccountMail.PasswordReset, "rodic@example.com"), Is.True, "the slot of the first came back an hour after it was taken");
    }

    [Test]
    public void ReleasingWhatWasNotTaken_ChangesNothing()
    {
        _limiter.Release(AccountMail.PasswordReset, "rodic@example.com");

        var taken = Enumerable.Range(0, 4).Select(_ => _limiter.TryAcquire(AccountMail.PasswordReset, "rodic@example.com")).ToList();

        Assert.That(taken, Is.EqualTo(new[] { true, true, true, false }));
    }

    [Test]
    public void ConcurrentRequests_NeverTakeMoreThanTheLimit()
    {
        var taken = 0;
        Parallel.For(0, 200, _ =>
        {
            if (_limiter.TryAcquire(AccountMail.PasswordReset, "rodic@example.com"))
            {
                Interlocked.Increment(ref taken);
            }
        });

        Assert.That(taken, Is.EqualTo(AccountMailLimiter.PerHour));
    }
}
