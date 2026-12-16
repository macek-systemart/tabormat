using NUnit.Framework;
using Tabormat.Frontend.Components.Data;
using Tabormat.Frontend.Services;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.Services;

/// <summary>
/// Audit A22: the labels and formats that used to be copied per screen. The expected values are the outputs of the
/// removed copies, so every screen shows what it showed before.
/// </summary>
[TestFixture]
public class UiLabelsAndFormatsTests
{
    // ===== FileSize =====

    [TestCase(0L, "0 B")]
    [TestCase(1023L, "1023 B")]
    [TestCase(1024L, "1,0 KB")]
    [TestCase(1536L, "1,5 KB")]
    [TestCase(1048575L, "1024,0 KB")]
    [TestCase(1048576L, "1,0 MB")]
    [TestCase(2411724L, "2,3 MB")]
    public void Format_WritesTheCzechDecimalComma(long bytes, string expected)
    {
        Assert.That(FileSize.Format(bytes), Is.EqualTo(expected));
    }

    // ===== CzechPlural.AgeRangeOr =====

    [TestCase(6, 12, "—", "–", "6–12 let")]
    [TestCase(3, 4, "—", "–", "3–4 roky")]
    [TestCase(6, null, "Bez omezení", "–", "od 6 let")]
    [TestCase(null, 1, "Bez omezení", "–", "do 1 roku")]
    [TestCase(null, null, "—", "–", "—")]
    [TestCase(null, null, "Bez omezení", "–", "Bez omezení")]
    [TestCase(7, 15, "bez omezení", " až ", "7 až 15 let")]
    [TestCase(null, null, "bez omezení", " až ", "bez omezení")]
    public void AgeRangeOr_IsTheRange_OrTheScreensTextWithoutLimits(int? min, int? max, string withoutLimits, string between, string expected)
    {
        Assert.That(CzechPlural.AgeRangeOr(min, max, withoutLimits, between), Is.EqualTo(expected));
    }

    // ===== ProgressBar.GenderSegments =====

    [Test]
    public void GenderSegments_OnePerGenderWithChildren_InTheBarsColours()
    {
        var segments = ProgressBar.GenderSegments(new GenderBreakdownResponse { MaleCount = 3, FemaleCount = 0, OtherCount = 1 }, 4, 20);

        Assert.That(segments!.Select(s => (s.Value, s.CssClass, s.Label)), Is.EqualTo(new[]
        {
            (3, "bg-blue-500", "male"),
            (1, "bg-amber-500", "other"),
        }));
    }

    [Test]
    public void GenderSegments_AllThree_InTheOrderBoysGirlsOthers()
    {
        var segments = ProgressBar.GenderSegments(new GenderBreakdownResponse { MaleCount = 1, FemaleCount = 2, OtherCount = 3 }, 6, 10);

        Assert.That(segments!.Select(s => s.Label), Is.EqualTo(new[] { "male", "female", "other" }));
        Assert.That(segments!.Select(s => s.CssClass), Is.EqualTo(new[] { "bg-blue-500", "bg-pink-500", "bg-amber-500" }));
    }

    // An event whose gender is optional: one boy and four children without a gender are five taken places, not one.
    [Test]
    public void GenderSegments_PlacesWithoutAGender_AreTheRestOfTheOccupancy()
    {
        var segments = ProgressBar.GenderSegments(new GenderBreakdownResponse { MaleCount = 1 }, 5, 10);

        Assert.That(segments!.Select(s => (s.Label, s.Value)), Is.EqualTo(new[] { ("male", 1), ("unknown", 4) }));
    }

    [Test]
    public void GenderSegments_WithoutABreakdownCapacityOrChildren_IsNull()
    {
        Assert.Multiple(() =>
        {
            Assert.That(ProgressBar.GenderSegments(null, 2, 20), Is.Null);
            Assert.That(ProgressBar.GenderSegments(new GenderBreakdownResponse { MaleCount = 2 }, 2, 0), Is.Null);
            Assert.That(ProgressBar.GenderSegments(new GenderBreakdownResponse(), 5, 20), Is.Null);
        });
    }
}
