using Tabormat.Api.Mcp.Tools;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Tests.Mcp;

/// <summary>The list of what is still open for an event (<c>get_event_readiness</c>, D-113): a code, a count, a sentence, and nothing for what is in order.</summary>
[TestFixture]
public class EventReadinessIssuesTests
{
    private static ReadinessKindCount Of(ReadinessItemKind kind, int count) => new(kind, count);

    // C5 of the independent review of W7: the numbers of "approved" and "waiting" are of the applications of the event, not of those that still lack something.
    [Test]
    public void TheEventWhereEveryApprovedApplicationIsReady_HasApprovedApplications_AndNoIssueAboutThem()
    {
        var response = new CampReadinessResponse
        {
            ApplicableCount = 3,
            ReadyCount = 3,
            StatusCounts = [],
            ApplicableStatusCounts = [new ReadinessStatusCountResponse { Status = ApplicationStatus.Approved, Count = 3 }],
        };

        var (approved, waiting) = CompositeTools.StatusSummary(response);

        Assert.Multiple(() =>
        {
            Assert.That(approved, Is.EqualTo(3));
            Assert.That(waiting, Is.EqualTo(0));
            Assert.That(CompositeTools.Issues(approved, waiting, []), Is.Empty);
        });
    }

    [Test]
    public void ANewApplicationThatLacksNothing_StillWaitsForTheDecisionOfTheOrganizer()
    {
        var response = new CampReadinessResponse
        {
            ApplicableCount = 2,
            ReadyCount = 2,
            StatusCounts = [],
            ApplicableStatusCounts =
            [
                new ReadinessStatusCountResponse { Status = ApplicationStatus.New, Count = 1 },
                new ReadinessStatusCountResponse { Status = ApplicationStatus.PendingCompletion, Count = 2 },
                new ReadinessStatusCountResponse { Status = ApplicationStatus.Approved, Count = 1 },
            ],
        };

        var (approved, waiting) = CompositeTools.StatusSummary(response);

        Assert.Multiple(() =>
        {
            Assert.That(approved, Is.EqualTo(1));
            Assert.That(waiting, Is.EqualTo(3), "a new application and two that the parent has to complete");
        });
    }

    [Test]
    public void AnEventInOrder_HasNoIssue() =>
        Assert.That(CompositeTools.Issues(approved: 12, waiting: 0, byKind: []), Is.Empty);

    [Test]
    public void AnEventWithNobodyApproved_SaysSo()
    {
        var issues = CompositeTools.Issues(approved: 0, waiting: 0, byKind: []);

        Assert.That(issues.Select(i => i.Code), Is.EqualTo(new[] { "no_approved_applications" }));
    }

    [Test]
    public void EveryOpenThing_IsOneIssue_WithItsCount()
    {
        var issues = CompositeTools.Issues(approved: 10, waiting: 3, byKind:
        [
            Of(ReadinessItemKind.DocumentMissing, 4),
            Of(ReadinessItemKind.DocumentRejected, 1),
            Of(ReadinessItemKind.DocumentPendingReview, 2),
            Of(ReadinessItemKind.DocumentInvalid, 3),
            Of(ReadinessItemKind.DocumentDateMissing, 2),
            Of(ReadinessItemKind.OriginalNotPresented, 4),
            Of(ReadinessItemKind.OriginalNotReturned, 1),
            Of(ReadinessItemKind.CompletionRequested, 6),
            Of(ReadinessItemKind.CustomFieldMissing, 7),
            Of(ReadinessItemKind.TransportMissing, 9),
            Of(ReadinessItemKind.InvoiceNotIssued, 8),
            Of(ReadinessItemKind.InvoiceUnpaid, 5),
            Of(ReadinessItemKind.InvoiceOverdue, 1),
        ]);

        Assert.That(issues.Select(i => (i.Code, i.Count)), Is.EqualTo(new[]
        {
            ("applications_waiting", 3),
            ("documents_missing", 4),
            ("documents_rejected", 1),
            ("documents_to_review", 2),
            ("documents_invalid", 3),
            ("documents_date_missing", 2),
            ("originals_not_presented", 4),
            ("originals_not_returned", 1),
            ("completion_requested", 6),
            ("questions_unanswered", 7),
            ("transport_missing", 9),
            ("invoices_not_issued", 8),
            ("unpaid_invoices", 5),
            ("overdue_invoices", 1),
        }));
        Assert.That(issues.Select(i => i.Summary), Has.All.Not.Empty);
    }

