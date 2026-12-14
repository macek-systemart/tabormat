using Moq;
using Microsoft.Extensions.Time.Testing;
using Microsoft.Extensions.Options;
using Tabormat.Application.Demo;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Services;
using Tabormat.Application.Settings;
using Tabormat.Domain.Entities;
using Tabormat.Shared.Enums;

namespace Tabormat.Tests.Application;

// Audit B3: change-password and the self-service account deletion verified the password with no limit. The check now
// reserves an attempt in the login counters (LoginLockout) before BCrypt, so a locked network is refused without any
// verification and a correct password refunds its attempt at once.
[TestFixture]
public class PasswordConfirmationServiceTests
{
    private const string Network = "203.0.113.9";
    private static readonly DateTime Now = new(2026, 11, 24, 9, 0, 0, DateTimeKind.Utc);

    private Mock<ILoginThrottleRepository> _throttles = null!;
    private Mock<IPasswordHasher> _hasher = null!;
    private PasswordConfirmationService _sut = null!;
    private User _user = null!;
    private List<string> _calls = null!;

    [SetUp]
    public void SetUp()
    {
        _calls = new List<string>();
        _throttles = new Mock<ILoginThrottleRepository>();
        _throttles.Setup(x => x.TryReserveFailureAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<DateTime>(), It.IsAny<CancellationToken>()))
            .Callback(() => _calls.Add("reserve")).ReturnsAsync(true);
        _throttles.Setup(x => x.RecordSuccessAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Callback(() => _calls.Add("refund")).Returns(Task.CompletedTask);
        _hasher = new Mock<IPasswordHasher>();
        _hasher.Setup(x => x.VerifyPassword("right", "hash")).Callback(() => _calls.Add("verify")).Returns(true);
        _hasher.Setup(x => x.VerifyPassword("wrong", "hash")).Callback(() => _calls.Add("verify")).Returns(false);
        _sut = Confirmation(demo: false);
        _user = new User { Id = Guid.NewGuid(), Email = "Rodic@Example.com ", PasswordHash = "hash", Role = UserRole.Parent };
    }

    private PasswordConfirmationService Confirmation(bool demo) =>
        new(_throttles.Object, _hasher.Object, new FakeTimeProvider(new DateTimeOffset(Now)), new DemoMode(Options.Create(new DemoSettings { Enabled = demo })));

    // The counters are keyed by the normalized e-mail, the same key the login uses.
    [Test]
    public async Task Confirm_RightPassword_ReservesBeforeVerifyingAndRefundsTheAttemptAtOnce()
    {
        var result = await _sut.ConfirmAsync(_user, "right", Network);

        Assert.That(result, Is.EqualTo(PasswordConfirmationResult.Confirmed));
        Assert.That(_calls, Is.EqualTo(new[] { "reserve", "verify", "refund" }));
        var key = LoginLockout.AccountKey("rodic@example.com");
        _throttles.Verify(x => x.TryReserveFailureAsync(key, Network, Now, It.IsAny<CancellationToken>()), Times.Once);
        _throttles.Verify(x => x.RecordSuccessAsync(key, Network, It.IsAny<CancellationToken>()), Times.Once);
    }

    // On the public demo the check keys the counters as the login of a demo does (the e-mail with the network), so it never fills the cap of the account.
    [Test]
    public async Task Confirm_OnTheDemo_UsesTheKeyOfTheLoginOfTheDemo()
    {
        _sut = Confirmation(demo: true);

        var result = await _sut.ConfirmAsync(_user, "right", Network);

        Assert.That(result, Is.EqualTo(PasswordConfirmationResult.Confirmed));
        var key = LoginLockout.CounterKey("rodic@example.com", Network, demo: true);
        _throttles.Verify(x => x.TryReserveFailureAsync(key, Network, Now, It.IsAny<CancellationToken>()), Times.Once);
        _throttles.Verify(x => x.RecordSuccessAsync(key, Network, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task Confirm_WrongPassword_KeepsTheReservedAttempt()
    {
        var result = await _sut.ConfirmAsync(_user, "wrong", Network);

        Assert.That(result, Is.EqualTo(PasswordConfirmationResult.Wrong));
        Assert.That(_calls, Is.EqualTo(new[] { "reserve", "verify" }));
    }

    // A locked network gets no BCrypt at all (the CPU cost of a refused attempt is zero), not even for the right password.
    [Test]
    public async Task Confirm_LockedNetwork_RefusesWithoutVerifyingEvenTheRightPassword()
    {
        _throttles.Setup(x => x.TryReserveFailureAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<DateTime>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);

        var result = await _sut.ConfirmAsync(_user, "right", Network);

        Assert.That(result, Is.EqualTo(PasswordConfirmationResult.Locked));
        _hasher.Verify(x => x.VerifyPassword(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
        _throttles.Verify(x => x.RecordSuccessAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }
}
