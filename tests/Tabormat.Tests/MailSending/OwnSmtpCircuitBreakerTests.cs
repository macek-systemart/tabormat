using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Tabormat.Application.Models;
using Tabormat.Infrastructure.MailSending;
using Tabormat.Application.Settings;

namespace Tabormat.Tests.MailSending;

/// <summary>
/// The circuit breaker of the organizer's own SMTP servers (D-095): one failure opens it for 15 minutes, then exactly one e-mail tries the
/// server again; the other e-mails wait meanwhile.
/// </summary>
[TestFixture]
public class OwnSmtpCircuitBreakerTests
{
    private FakeTimeProvider _time = null!;
    private OwnSmtpCircuitBreaker _breaker = null!;
    private const string Server = "server-a";

    [SetUp]
    public void SetUp()
    {
        _time = new FakeTimeProvider(new DateTimeOffset(2026, 12, 2, 8, 0, 0, TimeSpan.Zero));
        _breaker = new OwnSmtpCircuitBreaker(_time, Options.Create(new OwnSmtpSettings()));
    }

    [Test]
    public void UnknownServer_IsAdmitted_AndAdmittedAgainUntilSomethingFails()
    {
        Assert.Multiple(() =>
        {
            Assert.That(_breaker.TryEnter(Server).Allowed, Is.True);
            Assert.That(_breaker.TryEnter(Server).Allowed, Is.True, "a closed breaker lets every e-mail through, also in parallel");
        });
    }

    [Test]
    public void Failure_OpensTheBreakerForFifteenMinutes_AndTurnsTheEmailsAwayWithTheCauseOfTheFailure()
    {
        _breaker.RecordFailure(Server, EmailEventCategories.AuthenticationFailed);

        _time.Advance(TimeSpan.FromMinutes(14) + TimeSpan.FromSeconds(59));
        var justBefore = _breaker.TryEnter(Server);

        Assert.That(justBefore, Is.EqualTo(new BreakerAdmission(false, EmailEventCategories.AuthenticationFailed, TimeSpan.FromSeconds(1))), "it says how long the e-mail waits");
    }

    [Test]
    public void AfterTheFifteenMinutes_ExactlyOneEmailTriesTheServerAgain()
    {
        _breaker.RecordFailure(Server, EmailEventCategories.ConnectionFailed);
        _time.Advance(TimeSpan.FromMinutes(15));

        var first = _breaker.TryEnter(Server);
        var second = _breaker.TryEnter(Server);
        var third = _breaker.TryEnter(Server);

        Assert.Multiple(() =>
        {
            Assert.That(first.Allowed, Is.True, "the trial");
            Assert.That(second, Is.EqualTo(new BreakerAdmission(false, EmailEventCategories.ConnectionFailed, TimeSpan.FromSeconds(10))), "the others wait briefly for the trial");
            Assert.That(third.Allowed, Is.False);
        });
    }

    [Test]
    public void SuccessOfTheTrial_ClosesTheBreaker()
    {
        _breaker.RecordFailure(Server, EmailEventCategories.Timeout);
        _time.Advance(TimeSpan.FromMinutes(15));
        _breaker.TryEnter(Server);

        _breaker.RecordSuccess(Server);

        Assert.Multiple(() =>
        {
            Assert.That(_breaker.TryEnter(Server).Allowed, Is.True);
            Assert.That(_breaker.TryEnter(Server).Allowed, Is.True, "closed: not one trial, every e-mail");
        });
    }

    [Test]
    public void FailureOfTheTrial_OpensTheBreakerForAnotherFifteenMinutes_WithTheNewCause()
    {
        _breaker.RecordFailure(Server, EmailEventCategories.Timeout);
        _time.Advance(TimeSpan.FromMinutes(15));
        _breaker.TryEnter(Server);

        _breaker.RecordFailure(Server, EmailEventCategories.TlsFailed);
        _time.Advance(TimeSpan.FromMinutes(14));
        var during = _breaker.TryEnter(Server);
        _time.Advance(TimeSpan.FromMinutes(1));
        var after = _breaker.TryEnter(Server);

        Assert.Multiple(() =>
        {
            Assert.That(during, Is.EqualTo(new BreakerAdmission(false, EmailEventCategories.TlsFailed, TimeSpan.FromMinutes(1))));
            Assert.That(after.Allowed, Is.True, "a new trial");
        });
    }

