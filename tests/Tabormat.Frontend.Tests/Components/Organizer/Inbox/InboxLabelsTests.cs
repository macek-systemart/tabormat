using NUnit.Framework;
using Tabormat.Frontend.Components.Organizer.Inbox;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.Components.Organizer.Inbox;

/// <summary>The wording of the mailbox that has logic in it: the date of a row of the list and the counts (B-293, B-283, D-103).</summary>
[TestFixture]
public class InboxLabelsTests
{
    private static DateTimeOffset At(string utc) => DateTimeOffset.Parse(utc, System.Globalization.CultureInfo.InvariantCulture);

    private static DateTime Utc(string utc) => At(utc).UtcDateTime;

    // Winter time (Prague is one hour ahead of UTC): the day changes at 23:00 UTC.
    [TestCase("2026-12-02T10:00:00Z", "2026-12-02T08:30:00Z", "09:30", TestName = "Today_IsTheTime")]
    [TestCase("2026-12-02T10:00:00Z", "2026-12-02T10:00:00Z", "11:00", TestName = "TheSameMoment_IsTheTime")]
    [TestCase("2026-12-02T10:00:00Z", "2026-12-01T22:59:59Z", "1. 12.", TestName = "LastSecondOfYesterdayInPrague_IsTheDay")]
    [TestCase("2026-12-02T10:00:00Z", "2026-12-01T23:00:00Z", "00:00", TestName = "FirstSecondOfTodayInPrague_IsTheTime")]
    [TestCase("2026-12-02T23:00:00Z", "2026-12-02T10:00:00Z", "2. 12.", TestName = "AfterMidnightInPrague_TheEmailOfTheMorningIsTheDay")]
    [TestCase("2026-12-02T10:00:00Z", "2026-02-03T10:00:00Z", "3. 2.", TestName = "EarlierThisYear_IsTheDayAndMonth")]
    [TestCase("2026-12-02T10:00:00Z", "2026-01-01T00:30:00Z", "1. 1.", TestName = "FirstDayOfThisYear_IsTheDayAndMonth")]
    [TestCase("2026-12-02T10:00:00Z", "2025-12-31T22:59:00Z", "31.12.2025", TestName = "LastYear_IsTheWholeDate")]
    [TestCase("2026-12-02T10:00:00Z", "2025-12-31T23:00:00Z", "1. 1.", TestName = "TheNewYearBeginsInPragueNotInUtc")]
    // The new year in Prague, one hour before it in UTC.
    [TestCase("2026-12-31T22:59:59Z", "2026-12-31T10:00:00Z", "11:00", TestName = "NewYearsEveJustBeforeMidnight_IsTheTime")]
    [TestCase("2026-12-31T23:00:00Z", "2026-12-31T10:00:00Z", "31.12.2026", TestName = "NewYearInPrague_MakesTheOldYearsEmailTheWholeDate")]
    [TestCase("2027-01-01T10:00:00Z", "2026-12-31T23:00:00Z", "00:00", TestName = "FirstMinuteOfTheNewYear_IsTheTime")]
    // Summer time (UTC+2): the day changes at 22:00 UTC.
    [TestCase("2026-07-01T10:00:00Z", "2026-06-30T21:59:00Z", "30. 6.", TestName = "Summer_LastMinuteOfYesterday_IsTheDay")]
    [TestCase("2026-07-01T10:00:00Z", "2026-06-30T22:00:00Z", "00:00", TestName = "Summer_FirstMinuteOfToday_IsTheTime")]
    public void ListDate_FollowsTheDayOfPrague(string now, string receivedAt, string expected) =>
        Assert.That(InboxLabels.ListDate(Utc(receivedAt), At(now)), Is.EqualTo(expected));

    // The API sends UTC; a value without a kind (as a deserializer may leave it) is read as UTC too.
    [Test]
    public void ListDate_ReadsAValueWithoutAKindAsUtc()
    {
        var unspecified = DateTime.SpecifyKind(Utc("2026-12-02T08:30:00Z"), DateTimeKind.Unspecified);

        Assert.That(InboxLabels.ListDate(unspecified, At("2026-12-02T10:00:00Z")), Is.EqualTo("09:30"));
    }

    [TestCase(1, "1 zpráva")]
    [TestCase(2, "2 zprávy")]
    [TestCase(4, "4 zprávy")]
    [TestCase(5, "5 zpráv")]
    [TestCase(21, "21 zpráv")]
    public void Messages_AgreesWithTheNumber(int count, string expected) =>
        Assert.That(InboxLabels.Messages(count), Is.EqualTo(expected));

    [TestCase(1, "1 konverzace")]
    [TestCase(3, "3 konverzace")]
    [TestCase(5, "5 konverzací")]
    public void Conversations_AgreesWithTheNumber(int count, string expected) =>
        Assert.That(InboxLabels.Conversations(count), Is.EqualTo(expected));

    [Test]
    public void Selected_SaysHowManyAreSelected() =>
        Assert.That(InboxLabels.Selected(3), Is.EqualTo("Vybráno: 3 konverzace"));

    [TestCase(1, "1 nepřečtená", "1 nepřiřazená zpráva")]
    [TestCase(2, "2 nepřečtené", "2 nepřiřazené zprávy")]
    [TestCase(7, "7 nepřečtených", "7 nepřiřazených zpráv")]
    public void TheCountsInAConversation_AgreeWithTheNumber(int count, string unread, string unassigned) =>
        Assert.That((InboxLabels.UnreadShort(count), InboxLabels.Unassigned(count)), Is.EqualTo((unread, unassigned)));

    [TestCase(MailDirection.Received, "Dobrý den", "Dobrý den")]
    [TestCase(MailDirection.Sent, "Dobrý den", "Odchozí: Dobrý den")]
    [TestCase(MailDirection.Sent, " ", "")]
    public void LastMessage_SaysWhenItIsTheOrganizersOwn(MailDirection direction, string preview, string expected) =>
        Assert.That(InboxLabels.LastMessage(new MailThreadSummaryResponse { LastMessageDirection = direction, LastMessagePreview = preview }), Is.EqualTo(expected));
}
