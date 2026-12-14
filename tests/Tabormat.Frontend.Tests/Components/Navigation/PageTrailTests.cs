using Bunit;
using Tabormat.Frontend.Components.Navigation;

namespace Tabormat.Frontend.Tests.Components.Navigation;

/// <summary>B-121: a page's own trail — on a phone one "← parent" link, from sm up the whole trail (public layout only).</summary>
[TestFixture]
public class PageTrailTests : BunitContext
{
    private static readonly PageTrailItem[] ThreeSteps =
    [
        new("Přehled", "/organizer/dashboard"),
        new("Tábory", "/organizer/camps", new Dictionary<string, object> { ["data-camps-link"] = "" }),
        new("Letní tábor"),
    ];

    [Test]
    public void PublicLayout_WholeTrailFromSm_OnlyTheParentAsABackLinkOnAPhone()
    {
        var cut = Render<PageTrail>(p => p.Add(x => x.Items, ThreeSteps));

        var nav = cut.Find("nav[aria-label='Drobečková navigace'][data-page-trail]");
        var steps = nav.QuerySelectorAll("li:not([aria-hidden])");
        Assert.That(steps.Select(s => Normalize(s.TextContent)), Is.EqualTo(new[] { "Přehled", "Tábory", "Letní tábor" }));
        // The parent of the current page stays on a phone (with the back arrow); the rest shows from sm up.
        Assert.That(steps[0].ClassList, Does.Contain("hidden").And.Contain("sm:flex"));
        Assert.That(steps[1].ClassList, Does.Contain("flex").And.Not.Contain("hidden"));
        Assert.That(steps[1].QuerySelector("a[href='/organizer/camps'][data-camps-link] .material-symbols-outlined")!.ClassList, Does.Contain("sm:hidden"));
        Assert.That(steps[2].GetAttribute("aria-current"), Is.EqualTo("page"));
        Assert.That(steps[2].ClassList, Does.Contain("hidden").And.Contain("sm:block"));
        Assert.That(steps[2].QuerySelector("a"), Is.Null);
    }

    // In the AppShell the header has the trail from sm up: no second trail, only the phone's back link (B-035, B-200).
    [Test]
    public void AppShell_OnlyThePhonesBackLink()
    {
        var cut = Render<PageTrail>(p => p.Add(x => x.Items, ThreeSteps).Add(x => x.HeaderShowsTrail, true));

        Assert.That(cut.FindAll("nav"), Is.Empty);
        var trail = cut.Find("[data-page-trail]");
        Assert.That(trail.ClassList, Does.Contain("sm:hidden"));
        var links = trail.QuerySelectorAll("a");
        Assert.That(links, Has.Length.EqualTo(1));
        Assert.That(links[0].GetAttribute("href"), Is.EqualTo("/organizer/camps"));
        Assert.That(links[0].HasAttribute("data-camps-link"), Is.True);
        Assert.That(links[0].ClassList, Does.Contain("min-h-11"), "a 44 px touch target");
        Assert.That(trail.TextContent, Does.Not.Contain("Letní tábor"), "the current page is the h1");
    }

    [Test]
    public void SingleItem_RendersNothing()
    {
        var cut = Render<PageTrail>(p => p.Add(x => x.Items, new[] { new PageTrailItem("Katalog") }));

        Assert.That(cut.Markup.Trim(), Is.Empty);
    }

    private static string Normalize(string text) => string.Join(' ', text.Replace("arrow_back", "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}