    // The trial ended without learning anything (the API stops, the host was refused before connecting): the next e-mail may try.
    [Test]
    public void ReleaseOfTheTrial_LetsTheNextEmailTry()
    {
        _breaker.RecordFailure(Server, EmailEventCategories.ConnectionFailed);
        _time.Advance(TimeSpan.FromMinutes(15));
        _breaker.TryEnter(Server);

        _breaker.Release(Server);

        Assert.That(_breaker.TryEnter(Server).Allowed, Is.True);
    }

    [Test]
    public void ReleaseOfAClosedBreaker_ChangesNothing()
    {
        _breaker.Release(Server);

        Assert.That(_breaker.TryEnter(Server).Allowed, Is.True);
    }

    // A trial that never reported back (it cannot, short of a bug) must not block the server for good: after twice the total timeout another one may go.
    [Test]
    public void TrialThatNeverReportsBack_IsReplacedAfterTwiceTheTotalTimeout()
    {
        _breaker.RecordFailure(Server, EmailEventCategories.ConnectionFailed);
        _time.Advance(TimeSpan.FromMinutes(15));
        _breaker.TryEnter(Server);

        _time.Advance(TimeSpan.FromSeconds(119));
        var stillWaiting = _breaker.TryEnter(Server);
        _time.Advance(TimeSpan.FromSeconds(1));
        var replaced = _breaker.TryEnter(Server);

        Assert.Multiple(() =>
        {
            Assert.That(stillWaiting.Allowed, Is.False);
            Assert.That(replaced.Allowed, Is.True);
        });
    }

    [Test]
    public void Breakers_AreSeparatePerServer()
    {
        _breaker.RecordFailure(Server, EmailEventCategories.ConnectionFailed);

        Assert.Multiple(() =>
        {
            Assert.That(_breaker.TryEnter(Server).Allowed, Is.False);
            Assert.That(_breaker.TryEnter("server-b").Allowed, Is.True);
        });
    }

    [Test]
    public void BreakerPeriod_FollowsTheSettings()
    {
        var breaker = new OwnSmtpCircuitBreaker(_time, Options.Create(new OwnSmtpSettings { BreakerMinutes = 2 }));
        breaker.RecordFailure(Server, EmailEventCategories.Timeout);

        _time.Advance(TimeSpan.FromMinutes(1));
        var during = breaker.TryEnter(Server);
        _time.Advance(TimeSpan.FromMinutes(1));
        var after = breaker.TryEnter(Server);

        Assert.That((during.Allowed, after.Allowed), Is.EqualTo((false, true)));
    }

    [Test]
    public void Key_IsAHashOfHostPortAndLogin_NotTheLogin()
    {
        var key = OwnSmtpCircuitBreaker.KeyFor("SMTP.Example.cz ", 587, "tabor@example.cz");

        Assert.Multiple(() =>
        {
            Assert.That(key, Does.Not.Contain("tabor").And.Not.Contain("example"));
            Assert.That(key, Has.Length.EqualTo(16));
            Assert.That(OwnSmtpCircuitBreaker.KeyFor("smtp.example.cz", 587, "tabor@example.cz"), Is.EqualTo(key), "case and spaces of the host do not matter");
            Assert.That(OwnSmtpCircuitBreaker.KeyFor("smtp.example.cz", 465, "tabor@example.cz"), Is.Not.EqualTo(key));
            Assert.That(OwnSmtpCircuitBreaker.KeyFor("smtp.example.cz", 587, "jiny@example.cz"), Is.Not.EqualTo(key));
        });
    }

    // Several dispatcher tasks may send at once, so the breaker is used by several threads: exactly one of them gets the trial.
    [Test]
    public async Task ManyEmailsAtOnceAfterThePeriod_OnlyOneGetsTheTrial()
    {
        _breaker.RecordFailure(Server, EmailEventCategories.ConnectionFailed);
        _time.Advance(TimeSpan.FromMinutes(15));

        var admissions = await Task.WhenAll(Enumerable.Range(0, 64).Select(_ => Task.Run(() => _breaker.TryEnter(Server))));

        Assert.That(admissions.Count(a => a.Allowed), Is.EqualTo(1));
    }
}
