using Tabormat.Shared;
using R = Tabormat.Shared.RegistrationScheduleRules;

namespace Tabormat.Tests.Shared;

/// <summary>B-014: the registration schedule rules shared by the API and the camp form.</summary>
[TestFixture]
public class RegistrationScheduleRulesTests
{
    private static readonly DateTime Now = new(2027, 3, 1, 10, 0, 0, DateTimeKind.Utc);
    // The event's last day is 10. 7. 2027; the next day starts at 22:00 UTC (CEST).
    private static readonly DateTime EventEndsBefore = new(2027, 7, 10, 22, 0, 0, DateTimeKind.Utc);

    private static IReadOnlyList<(string Field, string Message)> Check(
        DateTime? from, DateTime? to, DateTime? storedFrom = null, DateTime? storedTo = null, DateTime? end = null) =>
        R.Check(from, to, end ?? EventEndsBefore, Now, storedFrom, storedTo);

    [Test]
    public void NoSchedule_IsValid() => Assert.That(Check(null, null), Is.Empty);

    [Test]
    public void FutureOpeningBeforeFutureClosingWithinTheEvent_IsValid() =>
        Assert.That(Check(Now.AddDays(1), Now.AddMonths(1)), Is.Empty);

    [Test]
    public void OnlyAnOpening_OrOnlyAClosing_IsValid()
    {
        Assert.That(Check(Now.AddMinutes(1), null), Is.Empty);
        Assert.That(Check(null, Now.AddMinutes(1)), Is.Empty);
    }

    [TestCase(0, TestName = "Opening_Now_IsInThePast")]
    [TestCase(-60, TestName = "Opening_AnHourAgo_IsInThePast")]
    public void NewOpening_NotInTheFuture_IsRefusedAtTheOpening(int minutes) =>
        Assert.That(Check(Now.AddMinutes(minutes), null), Is.EqualTo(new[] { (R.FromField, R.FromInPastError) }));

    [Test]
    public void NewClosing_InThePast_IsRefusedAtTheClosing() =>
        Assert.That(Check(null, Now.AddMinutes(-1)), Is.EqualTo(new[] { (R.ToField, R.ToInPastError) }));

    // The schedule ran (the opening passed): an edit sends the stored time back and must not fail on it.
    [Test]
    public void StoredTimesThatPassed_KeptAsTheyAre_AreValid()
    {
        var passedFrom = Now.AddDays(-3);
        var passedTo = Now.AddDays(-1);

        Assert.That(Check(passedFrom, Now.AddMonths(1), storedFrom: passedFrom), Is.Empty);
        Assert.That(Check(passedFrom, passedTo, storedFrom: passedFrom, storedTo: passedTo), Is.Empty);
    }

    // Moving a passed opening to another past time is a change, so it must be in the future.
    [Test]
    public void StoredTimeChangedToAnotherPastTime_IsRefused() =>
        Assert.That(Check(Now.AddDays(-2), null, storedFrom: Now.AddDays(-3)), Is.EqualTo(new[] { (R.FromField, R.FromInPastError) }));

    [Test]
    public void ClearingAPassedTime_IsValid() =>
        Assert.That(Check(null, null, storedFrom: Now.AddDays(-3), storedTo: Now.AddDays(-1)), Is.Empty);

    [TestCase(0, TestName = "Closing_AtTheOpening_IsRefused")]
    [TestCase(-60, TestName = "Closing_BeforeTheOpening_IsRefused")]
    public void Closing_NotAfterTheOpening_IsRefusedAtTheClosing(int minutesAfterOpening)
    {
        var from = Now.AddDays(1);

        Assert.That(Check(from, from.AddMinutes(minutesAfterOpening)), Is.EqualTo(new[] { (R.ToField, R.ToNotAfterFromError) }));
    }

    // The registration closes on the last day of the event at the latest (a one-day event may close on its day).
    [Test]
    public void Closing_UntilTheEndOfTheLastDay_IsValid_AfterItIsRefused()
    {
        Assert.That(Check(null, EventEndsBefore), Is.Empty);
        Assert.That(Check(null, EventEndsBefore.AddMinutes(1)), Is.EqualTo(new[] { (R.ToField, R.ToAfterEventError) }));
    }

    [Test]
    public void Opening_AfterTheLastDay_IsRefused() =>
        Assert.That(Check(EventEndsBefore, null), Is.EqualTo(new[] { (R.FromField, R.FromAfterEventError) }));

    // Without a known end (the form reports a missing end date on its own) only the other rules apply.
    [Test]
    public void UnknownEnd_ChecksOnlyTheOtherRules() =>
        Assert.That(R.Check(Now.AddYears(5), Now.AddYears(6), eventEndsBeforeUtc: null, Now), Is.Empty);

    // Both fields are reported at once, each at its own field.
    [Test]
    public void BothTimesInThePast_AreBothReported() =>
        Assert.That(Check(Now.AddDays(-2), Now.AddDays(-1)), Is.EqualTo(new[]
        {
            (R.FromField, R.FromInPastError),
            (R.ToField, R.ToInPastError)
        }));
}