    // W1 (D-138, D-141): a document that expires before the event, one without the issue date and an original that was not presented or given back are open things of the event, and the states
    // that are in order (an approved document, a presented original) are none.
    [Test]
    public void TheValidityAndTheOriginalsOfTheDocuments_AreIssues_AndWhatIsInOrderIsNot()
    {
        var open = CompositeTools.Issues(approved: 2, waiting: 0, byKind:
        [
            Of(ReadinessItemKind.DocumentInvalid, 2), Of(ReadinessItemKind.DocumentDateMissing, 1), Of(ReadinessItemKind.OriginalNotPresented, 3), Of(ReadinessItemKind.OriginalNotReturned, 1),
        ]);
        var inOrder = CompositeTools.Issues(approved: 2, waiting: 0, byKind: [Of(ReadinessItemKind.DocumentApproved, 2), Of(ReadinessItemKind.OriginalPresented, 2), Of(ReadinessItemKind.InvoicePaid, 2)]);

        Assert.Multiple(() =>
        {
            Assert.That(open.Select(i => (i.Code, i.Count)), Is.EqualTo(new[] { ("documents_invalid", 2), ("documents_date_missing", 1), ("originals_not_presented", 3), ("originals_not_returned", 1) }));
            Assert.That(inOrder, Is.Empty);
        });
    }

    [Test]
    public void SubstitutesWhoWaitWhileAPlaceIsFree_AreOneIssue_ButOnlyWhenAPlaceIsFreeAndSomeoneHasNoOffer()
    {
        Assert.Multiple(() =>
        {
            Assert.That(CompositeTools.Issues(approved: 5, waiting: 0, byKind: [], substitutesWithoutOffer: 2, freePlaces: 1).Select(i => (i.Code, i.Count)),
                Is.EqualTo(new[] { ("substitutes_wait_for_a_free_place", 2) }));
            Assert.That(CompositeTools.Issues(approved: 5, waiting: 0, byKind: [], substitutesWithoutOffer: 2, freePlaces: 0), Is.Empty, "no free place: they wait for nothing the organizer could give");
            Assert.That(CompositeTools.Issues(approved: 5, waiting: 0, byKind: [], substitutesWithoutOffer: 2, freePlaces: null), Is.Empty, "the number of free places is unknown");
            Assert.That(CompositeTools.Issues(approved: 5, waiting: 0, byKind: [], substitutesWithoutOffer: 0, freePlaces: 3), Is.Empty, "a free place and nobody waiting, or everybody has an offer");
        });
    }

    [Test]
    public void AnInvoiceThatIsPartlyPaid_CountsWithTheUnpaidOnes()
    {
        var issues = CompositeTools.Issues(approved: 3, waiting: 0, byKind: [Of(ReadinessItemKind.InvoiceUnpaid, 2), Of(ReadinessItemKind.InvoicePartiallyPaid, 1)]);

        Assert.That(issues.Single().Code, Is.EqualTo("unpaid_invoices"));
        Assert.That(issues.Single().Count, Is.EqualTo(3));
    }

    [Test]
    public void TheSummaries_AreEnglish_AndCarryTheNumber()
    {
        var issues = CompositeTools.Issues(approved: 1, waiting: 4, byKind: []);

        Assert.That(issues.Single().Summary, Does.Contain("4"));
        Assert.That(issues.Single().Summary, Does.Match("^[ -~]+$"), "plain ASCII English: the model words it for the user in the language of the user");
    }

    [Test]
    public void EverySummaryOfAKind_StartsWithTheNumberAndIsPlainEnglish()
    {
        var issues = CompositeTools.Issues(approved: 1, waiting: 0, byKind: [.. Enum.GetValues<ReadinessItemKind>().Select(k => Of(k, 13))]);

        Assert.That(issues, Is.Not.Empty);
        Assert.That(issues.Select(i => i.Summary), Has.All.Match("^[0-9]+ [ -~]+$"), "a number first, then plain ASCII English");
    }

    // Today is the day it is in Prague, not in UTC: from 22:00 (summer) or 23:00 (winter) UTC on, it is already tomorrow there.
    [TestCase("2026-07-05", "2026-07-04T21:30:00Z", 1, TestName = "SummerBeforeMidnightInPrague")]
    [TestCase("2026-07-05", "2026-07-04T22:30:00Z", 0, TestName = "SummerAfterMidnightInPrague")]
    [TestCase("2026-12-05", "2026-12-04T22:30:00Z", 1, TestName = "WinterBeforeMidnightInPrague")]
    [TestCase("2026-12-05", "2026-12-04T23:30:00Z", 0, TestName = "WinterAfterMidnightInPrague")]
    [TestCase("2026-07-05", "2026-07-05T12:00:00Z", 0, TestName = "TheDayItStarts")]
    [TestCase("2026-07-05", "2026-07-03T08:00:00Z", 2, TestName = "TwoDaysBefore")]
    [TestCase("2026-07-05", "2026-07-06T08:00:00Z", -1, TestName = "TheDayAfterItStarted")]
    public void DaysToStart_CountsInThePragueCalendar(string start, string nowUtc, int expected)
    {
        var startDate = DateTime.SpecifyKind(DateTime.Parse(start, System.Globalization.CultureInfo.InvariantCulture), DateTimeKind.Utc);

        Assert.That(CompositeTools.DaysToStart(startDate, DateTimeOffset.Parse(nowUtc, System.Globalization.CultureInfo.InvariantCulture)), Is.EqualTo(expected));
    }
}
