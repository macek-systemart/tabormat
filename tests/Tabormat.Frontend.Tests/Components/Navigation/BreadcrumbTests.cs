using Bunit;
using Tabormat.Frontend.Components.Navigation;
using static Tabormat.Frontend.Components.Navigation.Breadcrumb;

namespace Tabormat.Frontend.Tests.Components.Navigation;

[TestFixture]
public class BreadcrumbTests : BunitContext
{
    private static List<BreadcrumbItem> Items(int count) =>
        Enumerable.Range(1, count).Select(i => new BreadcrumbItem { Label = $"Úroveň {i}", Href = $"/uroven-{i}" }).ToList();

    [TestCase(1)]
    [TestCase(2)]
    [TestCase(4)]
    public void EveryItemButTheLastIsALink_TheLastIsTheCurrentPage(int count)
    {
        var cut = Render<Breadcrumb>(p => p.Add(x => x.Items, Items(count)));

        var links = cut.FindAll("ol > li > a");
        var current = cut.Find("ol > li[aria-current='page']");
        Assert.Multiple(() =>
        {
            Assert.That(links.Select(a => (a.TextContent, a.GetAttribute("href"))),
                Is.EqualTo(Enumerable.Range(1, count - 1).Select(i => ($"Úroveň {i}", $"/uroven-{i}"))));
            Assert.That(current.TextContent, Is.EqualTo($"Úroveň {count}"));
            Assert.That(current.QuerySelector("a"), Is.Null, "the current page is not a link");
        });
    }

    // Screen readers read the list; the slashes between items are decoration.
    [TestCase(1, 0)]
    [TestCase(3, 2)]
    public void Separators_StandBetweenItems_HiddenFromScreenReaders(int count, int separators)
    {
        var cut = Render<Breadcrumb>(p => p.Add(x => x.Items, Items(count)));

        var hidden = cut.FindAll("ol > li[aria-hidden='true']");
        Assert.Multiple(() =>
        {
            Assert.That(hidden.Select(s => s.TextContent), Is.EqualTo(Enumerable.Repeat("/", separators)));
            Assert.That(cut.Find("ol").Children.Select(c => c.GetAttribute("aria-hidden") == "true" ? "/" : "item"),
                Is.EqualTo(Enumerable.Range(0, 2 * count - 1).Select(i => i % 2 == 0 ? "item" : "/")));
        });
    }

    // O14: on 390 px a long camp name wrapped over 4–5 lines in the 64 px header and ran over the theme and user buttons.
    // bUnit has no layout, so the contract is pinned in the classes that keep the trail on one line (a visual check at
    // 390 px is in the test notes of the O14 commit).
    [Test]
    public void Trail_NeverWraps_AndCanShrinkInsideTheHeader()
    {
        var cut = Render<Breadcrumb>(p => p.Add(x => x.Items, Items(3)));

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("nav").ClassList, Does.Contain("min-w-0"), "the nav may shrink below its content");
            Assert.That(cut.Find("nav").ClassList, Does.Contain("overflow-hidden"), "whatever is left over is clipped, never drawn over the header buttons");
            Assert.That(cut.Find("ol").ClassList, Does.Contain("min-w-0"));
            Assert.That(cut.Find("ol").ClassList, Does.Contain("flex-nowrap"), "no second line");
        });
    }

    // A camp name can have 120 characters: at 640+ px, where the parents show, a long parent must give way too, otherwise
    // it keeps its full width and squeezes the current page to nothing (and runs over the header buttons).
    [Test]
    public void Parents_CanShrinkAndAreCutWithAnEllipsis_SoALongNameNeverSqueezesTheCurrentPage()
    {
        var cut = Render<Breadcrumb>(p => p.Add(x => x.Items, Items(3)));

        var parents = cut.FindAll("ol > li").Where(li => li.QuerySelector("a") is not null).ToList();

        Assert.Multiple(() =>
        {
            Assert.That(parents, Has.Count.EqualTo(2));
            Assert.That(parents.All(li => li.ClassList.Contains("min-w-0") && !li.ClassList.Contains("shrink-0")), Is.True);
            Assert.That(parents.All(li => li.QuerySelector("a")!.ClassList.Contains("truncate")), Is.True);
            Assert.That(cut.FindAll("ol > li[aria-hidden='true']").All(s => s.ClassList.Contains("shrink-0")), Is.True,
                "the slashes keep their width");
        });
    }

    [Test]
    public void CurrentPage_IsCutWithAnEllipsis_InsteadOfWrapping()
    {
        var cut = Render<Breadcrumb>(p => p.Add(x => x.Items, Items(3)));

        var current = cut.Find("ol > li[aria-current='page']");

        // The parents give way first; the current page keeps its width up to the width of the trail and is cut only then.
        Assert.That(current.ClassList, Does.Contain("shrink-0").And.Contain("max-w-full").And.Contain("min-w-0"));
        Assert.That(current.QuerySelector("span")!.ClassList, Does.Contain("truncate"));
    }

    // Below sm only the current page shows; the parents (and the slashes) are for wider screens.
    [Test]
    public void OnPhones_OnlyTheCurrentPageShows_TheRestAppearsFromSmUp()
    {
        var cut = Render<Breadcrumb>(p => p.Add(x => x.Items, Items(3)));

        var children = cut.Find("ol").Children;

        Assert.Multiple(() =>
        {
            Assert.That(children.Count(c => !c.ClassList.Contains("hidden")), Is.EqualTo(1), "one item visible on a phone");
            Assert.That(children.Last().GetAttribute("aria-current"), Is.EqualTo("page"));
            Assert.That(children.Take(children.Length - 1).All(c => c.ClassList.Contains("hidden") && c.ClassList.Contains("sm:block")),
                Is.True, "the parents and the slashes come back from sm up");
        });
    }

    [Test]
    public void NoItems_RendersOnlyTheNamedNav()
    {
        var empty = Render<Breadcrumb>(p => p.Add(x => x.Items, new List<BreadcrumbItem>()));
        var none = Render<Breadcrumb>(p => p.Add(x => x.Items, null));

        Assert.Multiple(() =>
        {
            Assert.That(empty.FindAll("li"), Is.Empty);
            Assert.That(none.FindAll("ol"), Is.Empty);
            Assert.That(none.Find("nav").GetAttribute("aria-label"), Is.EqualTo("Drobečková navigace"));
        });
    }
}
