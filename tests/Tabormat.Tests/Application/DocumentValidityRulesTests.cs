using Tabormat.Application.Services;
using Tabormat.Domain.Entities;
using Tabormat.Shared.Enums;

namespace Tabormat.Tests.Application;

/// <summary>
/// The one rule of the validity of an uploaded document (D-138): issue date + months is not before the last day of the event, all in calendar days of Prague. The boundary day is valid, the day
/// after is not, and no time zone moves a day.
/// </summary>
[TestFixture]
public class DocumentValidityRulesTests
{
    private static CampRequiredDocument Type(int? months) => new() { Id = Guid.NewGuid(), Name = "Posudek", ValidityMonths = months };

    private static DateTime Day(int year, int month, int day) => new(year, month, day, 0, 0, 0, DateTimeKind.Utc);

    [Test]
    public void ATypeWithoutAValidity_IsNotApplicable_WhateverTheDate()
    {
        Assert.Multiple(() =>
        {
            Assert.That(DocumentValidityRules.Evaluate(Type(null), null, Day(2031, 7, 14)).State, Is.EqualTo(DocumentValidityState.NotApplicable));
            Assert.That(DocumentValidityRules.Evaluate(Type(null), Day(1999, 1, 1), Day(2031, 7, 14)).State, Is.EqualTo(DocumentValidityState.NotApplicable));
            Assert.That(DocumentValidityRules.Evaluate(Type(null), Day(1999, 1, 1), Day(2031, 7, 14)).ValidUntil, Is.Null);
        });
    }

    [Test]
    public void ATypeWithAValidity_WithoutTheDate_IsDateMissing_AndIsNotAGuess()
    {
        var result = DocumentValidityRules.Evaluate(Type(24), null, Day(2031, 7, 14));

        Assert.That(result.State, Is.EqualTo(DocumentValidityState.DateMissing));
        Assert.That(result.ValidUntil, Is.Null);
        Assert.That(result.IsExpired, Is.False, "an unknown date is not an expired document");
    }

    [Test]
    public void TheLastDayOfTheValidity_IsValid_TheDayBeforeTheEndOfTheEventIsNot()
    {
        // 13. 7. 2029 + 24 months = 13. 7. 2031.
        var issued = Day(2029, 7, 13);

        var onTheLastDay = DocumentValidityRules.Evaluate(Type(24), issued, Day(2031, 7, 13));
        var theDayAfter = DocumentValidityRules.Evaluate(Type(24), issued, Day(2031, 7, 14));
        var theDayBefore = DocumentValidityRules.Evaluate(Type(24), issued, Day(2031, 7, 12));

        Assert.Multiple(() =>
        {
            Assert.That(onTheLastDay.State, Is.EqualTo(DocumentValidityState.Valid), "the boundary day is valid");
            Assert.That(onTheLastDay.ValidUntil, Is.EqualTo(new DateTime(2031, 7, 13)));
            Assert.That(theDayAfter.State, Is.EqualTo(DocumentValidityState.Expired));
            Assert.That(theDayAfter.IsExpired, Is.True);
            Assert.That(theDayBefore.State, Is.EqualTo(DocumentValidityState.Valid));
        });
    }

    [Test]
    public void AMultiDayEvent_IsJudgedByItsLastDay_NotItsFirst()
    {
        // The event runs 1.-14. 7. 2031; the document is valid until 10. 7. 2031: it is valid on the first day and not on the last, so it is not valid for the event.
        var result = DocumentValidityRules.Evaluate(Type(12), Day(2030, 7, 10), Day(2031, 7, 14));

        Assert.That(result.State, Is.EqualTo(DocumentValidityState.Expired));
    }

    [Test]
    public void MonthsAreCalendarMonths_ALeapDayEndsOnTheLastDayOfTheShorterMonth()
    {
        // 29. 2. 2028 + 12 months = 28. 2. 2029 (the way a person counts "one year").
        Assert.Multiple(() =>
        {
            Assert.That(DocumentValidityRules.ValidUntil(Day(2028, 2, 29), 12), Is.EqualTo(new DateTime(2029, 2, 28)));
            Assert.That(DocumentValidityRules.ValidUntil(Day(2031, 1, 31), 1), Is.EqualTo(new DateTime(2031, 2, 28)));
            Assert.That(DocumentValidityRules.ValidUntil(Day(2031, 12, 31), 12), Is.EqualTo(new DateTime(2032, 12, 31)));
        });
    }

    [Test]
    public void TheEndOfTheEventIsItsPragueDay_AnInstantLateInTheEveningUtcIsAlreadyTheNextPragueDay()
    {
        // The event ends on 13. 7. 2031 and is stored as an instant of that day; 22:30 UTC in summer is 00:30 of 14. 7. in Prague, which is the last day the check counts with.
        var issued = Day(2029, 7, 13);
        var lateEvening = new DateTime(2031, 7, 13, 22, 30, 0, DateTimeKind.Utc);

        Assert.That(DocumentValidityRules.Evaluate(Type(24), issued, lateEvening).State, Is.EqualTo(DocumentValidityState.Expired));
        Assert.That(DocumentValidityRules.Evaluate(Type(24), issued, new DateTime(2031, 7, 13, 21, 30, 0, DateTimeKind.Utc)).State, Is.EqualTo(DocumentValidityState.Valid));
    }

    [TestCase(DateTimeKind.Utc)]
    [TestCase(DateTimeKind.Unspecified)]
    public void TheIssueDateIsADay_TheStoredMidnightAndThePickedDayAreTheSame(DateTimeKind kind)
    {
        var issued = new DateTime(2029, 7, 13, 0, 0, 0, kind);

        Assert.That(DocumentValidityRules.ValidUntil(issued, 24), Is.EqualTo(new DateTime(2031, 7, 13)));
    }

    [Test]
    public void TheIssueDateOfALocalMidnight_IsTheDayInPrague_NotTheDayInUtc()
    {
        // An old client sent the browser's local midnight with an offset: 13. 7. 2029 00:00 in Prague is 12. 7. 22:00 UTC, and the day is still the 13th.
        var sent = new DateTimeOffset(2029, 7, 13, 0, 0, 0, TimeSpan.FromHours(2)).UtcDateTime;

        Assert.That(DocumentValidityRules.ValidUntil(sent, 24), Is.EqualTo(new DateTime(2031, 7, 13)));
    }

    [Test]
    public void ADateInTheFuture_OrTooOld_IsRefused_AndTodayIsAccepted()
    {
        var today = new DateTime(2031, 6, 10);

        Assert.Multiple(() =>
        {
            Assert.That(DocumentValidityRules.IssueDateError(new DateTime(2031, 6, 10), today), Is.Null);
            Assert.That(DocumentValidityRules.IssueDateError(new DateTime(2031, 6, 11), today), Is.EqualTo("Datum vystavení nemůže být v budoucnu."));
            Assert.That(DocumentValidityRules.IssueDateError(new DateTime(1989, 12, 31), today), Is.EqualTo("Datum vystavení je příliš staré."));
            Assert.That(DocumentValidityRules.IssueDateError(new DateTime(1990, 1, 1), today), Is.Null);
        });
    }

    [Test]
    public void TheSentenceForTheParent_NamesTheDayTheValidityEndsAndTheDayTheEventEnds()
    {
        var validity = DocumentValidityRules.Evaluate(Type(12), Day(2030, 7, 10), Day(2031, 7, 14));

        var text = DocumentValidityRules.ExpiredDetail(validity, Day(2031, 7, 14));

        Assert.That(text, Is.EqualTo("Platnost končí 10. 7. 2031, před koncem akce (14. 7. 2031)."));
    }
}
