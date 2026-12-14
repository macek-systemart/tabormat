using Tabormat.Application.Services;
using Tabormat.Domain.Entities;
using Tabormat.Shared.Enums;
using Tabormat.Tests.TestDoubles;

using CampApplication = Tabormat.Domain.Entities.Application;

namespace Tabormat.Tests.Application;

/// <summary>What a parent may change in an application and until when (D-143): the deadline is a Prague calendar day, inclusive, and the mode follows the status.</summary>
[TestFixture]
public class ParentEditWindowTests
{
    private static Camp CampStarting(DateTime start, DateTime? deadline = null)
    {
        var camp = TestEntities.Camp(Guid.NewGuid(), startDate: DateTime.SpecifyKind(start, DateTimeKind.Utc));
        camp.ParentEditDeadline = deadline is null ? null : DateTime.SpecifyKind(deadline.Value, DateTimeKind.Utc);
        return camp;
    }

    private static CampApplication Sent(Camp camp, ApplicationStatus status) =>
        TestEntities.Application(Guid.NewGuid(), camp, Guid.NewGuid(), status, submittedAt: new DateTime(2026, 1, 5, 10, 0, 0, DateTimeKind.Utc));

    private static DateTime Utc(int year, int month, int day, int hour = 0, int minute = 0, int second = 0) =>
        new(year, month, day, hour, minute, second, DateTimeKind.Utc);

    [Test]
    public void TheDefaultDeadline_IsThreeDaysBeforeTheStart()
    {
        var camp = CampStarting(new DateTime(2026, 7, 20));

        Assert.That(ParentEditWindow.DeadlineDay(camp), Is.EqualTo(new DateTime(2026, 7, 17)));
    }

    [Test]
    public void ADeadlineTheOrganizerSet_WinsOverTheDefault()
    {
        var camp = CampStarting(new DateTime(2026, 7, 20), deadline: new DateTime(2026, 7, 1));

        Assert.That(ParentEditWindow.DeadlineDay(camp), Is.EqualTo(new DateTime(2026, 7, 1)));
    }

    // The deadline is the whole Prague day: a parent in summer time changes the application until 23:59:59 Prague (21:59:59 UTC), in winter time until 22:59:59 UTC.
    [TestCase(2026, 7, 10, 21, 59, 59, true, Description = "summer, the last second of the deadline day")]
    [TestCase(2026, 7, 10, 22, 0, 0, false, Description = "summer, midnight Prague: the next day")]
    [TestCase(2026, 7, 9, 22, 0, 0, true, Description = "summer, midnight Prague of the deadline day itself")]
    [TestCase(2026, 12, 10, 22, 59, 59, true, Description = "winter, the last second of the deadline day")]
    [TestCase(2026, 12, 10, 23, 0, 0, false, Description = "winter, midnight Prague: the next day")]
    public void TheDeadline_IsAPragueCalendarDay_InclusiveToItsLastSecond(int year, int month, int day, int hour, int minute, int second, bool open)
    {
        var deadline = month == 7 ? new DateTime(2026, 7, 10) : new DateTime(2026, 12, 10);
        var camp = CampStarting(deadline.AddDays(20), deadline);

        Assert.That(ParentEditWindow.IsOpen(camp, Utc(year, month, day, hour, minute, second)), Is.EqualTo(open));
    }

    [Test]
    public void ADeadlineStoredAsTheDateAtMidnightUtc_IsTheSameDayInPrague()
    {
        // The calendar dates are stored as the day at 00:00 UTC (which is 01:00 or 02:00 in Prague): the day must not move.
        var camp = CampStarting(new DateTime(2026, 8, 1), new DateTime(2026, 7, 15));

        Assert.That(ParentEditWindow.DeadlineDay(camp), Is.EqualTo(new DateTime(2026, 7, 15)));
    }

