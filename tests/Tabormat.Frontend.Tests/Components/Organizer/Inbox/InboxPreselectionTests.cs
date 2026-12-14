using NUnit.Framework;
using Tabormat.Frontend.Components.Organizer.Inbox;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.Components.Organizer.Inbox;

/// <summary>The application the dialogs of the mailbox start with (B-294, D-103): only when there can be no doubt which one it is.</summary>
[TestFixture]
public class InboxPreselectionTests
{
    private static InboxMessageDetailResponse Unassigned(params InboxApplicationCandidateResponse[] suggestions) =>
        InboxDetail.Message(m =>
        {
            m.ApplicationId = null;
            m.CampId = null;
            m.Suggestions = suggestions.ToList();
        });

    private static InboxApplicationCandidateResponse Other(InboxSenderMatch match = InboxSenderMatch.Parent) =>
        InboxDetail.Candidate(InboxDetail.OtherApplicationId, "Eva Druhá", match: match);

    [Test]
    public void AnAssignedMessage_StartsWithItsApplication_WhateverTheSuggestions()
    {
        var message = InboxDetail.Message(m => m.Suggestions = [Other(), InboxDetail.Candidate()]);

        Assert.That(InboxPreselection.StartingCandidate(message)?.ApplicationId, Is.EqualTo(InboxDetail.ApplicationId));
    }

    // Defensive: the API always puts the assigned application among the suggestions (InboxService.BuildDetailAsync passes it to FindApplicationsAsync).
    [Test]
    public void AnAssignedMessage_WhoseApplicationIsNotAmongTheSuggestions_StartsWithNone()
    {
        var message = InboxDetail.Message(m => m.Suggestions = [Other()]);

        Assert.That(InboxPreselection.StartingCandidate(message), Is.Null);
    }

    [Test]
    public void AnUnassignedMessage_WithOneApplicationOfTheSender_StartsWithIt()
    {
        var message = Unassigned(InboxDetail.Candidate(match: InboxSenderMatch.Parent));

        Assert.That(InboxPreselection.StartingCandidate(message)?.ApplicationId, Is.EqualTo(InboxDetail.ApplicationId));
    }

    // D-121: the address of a guardian is a text the parent wrote and nobody verified, so an application that only names it is no start.
    [TestCase(InboxSenderMatch.PrimaryGuardian)]
    [TestCase(InboxSenderMatch.SecondaryGuardian)]
    public void AnUnassignedMessage_WithOnlyAnApplicationThatNamesTheAddressAsAGuardian_StartsWithNone(InboxSenderMatch match)
    {
        var message = Unassigned(InboxDetail.Candidate(match: match));

        Assert.That(InboxPreselection.StartingCandidate(message), Is.Null);
    }

    [Test]
    public void AnUnassignedMessage_WithTheApplicationOfTheAccountAndOneThatNamesTheAddressAsAGuardian_StartsWithTheAccountOne()
    {
        var message = Unassigned(Other(InboxSenderMatch.SecondaryGuardian), InboxDetail.Candidate(match: InboxSenderMatch.Parent));

        Assert.That(InboxPreselection.StartingCandidate(message)?.ApplicationId, Is.EqualTo(InboxDetail.ApplicationId));
    }

    [Test]
    public void AnUnassignedMessage_WithTwoApplicationsOfTheSender_StartsWithNone()
    {
        var message = Unassigned(InboxDetail.Candidate(), Other(InboxSenderMatch.Parent));

        Assert.That(InboxPreselection.StartingCandidate(message), Is.Null);
    }

    [Test]
    public void AnUnassignedMessage_WithoutSuggestions_StartsWithNone() =>
        Assert.That(InboxPreselection.StartingCandidate(Unassigned()), Is.Null);

    [Test]
    public void AnApplicationThatTheSenderHasNoAddressIn_IsNotTheSendersApplication()
    {
        var message = Unassigned(InboxDetail.Candidate(match: InboxSenderMatch.None));

        Assert.That(InboxPreselection.StartingCandidate(message), Is.Null);
    }

    [Test]
    public void OnlyTheSuggestionsOfTheSenderCount()
    {
        var message = Unassigned(Other(InboxSenderMatch.None), InboxDetail.Candidate());

        Assert.That(InboxPreselection.StartingCandidate(message)?.ApplicationId, Is.EqualTo(InboxDetail.ApplicationId));
    }

    private static readonly Guid OtherCampId = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");

    private static InboxMessageDetailResponse OfTheCampOnly(params InboxApplicationCandidateResponse[] suggestions) =>
        InboxDetail.Message(m =>
        {
            m.ApplicationId = null;
            m.CampId = InboxDetail.CampId;
            m.Suggestions = suggestions.ToList();
        });

    private static InboxApplicationCandidateResponse InTheOtherCamp(InboxApplicationCandidateResponse candidate)
    {
        candidate.CampId = OtherCampId;
        candidate.CampName = "Zimní tábor";
        return candidate;
    }

    [Test]
    public void AMessageOfACampOnly_WithTheSendersOnlyApplicationInThatCamp_StartsWithIt()
    {
        var message = OfTheCampOnly(InboxDetail.Candidate());

        Assert.That(InboxPreselection.StartingCandidate(message)?.ApplicationId, Is.EqualTo(InboxDetail.ApplicationId));
    }

    [Test]
    public void AMessageOfACampOnly_DoesNotStartWithTheSendersApplicationInAnotherCamp()
    {
        var message = OfTheCampOnly(InTheOtherCamp(Other()));

        Assert.That(InboxPreselection.StartingCandidate(message), Is.Null);
    }

    [Test]
    public void AMessageOfACampOnly_CountsOnlyTheApplicationsOfThatCamp()
    {
        var message = OfTheCampOnly(InTheOtherCamp(Other()), InboxDetail.Candidate());

        Assert.That(InboxPreselection.StartingCandidate(message)?.ApplicationId, Is.EqualTo(InboxDetail.ApplicationId));
    }
}
