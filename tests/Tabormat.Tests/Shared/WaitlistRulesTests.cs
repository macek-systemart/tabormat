using Tabormat.Shared;

namespace Tabormat.Tests.Shared;

// D-128, D-129: the order of the line is computed from the submission times, never stored.
[TestFixture]
public class WaitlistRulesTests
{
    private static readonly DateTime T0 = new(2026, 6, 1, 8, 0, 0, DateTimeKind.Utc);

    [Test]
    public void Positions_GoByTheTimeOfTheSubmission()
    {
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        var third = Guid.NewGuid();

        var positions = WaitlistRules.Positions([(third, T0.AddHours(3)), (first, T0), (second, T0.AddHours(1))]);

        Assert.That(positions[first], Is.EqualTo(1));
        Assert.That(positions[second], Is.EqualTo(2));
        Assert.That(positions[third], Is.EqualTo(3));
    }

    [Test]
    public void Positions_TheSameInstantIsSettledById_SoTheOrderIsStable()
    {
        var a = new Guid("00000000-0000-0000-0000-000000000001");
        var b = new Guid("00000000-0000-0000-0000-000000000002");

        var forward = WaitlistRules.Positions([(a, T0), (b, T0)]);
        var backward = WaitlistRules.Positions([(b, T0), (a, T0)]);

        Assert.That(forward[a], Is.EqualTo(1));
        Assert.That(forward[b], Is.EqualTo(2));
        Assert.That(backward, Is.EquivalentTo(forward));
    }

    [Test]
    public void Positions_WhoLeavesTheLine_MovesTheOnesBehindForward()
    {
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        var third = Guid.NewGuid();
        var all = new[] { (first, T0), (second, T0.AddHours(1)), (third, T0.AddHours(2)) };

        var afterTheFirstLeaves = WaitlistRules.Positions(all.Where(w => w.Item1 != first));

        Assert.That(afterTheFirstLeaves.ContainsKey(first), Is.False);
        Assert.That(afterTheFirstLeaves[second], Is.EqualTo(1));
        Assert.That(afterTheFirstLeaves[third], Is.EqualTo(2));
    }

    [Test]
    public void Positions_OfAnEmptyLine_AreEmpty() =>
        Assert.That(WaitlistRules.Positions([]), Is.Empty);

    [TestCase(0, false)]
    [TestCase(1, true)]
    [TestCase(3, true)]
    [TestCase(14, true)]
    [TestCase(15, false)]
    [TestCase(-1, false)]
    public void IsValidOfferDays_AcceptsOneToFourteenDays(int days, bool expected) =>
        Assert.That(WaitlistRules.IsValidOfferDays(days), Is.EqualTo(expected));

    // D-128: a full event refuses an application only when it keeps no waitlist; an event that is not full never refuses on capacity.
    [TestCase(true, false, true)]
    [TestCase(true, true, false)]
    [TestCase(false, false, false)]
    [TestCase(false, true, false)]
    public void RefusesApplicationsWhenFull_OnlyWithoutAWaitlist(bool isFull, bool allowWaitlist, bool expected) =>
        Assert.That(WaitlistRules.RefusesApplicationsWhenFull(isFull, allowWaitlist), Is.EqualTo(expected));

    // D-133 (S1): a newcomer must not overtake the substitutes. With a waitlist the application goes on as a waiting one when no place is free AND when a place is free
    // but somebody who waits (without an open offer) could still be offered it; without a waitlist only a missing place matters, as before.
    [TestCase(true, 0, 0, true, Description = "no place, nobody waits")]
    [TestCase(true, -1, 0, true, Description = "overbooked")]
    [TestCase(true, 2, 0, false, Description = "free places, nobody waits for them: the newcomer takes one")]
    [TestCase(true, 1, 1, true, Description = "the free place is for the one who waits")]
    [TestCase(true, 5, 1, true, Description = "even with places to spare a waiting application is first")]
    [TestCase(false, 0, 0, false, Description = "without a waitlist a full event refuses, it does not queue")]
    [TestCase(false, 3, 4, false, Description = "without a waitlist nobody is before the newcomer")]
    public void QueuesNewApplication_WhenNoPlaceIsFreeOrTheFreeOnesAreForTheSubstitutes(bool allowWaitlist, int freePlaces, int waitingWithoutOffer, bool expected) =>
        Assert.That(WaitlistRules.QueuesNewApplication(allowWaitlist, freePlaces, waitingWithoutOffer), Is.EqualTo(expected));

    // The public IsFull follows the same rule, so a parent is told before sending what the server would do (D-133).
    [TestCase(10, 10, true, 0, true, Description = "full")]
    [TestCase(10, 10, false, 0, true, Description = "full without a waitlist")]
    [TestCase(10, 9, true, 0, false, Description = "a free place and nobody waits")]
    [TestCase(10, 9, true, 1, true, Description = "a free place, but the substitutes are first")]
    [TestCase(10, 9, false, 1, false, Description = "no waitlist, so the waiting ones (left from before) do not hold the place")]
    [TestCase(10, 12, true, 0, true, Description = "overbooked")]
    public void IsFull_FollowsTheRuleThatDecidesWhereANewApplicationGoes(int capacity, int occupied, bool allowWaitlist, int waitingWithoutOffer, bool expected) =>
        Assert.That(WaitlistRules.IsFull(capacity, occupied, allowWaitlist, waitingWithoutOffer), Is.EqualTo(expected));

    [Test]
    public void TheDefaultOfferDays_AreInsideTheAllowedRange() =>
        Assert.That(WaitlistRules.IsValidOfferDays(WaitlistRules.DefaultOfferDays), Is.True);
}
