using Tabormat.Infrastructure.MailboxPolling;

namespace Tabormat.Tests.Infrastructure.MailboxPolling;

/// <summary>
/// The bytes the organizer's server may send in one round (B-267): everything that is not a message draws on one allowance, a message gets its own on top,
/// and what it leaves of it does not stay with the round.
/// </summary>
[TestFixture]
public class ServerAnswerBudgetTests
{
    private static void Read(ServerAnswerBudget budget, int count) => budget.LogServer(new byte[count], 0, count);

    [Test]
    public void TheAnswersOfARound_AddUp_AndTheRoundEndsAtItsAllowance()
    {
        var budget = new ServerAnswerBudget(100);
        Read(budget, 60);

        Assert.Throws<MailboxAnswerTooLargeException>(() => Read(budget, 60));
        Assert.Multiple(() =>
        {
            Assert.That(budget.Exceeded, Is.True);
            Assert.Throws<MailboxAnswerTooLargeException>(() => Read(budget, 1), "the connection is in the middle of an answer and is not read again");
        });
    }

    [Test]
    public void ARoundMayReadExactlyItsAllowance()
    {
        var budget = new ServerAnswerBudget(100);

        Read(budget, 100);

        Assert.That(budget.Exceeded, Is.False);
    }

    // A message may use its limit on top of the round; what it does not use goes with it, or a server would gain bytes for the listings and searches
    // by sending small messages.
    [Test]
    public void AGrant_ComesOnTopOfTheRound_AndWhatItLeavesIsDropped()
    {
        var budget = new ServerAnswerBudget(100);
        Read(budget, 10);

        using (budget.Allow(1_000))
        {
            Read(budget, 900);
        }

        Read(budget, 90);
        Assert.Throws<MailboxAnswerTooLargeException>(() => Read(budget, 1), "the round has the 90 it had before the message, not the 100 the message left");
    }

    [Test]
    public void WhatAGrantDidNotCover_StaysChargedToTheRound()
    {
        var budget = new ServerAnswerBudget(100);

        using (budget.Allow(50))
        {
            Read(budget, 120);
        }

        Read(budget, 30);
        Assert.Throws<MailboxAnswerTooLargeException>(() => Read(budget, 1), "the 70 bytes over the grant came from the round");
    }

    [Test]
    public void AStepOverItsGrantAndTheRound_IsCutOff()
    {
        var budget = new ServerAnswerBudget(100);

        using (budget.Allow(50))
        {
            Assert.Throws<MailboxAnswerTooLargeException>(() => Read(budget, 151));
        }

        Assert.That(budget.Exceeded, Is.True);
    }
}
