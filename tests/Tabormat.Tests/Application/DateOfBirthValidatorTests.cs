using Microsoft.Extensions.Time.Testing;
using Tabormat.Application.Services;

namespace Tabormat.Tests.Application;

[TestFixture]
public class DateOfBirthValidatorTests
{
    // 30. 6. 2026 23:30 UTC = 1. 7. 2026 01:30 in Prague: the UTC and the Prague calendar day differ.
    private readonly DateOfBirthValidator _validator =
        new(new FakeTimeProvider(new DateTimeOffset(2026, 6, 30, 23, 30, 0, TimeSpan.Zero)));

    private const string MustBeInThePast = "Datum narození musí být v minulosti.";

    // Regression: "in the past" was judged by the UTC date, so between midnight and 01:00/02:00 Prague time a date of
    // birth of yesterday (Prague, 30. 6.) equalled the UTC "today" and was rejected.
    [TestCase("2010-05-15", null)]
    [TestCase("2026-06-30", null, Description = "yesterday in Prague (still today in UTC)")]
    [TestCase("2026-07-01", MustBeInThePast, Description = "today in Prague")]
    [TestCase("2026-07-02", MustBeInThePast, Description = "tomorrow")]
    [TestCase("2031-07-01", MustBeInThePast, Description = "far future")]
    public void ValidateDateOfBirth_MustBeBeforeTodayInPrague(string dateOfBirth, string? expectedError)
    {
        var result = _validator.ValidateDateOfBirth(DateTime.Parse(dateOfBirth, System.Globalization.CultureInfo.InvariantCulture));

        Assert.That(result.IsValid, Is.EqualTo(expectedError is null));
        Assert.That(result.Errors, Is.EqualTo(expectedError is null ? Array.Empty<string>() : new[] { expectedError }));
    }

    [Test]
    public void ValidateAgeRange_LeapDayBirthday_OnFebruary28MatchesWizard()
    {
        var result = _validator.ValidateAgeRange(new DateTime(2012, 2, 29), 11, 11, new DateTime(2023, 2, 28));

        Assert.That(result.IsValid, Is.True);
    }

    [Test]
    public void ValidateDateOfBirth_Missing_IsRequired()
    {
        Assert.That(_validator.ValidateDateOfBirth(null).Errors, Is.EqualTo(new[] { "Datum narození je povinné." }));
    }

    // The age is the completed years on the camp's first day (1. 7. 2026); both limits are inclusive and either may be
    // missing. A birthday later in the year counts as not yet had.
    [TestCase("2020-07-01", 6, 15, null, Description = "exactly 6 on the first day")]
    [TestCase("2011-07-01", 6, 15, null, Description = "exactly 15 on the first day")]
    [TestCase("2016-03-15", 6, 15, null, Description = "10 years old")]
    [TestCase("2020-03-15", 6, 15, null, Description = "turned 6 in March")]
    [TestCase("2020-09-15", 6, 15, "Věk účastníka (5 let) je pod minimální hranicí 6 let.", Description = "turns 6 only in September")]
    [TestCase("2021-01-15", 6, 15, "Věk účastníka (5 let) je pod minimální hranicí 6 let.")]
    [TestCase("2023-01-15", 6, 15, "Věk účastníka (3 roky) je pod minimální hranicí 6 let.")]
    [TestCase("2010-01-15", 6, 15, "Věk účastníka (16 let) je nad maximální hranicí 15 let.")]
    [TestCase("2008-01-15", 6, 15, "Věk účastníka (18 let) je nad maximální hranicí 15 let.")]
    [TestCase("2023-01-15", 6, null, "Věk účastníka (3 roky) je pod minimální hranicí 6 let.", Description = "only a minimum")]
    [TestCase("2016-01-15", 6, null, null, Description = "only a minimum")]
    [TestCase("2008-01-15", null, 15, "Věk účastníka (18 let) je nad maximální hranicí 15 let.", Description = "only a maximum")]
    [TestCase("2016-01-15", null, 15, null, Description = "only a maximum")]
    [TestCase("2025-01-15", null, null, null, Description = "no limits")]
    public void ValidateAgeRange_AgeOnTheFirstCampDay(string dateOfBirth, int? minAge, int? maxAge, string? expectedError)
    {
        var result = _validator.ValidateAgeRange(
            DateTime.Parse(dateOfBirth, System.Globalization.CultureInfo.InvariantCulture), minAge, maxAge, new DateTime(2026, 7, 1));

        Assert.That(result.IsValid, Is.EqualTo(expectedError is null));
        Assert.That(result.Errors, Is.EqualTo(expectedError is null ? Array.Empty<string>() : new[] { expectedError }));
    }
}