    private static IEnumerable<TestCaseData> Modes()
    {
        // status, sent, deadline passed -> mode
        yield return new TestCaseData(ApplicationStatus.New, false, false, ApplicationEditMode.Full).SetName("a draft is the parent's whole");
        yield return new TestCaseData(ApplicationStatus.New, false, true, ApplicationEditMode.Full).SetName("a draft is not bound by the deadline");
        yield return new TestCaseData(ApplicationStatus.New, true, false, ApplicationEditMode.AfterSubmit).SetName("a sent application that waits is open to the marked changes");
        yield return new TestCaseData(ApplicationStatus.New, true, true, ApplicationEditMode.Closed).SetName("a sent application that waits is closed after the deadline");
        yield return new TestCaseData(ApplicationStatus.Approved, true, false, ApplicationEditMode.AfterSubmit).SetName("an approved application is open to the marked changes");
        yield return new TestCaseData(ApplicationStatus.Approved, true, true, ApplicationEditMode.Closed).SetName("an approved application is closed after the deadline");
        yield return new TestCaseData(ApplicationStatus.PendingCompletion, true, false, ApplicationEditMode.Full).SetName("a completion is the parent's whole");
        yield return new TestCaseData(ApplicationStatus.PendingCompletion, true, true, ApplicationEditMode.Full).SetName("a completion the organizer asked for is not bound by the deadline");
        yield return new TestCaseData(ApplicationStatus.Rejected, true, false, ApplicationEditMode.Closed).SetName("a rejected application is closed");
        yield return new TestCaseData(ApplicationStatus.Cancelled, true, false, ApplicationEditMode.Closed).SetName("a cancelled application is closed");
    }

    [TestCaseSource(nameof(Modes))]
    public void TheMode_FollowsTheStatusAndTheDeadline(ApplicationStatus status, bool sent, bool deadlinePassed, ApplicationEditMode expected)
    {
        var camp = CampStarting(new DateTime(2026, 7, 20), deadline: new DateTime(2026, 7, 10));
        var application = TestEntities.Application(Guid.NewGuid(), camp, Guid.NewGuid(), status, submittedAt: sent ? Utc(2026, 6, 1) : null);
        var now = deadlinePassed ? Utc(2026, 7, 11, 12) : Utc(2026, 7, 5, 12);

        Assert.That(ParentEditWindow.ModeOf(application, camp, now), Is.EqualTo(expected));
    }

    [Test]
    public void EveryStatusIsDecidedOnPurpose_AStatusNobodyListedIsClosed()
    {
        // A status added later (a waiting list, say) must be opened to the parent by a decision, not by falling through a check.
        var camp = CampStarting(new DateTime(2026, 7, 20));
        var open = new[] { ApplicationStatus.New, ApplicationStatus.PendingCompletion, ApplicationStatus.Approved };

        foreach (var status in Enum.GetValues<ApplicationStatus>().Except(open))
        {
            Assert.That(ParentEditWindow.ModeOf(Sent(camp, status), camp, Utc(2026, 1, 10)), Is.EqualTo(ApplicationEditMode.Closed), status.ToString());
        }
    }

    [Test]
    public void TheReasonOfAClosedApplication_SaysTheDeadlineForASentOneAndTheStatusForTheOthers()
    {
        var camp = CampStarting(new DateTime(2026, 7, 20), deadline: new DateTime(2026, 7, 10));
        var afterDeadline = Utc(2026, 7, 12);

        Assert.That(ParentEditWindow.ClosedReason(Sent(camp, ApplicationStatus.Approved), camp, afterDeadline), Is.EqualTo(ParentEditWindow.DeadlinePassedError));
        Assert.That(ParentEditWindow.ClosedReason(Sent(camp, ApplicationStatus.New), camp, afterDeadline), Is.EqualTo(ParentEditWindow.DeadlinePassedError));
        Assert.That(ParentEditWindow.ClosedReason(Sent(camp, ApplicationStatus.Rejected), camp, afterDeadline), Is.EqualTo(ParentEditWindow.ClosedStatusError));
        Assert.That(ParentEditWindow.ClosedReason(Sent(camp, ApplicationStatus.Cancelled), camp, Utc(2026, 7, 1)), Is.EqualTo(ParentEditWindow.ClosedStatusError));
    }
}
