using Bunit;
using Microsoft.AspNetCore.Components;
using Tabormat.Frontend.Components.Special;

namespace Tabormat.Frontend.Tests.Components.Special;

[TestFixture]
public class FloatingActionBarTests : BunitContext
{
    private int _deselects;

    // NUnit reuses the fixture instance for every test.
    [SetUp]
    public void ResetDeselects() => _deselects = 0;

    private IRenderedComponent<FloatingActionBar> RenderBar(int selectedCount, RenderFragment? actions = null, bool withCallback = true) =>
        Render<FloatingActionBar>(p =>
        {
            p.Add(x => x.SelectedCount, selectedCount).Add(x => x.Actions, actions);
            if (withCallback)
            {
                p.Add(x => x.OnDeselectAll, () => _deselects++);
            }
        });

    [TestCase(0)]
    [TestCase(-1)]
    public void NothingSelected_HidesTheBar(int count)
    {
        Assert.That(RenderBar(count).Markup.Trim(), Is.Empty);
    }

    // Czech plural: 1 → položka vybrána, 2–4 → položky vybrány, 5+ (also 21) → položek vybráno.
    [TestCase(1, "položka vybrána")]
    [TestCase(2, "položky vybrány")]
    [TestCase(4, "položky vybrány")]
    [TestCase(5, "položek vybráno")]
    [TestCase(21, "položek vybráno")]
    [TestCase(22, "položek vybráno")]
    [TestCase(100, "položek vybráno")]
    public void Selection_ShowsTheCountWithItsCzechPlural_InANamedToolbar(int count, string label)
    {
        var cut = RenderBar(count);

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[role=toolbar]").GetAttribute("aria-label"), Is.EqualTo("Hromadné akce"));
            Assert.That(cut.Find("[data-selected-count]").TextContent, Is.EqualTo(count.ToString()));
            Assert.That(cut.Find("[data-selected-label]").TextContent, Is.EqualTo(label));
        });
    }

    [Test]
    public void Actions_RenderInTheToolbar()
    {
        var cut = RenderBar(3, b =>
        {
            b.OpenElement(0, "button");
            b.AddContent(1, "Schválit");
            b.CloseElement();
            b.OpenElement(2, "button");
            b.AddContent(3, "Zamítnout");
            b.CloseElement();
        });

        Assert.That(cut.FindAll("[role=toolbar] button").Select(b => b.TextContent.Trim()), Is.EqualTo(new[] { "Zrušit výběr", "Schválit", "Zamítnout" }));
    }

    [Test]
    public void DeselectAll_ReportsEveryClick()
    {
        var cut = RenderBar(2);

        var button = cut.Find("button");
        Assert.That(button.GetAttribute("type"), Is.EqualTo("button"));
        button.Click();
        button.Click();

        Assert.That(_deselects, Is.EqualTo(2));
    }

    [Test]
    public void DeselectAll_WithoutCallback_DoesNotThrow()
    {
        var cut = RenderBar(2, withCallback: false);

        Assert.DoesNotThrow(() => cut.Find("button").Click());
    }

    // Layout regressions: centred next to the AppShell sidebar, under modals (z-50), "Zrušit výběr" on one line.
    [Test]
    public void Bar_IsCentredInTheContentArea_BelowModals_WithAOneLineDeselect()
    {
        var cut = RenderBar(1);

        var outer = cut.Find("[data-floating-action-bar]");
        Assert.Multiple(() =>
        {
            Assert.That(outer.ClassList, Does.Contain("lg:left-[calc(50%+8rem)]"));
            // As wide as the content area allows (the four participant actions on one line), never past its edge.
            Assert.That(outer.ClassList, Does.Contain("lg:max-w-[min(64rem,calc(100vw-16rem))]"));
            Assert.That(outer.ClassList, Does.Contain("z-40").And.Not.Contain("z-50"));
            Assert.That(cut.Find("button").ClassList, Does.Contain("whitespace-nowrap"));
        });
    }
}
