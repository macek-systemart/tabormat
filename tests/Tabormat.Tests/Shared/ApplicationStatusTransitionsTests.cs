using Tabormat.Shared;
using Tabormat.Shared.Enums;

namespace Tabormat.Tests.Shared;

// Audit O3: the organizer UI offered „Zamítnout“ for an approved application (the server refuses it) and no way to
// cancel. The matrix of docs/FEATURES.md §5.1 lives here once; the service and the UI both read it.
[TestFixture]
public class ApplicationStatusTransitionsTests
{
    [TestCase(ApplicationStatus.New, new[] { ApplicationStatus.Approved, ApplicationStatus.Rejected, ApplicationStatus.PendingCompletion, ApplicationStatus.Cancelled })]
    [TestCase(ApplicationStatus.PendingCompletion, new[] { ApplicationStatus.Approved, ApplicationStatus.Rejected, ApplicationStatus.PendingCompletion, ApplicationStatus.Cancelled })]
    [TestCase(ApplicationStatus.Rejected, new[] { ApplicationStatus.Approved, ApplicationStatus.PendingCompletion })]
    [TestCase(ApplicationStatus.Approved, new[] { ApplicationStatus.Cancelled })]
    [TestCase(ApplicationStatus.Cancelled, new ApplicationStatus[0])]
    // A waiting application is not approved from the list: the organizer offers it a place, the parent accepts (D-129), and it goes on as New.
    [TestCase(ApplicationStatus.Waitlisted, new[] { ApplicationStatus.Rejected, ApplicationStatus.Cancelled })]
    public void OrganizerTargets_FollowTheStatusMatrix(ApplicationStatus from, ApplicationStatus[] expected)
    {
        Assert.That(ApplicationStatusTransitions.OrganizerTargets(from), Is.EqualTo(expected));
    }

    [Test]
    public void ApprovedCanBeCancelledButNotRejected()
    {
        Assert.That(ApplicationStatusTransitions.CanOrganizerTransition(ApplicationStatus.Approved, ApplicationStatus.Cancelled), Is.True);
        Assert.That(ApplicationStatusTransitions.CanOrganizerTransition(ApplicationStatus.Approved, ApplicationStatus.Rejected), Is.False);
    }

    [Test]
    public void NewIsNeverATarget()
    {
        foreach (var from in Enum.GetValues<ApplicationStatus>())
        {
            Assert.That(ApplicationStatusTransitions.CanOrganizerTransition(from, ApplicationStatus.New), Is.False, from.ToString());
        }
    }

    // An application goes to the waitlist by being submitted to an event that has no place for it (D-128, D-133); the organizer's one way back to it is for the
    // application he rejected while it waited (the mistake of the wrong click), and from nothing else.
    [Test]
    public void WaitlistedIsATargetOnlyOfAnApplicationRejectedWhileItWaited()
    {
        foreach (var from in Enum.GetValues<ApplicationStatus>())
        {
            Assert.That(ApplicationStatusTransitions.CanOrganizerTransition(from, ApplicationStatus.Waitlisted), Is.False, $"{from}, not rejected from the waitlist");
            Assert.That(ApplicationStatusTransitions.CanOrganizerTransition(from, ApplicationStatus.Waitlisted, rejectedFromWaitlist: true),
                Is.EqualTo(from == ApplicationStatus.Rejected), $"{from}, flagged as rejected from the waitlist");
        }
    }

    // N2 (D-133): the application rejected while it waited never held a place, so the way Rejected -> Approved is closed to it (it would become an approved one
    // that was never offered a place and skip the line); it only goes back among the substitutes. One rejected from any other state keeps the way it had.
    [Test]
    public void ARejectedWaitingApplication_OnlyGoesBackToTheWaitlist_NeverToADecisionAboutTheChild()
    {
        Assert.That(ApplicationStatusTransitions.OrganizerTargets(ApplicationStatus.Rejected, rejectedFromWaitlist: true), Is.EqualTo(new[] { ApplicationStatus.Waitlisted }));
        Assert.That(ApplicationStatusTransitions.CanOrganizerTransition(ApplicationStatus.Rejected, ApplicationStatus.Approved, rejectedFromWaitlist: true), Is.False);
        Assert.That(ApplicationStatusTransitions.CanOrganizerTransition(ApplicationStatus.Rejected, ApplicationStatus.PendingCompletion, rejectedFromWaitlist: true), Is.False);
        Assert.That(ApplicationStatusTransitions.OrganizerTargets(ApplicationStatus.Rejected), Is.EqualTo(new[] { ApplicationStatus.Approved, ApplicationStatus.PendingCompletion }));
    }

    [TestCase(ApplicationStatus.New)]
    [TestCase(ApplicationStatus.Approved)]
    [TestCase(ApplicationStatus.Waitlisted)]
    [TestCase(ApplicationStatus.Cancelled)]
    [TestCase(ApplicationStatus.PendingCompletion)]
    public void TheFlagOfARejectionFromTheWaitlist_ChangesNothingOutsideTheRejectedStatus(ApplicationStatus from) =>
        Assert.That(ApplicationStatusTransitions.OrganizerTargets(from, rejectedFromWaitlist: true), Is.EqualTo(ApplicationStatusTransitions.OrganizerTargets(from)));

    [Test]
    public void TheParentAcceptsAnOfferOnlyFromWaitlistedToNew()
    {
        foreach (var from in Enum.GetValues<ApplicationStatus>())
        {
            foreach (var to in Enum.GetValues<ApplicationStatus>())
            {
                var expected = from == ApplicationStatus.Waitlisted && to == ApplicationStatus.New;
                Assert.That(ApplicationStatusTransitions.ParentAcceptsOffer(from, to), Is.EqualTo(expected), $"{from} -> {to}");
            }
        }
    }
}
