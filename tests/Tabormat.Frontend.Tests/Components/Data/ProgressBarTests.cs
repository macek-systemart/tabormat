using Bunit;
using Tabormat.Frontend.Components.Data;
using static Tabormat.Frontend.Components.Data.ProgressBar;

namespace Tabormat.Frontend.Tests.Components.Data;

/// <summary>Fill width, the "almost full" red above 90 % of capacity, and segments. (ARIA values: Accessibility/AccessibilityAuditTests.)</summary>
[TestFixture]
public class ProgressBarTests : BunitContext
{
    private IRenderedComponent<ProgressBar> RenderBar(int value, int max, ProgressBarColor color = ProgressBarColor.Primary, bool showLabel = false) =>
        Render<ProgressBar>(p => p
            .Add(x => x.AriaLabel, "Obsazenost")
            .Add(x => x.Value, value)
            .Add(x => x.Max, max)
            .Add(x => x.Color, color)
            .Add(x => x.ShowLabel, showLabel));

    private static AngleSharp.Dom.IElement Fill(IRenderedComponent<ProgressBar> cut) => cut.Find("[role=progressbar] > div");

    [TestCase(50, 100, "width: 50%")]
    [TestCase(1, 3, "width: 33%")]
    [TestCase(2, 3, "width: 67%")]
    [TestCase(20, 20, "width: 100%")]
    [TestCase(0, 20, "width: 0%")]
    [TestCase(5, 0, "width: 0%")]
    public void Fill_IsTheRoundedShareOfMax(int value, int max, string expectedStyle)
    {
        Assert.That(Fill(RenderBar(value, max)).GetAttribute("style"), Is.EqualTo(expectedStyle));
    }

    // Regression: an over-full camp (45 of 40 after the organizer lowered the capacity) gave "width: 112%" and a
    // negative value a negative width; the fill stays within the track.
    [TestCase(45, 40, "width: 100%")]
    [TestCase(-3, 40, "width: 0%")]
    public void Fill_StaysWithinTheTrack(int value, int max, string expectedStyle)
    {
        var fill = Fill(RenderBar(value, max));

        Assert.That(fill.GetAttribute("style"), Is.EqualTo(expectedStyle));
    }

    [TestCase(ProgressBarColor.Primary, "bg-primary")]
    [TestCase(ProgressBarColor.Success, "bg-green-500")]
    [TestCase(ProgressBarColor.Warning, "bg-yellow-400")]
    [TestCase(ProgressBarColor.Error, "bg-red-500")]
    [TestCase(ProgressBarColor.Info, "bg-blue-500")]
    public void Color_UpTo90Percent_IsTheChosenColor(ProgressBarColor color, string expectedClass)
    {
        Assert.That(Fill(RenderBar(45, 50, color)).ClassList, Does.Contain(expectedClass));
    }

    // Capacity almost gone: above 90 % the bar turns red whatever colour was chosen.
    [TestCase(89, 100, false)]
    [TestCase(90, 100, false)]
    [TestCase(91, 100, true)]
    [TestCase(19, 20, true)]
    [TestCase(20, 20, true)]
    public void Color_Above90Percent_TurnsRed(int value, int max, bool expectRed)
    {
        var fill = Fill(RenderBar(value, max, ProgressBarColor.Info));

        Assert.That(fill.ClassList.Contains("bg-red-500"), Is.EqualTo(expectRed));
    }

    [TestCase(false, 0)]
    [TestCase(true, 1)]
    public void Label_ShowsValueOfMax_OnlyWhenAsked(bool showLabel, int expectedLabels)
    {
        var cut = RenderBar(12, 40, showLabel: showLabel);

        Assert.That(cut.FindAll("span").Select(s => s.TextContent.Trim()), Is.EqualTo(Enumerable.Repeat("12 / 40", expectedLabels)));
    }

    // ===== Segments (capacity split by gender) =====

    [Test]
    public void Segments_RenderOneBarEach_WithItsClassAndShareOfMax()
    {
        var cut = Render<ProgressBar>(p => p
            .Add(x => x.AriaLabel, "Obsazenost")
            .Add(x => x.Value, 9)
            .Add(x => x.Max, 20)
            .Add(x => x.ShowLabel, true)
            .Add(x => x.Segments, new List<ProgressBarSegment>
            {
                new() { Value = 5, CssClass = "bg-blue-500", Label = "male" },
                new() { Value = 3, CssClass = "bg-pink-500", Label = "female" },
                new() { Value = 1, CssClass = "bg-amber-500", Label = "other" }
            }));

        var bars = cut.FindAll("[role=progressbar][data-segmented='true'] > [data-segment]");
        Assert.Multiple(() =>
        {
            Assert.That(bars.Select(b => b.GetAttribute("data-segment")), Is.EqualTo(new[] { "male", "female", "other" }));
            Assert.That(bars.Select(b => b.GetAttribute("style")), Is.EqualTo(new[] { "width: 25%", "width: 15%", "width: 5%" }));
            Assert.That(bars[1].ClassList, Does.Contain("bg-pink-500"));
            Assert.That(cut.Find("span").TextContent.Trim(), Is.EqualTo("9 / 20"));
        });
    }

    // CSS needs a decimal point: under cs-CZ (CzechCultureSetUp) a culture-formatted "33,33%" would be an invalid width.
    [Test]
    public void Segments_FractionalWidth_UsesTheInvariantDecimalPoint()
    {
        var cut = Render<ProgressBar>(p => p
            .Add(x => x.AriaLabel, "Obsazenost")
            .Add(x => x.Value, 1)
            .Add(x => x.Max, 3)
            .Add(x => x.Segments, new List<ProgressBarSegment> { new() { Value = 1, CssClass = "bg-blue-500", Label = "male" } }));

        Assert.That(cut.Find("[data-segment='male']").GetAttribute("style"), Is.EqualTo("width: 33.33%"));
    }

    [Test]
    public void NoSegments_RendersTheSingleBar()
    {
        var withNull = Render<ProgressBar>(p => p.Add(x => x.AriaLabel, "Obsazenost").Add(x => x.Value, 10).Add(x => x.Max, 20).Add(x => x.Segments, null));
        var withEmpty = Render<ProgressBar>(p => p.Add(x => x.AriaLabel, "Obsazenost").Add(x => x.Value, 10).Add(x => x.Max, 20).Add(x => x.Segments, new List<ProgressBarSegment>()));

        Assert.Multiple(() =>
        {
            Assert.That(withNull.FindAll("[data-segmented]"), Is.Empty);
            Assert.That(withEmpty.FindAll("[data-segmented]"), Is.Empty);
            Assert.That(Fill(withNull).GetAttribute("style"), Is.EqualTo("width: 50%"));
        });
    }
}
