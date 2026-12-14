using Bunit;
using Tabormat.Frontend.Components.Special;
using static Tabormat.Frontend.Components.Special.LoadingSkeleton;

namespace Tabormat.Frontend.Tests.Components.Special;

[TestFixture]
public class LoadingSkeletonTests : BunitContext
{
    private IRenderedComponent<LoadingSkeleton> RenderSkeleton(SkeletonType? type = null, int? count = null, string? width = null, string? height = null) =>
        Render<LoadingSkeleton>(p =>
        {
            if (type is { } t) p.Add(x => x.Type, t);
            if (count is { } c) p.Add(x => x.Count, c);
            p.Add(x => x.Width, width).Add(x => x.Height, height);
        });

    private static IEnumerable<AngleSharp.Dom.IElement> Shimmers(IRenderedComponent<LoadingSkeleton> cut) =>
        cut.FindAll("[role=status] .animate-shimmer");

    [TestCase(SkeletonType.Text, 1)]
    [TestCase(SkeletonType.Card, 1)]
    [TestCase(SkeletonType.TableRow, 3)]
    [TestCase(SkeletonType.Circle, 1)]
    [TestCase(SkeletonType.Rectangle, 1)]
    public void EveryType_IsACzechLoadingStatus_WithShimmeringPlaceholders(SkeletonType type, int placeholders)
    {
        var cut = RenderSkeleton(type);

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[role=status]").Select(s => s.GetAttribute("aria-label")), Is.EqualTo(new[] { "Načítání" }));
            Assert.That(Shimmers(cut).Count(), Is.EqualTo(placeholders));
        });
    }

    // A busy region: assistive technology waits for the content, and tests/e2e/support/ready.ts waits until none is left.
    [TestCase(SkeletonType.Text)]
    [TestCase(SkeletonType.Card)]
    [TestCase(SkeletonType.TableRow)]
    [TestCase(SkeletonType.Circle)]
    [TestCase(SkeletonType.Rectangle)]
    public void EveryType_IsABusyRegion(SkeletonType type)
    {
        var cut = RenderSkeleton(type, count: 2);

        Assert.That(cut.FindAll("[role=status]").Select(s => s.GetAttribute("aria-busy")), Is.EqualTo(new[] { "true", "true" }));
    }

    [Test]
    public void Default_IsOneTextLine()
    {
        var cut = RenderSkeleton();

        Assert.That(Shimmers(cut).Single().ClassList, Does.Contain("w-full").And.Contain("h-4"));
    }

    [TestCase(0, 0)]
    [TestCase(1, 1)]
    [TestCase(3, 3)]
    public void Count_RepeatsTheSkeleton(int count, int expected)
    {
        Assert.That(RenderSkeleton(SkeletonType.Card, count).FindAll("[role=status]"), Has.Count.EqualTo(expected));
    }

    // Each type has its own default size; a given Width/Height replaces it (pages size skeletons like their content).
    [TestCase(SkeletonType.Text, "w-full", "h-4")]
    [TestCase(SkeletonType.Card, "w-full", "h-32")]
    [TestCase(SkeletonType.Circle, "w-10", "h-10")]
    [TestCase(SkeletonType.Rectangle, "w-full", "h-20")]
    public void WidthAndHeight_ReplaceTheTypesDefaults(SkeletonType type, string defaultWidth, string defaultHeight)
    {
        var standard = Shimmers(RenderSkeleton(type)).Single();
        var custom = Shimmers(RenderSkeleton(type, width: "w-1/3", height: "h-8")).Single();

        Assert.Multiple(() =>
        {
            Assert.That(standard.ClassList, Does.Contain(defaultWidth).And.Contain(defaultHeight));
            Assert.That(custom.ClassList, Does.Contain("w-1/3").And.Contain("h-8"));
            Assert.That(custom.ClassList, Does.Not.Contain(defaultWidth).And.Not.Contain(defaultHeight));
        });
    }

    [Test]
    public void TableRow_HeightAppliesToEveryCell()
    {
        var cells = Shimmers(RenderSkeleton(SkeletonType.TableRow, height: "h-6")).ToList();

        Assert.That(cells.Select(c => c.ClassList.Contains("h-6")), Is.EqualTo(new[] { true, true, true }));
    }
}
