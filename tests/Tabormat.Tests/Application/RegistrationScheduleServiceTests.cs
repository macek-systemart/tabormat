using Tabormat.Application.Interfaces;
using Tabormat.Application.Services;
using Tabormat.Domain.Entities;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace Tabormat.Tests.Application;

[TestFixture]
public class RegistrationScheduleServiceTests
{
    private Mock<ICampRepository> _mockCampRepository = null!;
    private Mock<ILogger<RegistrationScheduleService>> _mockLogger = null!;
    private Mock<IRegistrationOpeningGuard> _mockOpeningGuard = null!;
    private RegistrationScheduleService _service = null!;

    // The scheduler reads this clock; a past instant, so a service that read the real clock instead would treat
    // every "future" schedule boundary below as already passed
    private static readonly DateTime Now = new(2026, 6, 1, 10, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime OriginalUpdatedAt = Now.AddDays(-30);
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(Now));

    [SetUp]
    public void SetUp()
    {
        _mockCampRepository = new Mock<ICampRepository>();
        _mockLogger = new Mock<ILogger<RegistrationScheduleService>>();
        // Default: the organizer meets every opening condition (the privacy policy)
        _mockOpeningGuard = new Mock<IRegistrationOpeningGuard>();
        _service = new RegistrationScheduleService(_mockCampRepository.Object, _mockOpeningGuard.Object, _mockLogger.Object, _clock);
    }

    private static Camp CreateCamp(bool isRegistrationOpen, DateTime? registrationOpenFrom = null, DateTime? registrationOpenTo = null) => new()
    {
        Id = Guid.NewGuid(),
        OrganizerId = Guid.NewGuid(),
        Name = "Test Camp",
        StartDate = Now.AddMonths(1),
        EndDate = Now.AddMonths(1).AddDays(7),
        Capacity = 50,
        Price = 5000,
        IsRegistrationOpen = isRegistrationOpen,
        RegistrationOpenFrom = registrationOpenFrom,
        RegistrationOpenTo = registrationOpenTo,
        CreatedAt = Now.AddDays(-30),
        UpdatedAt = OriginalUpdatedAt
    };

    private void SetupCamps(params Camp[] camps) =>
        _mockCampRepository
            .Setup(r => r.GetCampsWithScheduledRegistrationAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(camps.ToList());

    // Offsets are minutes relative to the scheduler's clock (null = boundary not set). Registration opens from "from"
    // (inclusive) while "to" is not passed (inclusive) and closes after "to"; a camp already in the target state is
    // left alone (idempotent).
    [TestCase(false, -60, null, true, TestName = "ProcessRegistrationSchedulesAsync_FromReached_Opens")]
    [TestCase(false, 0, null, true, TestName = "ProcessRegistrationSchedulesAsync_FromExactlyNow_Opens")]
    [TestCase(false, 60, null, false, TestName = "ProcessRegistrationSchedulesAsync_FromInFuture_StaysClosed")]
    [TestCase(false, -60, 7 * 24 * 60, true, TestName = "ProcessRegistrationSchedulesAsync_FromReachedAndToInFuture_Opens")]
    [TestCase(false, -60, 0, true, TestName = "ProcessRegistrationSchedulesAsync_FromReachedAndToExactlyNow_Opens")]
    [TestCase(false, -5 * 24 * 60, -24 * 60, false, TestName = "ProcessRegistrationSchedulesAsync_FromAndToPassed_StaysClosed")]
    [TestCase(true, null, -60, false, TestName = "ProcessRegistrationSchedulesAsync_ToPassed_Closes")]
    [TestCase(true, null, 0, true, TestName = "ProcessRegistrationSchedulesAsync_ToExactlyNow_StaysOpen")]
    [TestCase(true, null, 60, true, TestName = "ProcessRegistrationSchedulesAsync_ToInFuture_StaysOpen")]
    [TestCase(true, -60, null, true, TestName = "ProcessRegistrationSchedulesAsync_AlreadyOpenWithFromPassed_NoChange")]
    [TestCase(false, null, -60, false, TestName = "ProcessRegistrationSchedulesAsync_AlreadyClosedWithToPassed_NoChange")]
    public async Task ProcessRegistrationSchedulesAsync_Schedule(bool isOpen, int? fromOffsetMinutes, int? toOffsetMinutes, bool expectedOpen)
    {
        var camp = CreateCamp(isOpen,
            fromOffsetMinutes is { } from ? Now.AddMinutes(from) : null,
            toOffsetMinutes is { } to ? Now.AddMinutes(to) : null);
        SetupCamps(camp);
        var changed = expectedOpen != isOpen;

        var result = await _service.ProcessRegistrationSchedulesAsync();

        Assert.That(camp.IsRegistrationOpen, Is.EqualTo(expectedOpen));
        Assert.That(result, Is.EqualTo(changed ? 1 : 0));
        Assert.That(camp.UpdatedAt, Is.EqualTo(changed ? Now : OriginalUpdatedAt));
        _mockCampRepository.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), changed ? Times.Once() : Times.Never());
    }

    // Regression (domain#2, gdpr-email#0): scheduled opening bypassed the opening conditions (the privacy policy).
    [Test]
    public async Task ProcessRegistrationSchedulesAsync_OpeningConditionsNotMet_KeepsRegistrationClosed()
    {
        var camp = CreateCamp(false, registrationOpenFrom: Now.AddHours(-1));
        SetupCamps(camp);
        _mockOpeningGuard
            .Setup(g => g.EnsureCanOpenAsync(camp, It.IsAny<CancellationToken>()))
            .ReturnsAsync("Nemáte aktivní předplatné.");

        var result = await _service.ProcessRegistrationSchedulesAsync();

        Assert.That(result, Is.EqualTo(0));
        Assert.That(camp.IsRegistrationOpen, Is.False);
        Assert.That(camp.UpdatedAt, Is.EqualTo(OriginalUpdatedAt));
        _mockCampRepository.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    // All changes of one run are saved together; untouched camps stay as they are.
    [Test]
    public async Task ProcessRegistrationSchedulesAsync_SeveralCamps_ChangesDueOnesAndSavesOnce()
    {
        var toOpen = CreateCamp(false, registrationOpenFrom: Now.AddHours(-1));
        var toClose = CreateCamp(true, registrationOpenTo: Now.AddHours(-1));
        var notYet = CreateCamp(false, registrationOpenFrom: Now.AddHours(1));
        SetupCamps(toOpen, toClose, notYet);

        var result = await _service.ProcessRegistrationSchedulesAsync();

        Assert.That(result, Is.EqualTo(2));
        Assert.That(toOpen.IsRegistrationOpen, Is.True);
        Assert.That(toClose.IsRegistrationOpen, Is.False);
        Assert.That(notYet.IsRegistrationOpen, Is.False);
        Assert.That(notYet.UpdatedAt, Is.EqualTo(OriginalUpdatedAt));
        _mockCampRepository.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task ProcessRegistrationSchedulesAsync_NoCampsWithScheduledDates_ReturnsZeroWithoutSaving()
    {
        SetupCamps();

        var result = await _service.ProcessRegistrationSchedulesAsync();

        Assert.That(result, Is.EqualTo(0));
        _mockCampRepository.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }
}
