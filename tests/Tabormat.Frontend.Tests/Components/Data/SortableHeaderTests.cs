using Bunit;
using Microsoft.AspNetCore.Components;
using NUnit.Framework;
using Tabormat.Frontend.Components.Data;
using Tabormat.Frontend.Services;

namespace Tabormat.Frontend.Tests.Components.Data;

/// <summary>B-101: a column header that sorts its table: a button in the th, aria-sort on the sorted column only.</summary>
[TestFixture]
public class SortableHeaderTests : BunitContext
{
    private IRenderedComponent<SortableHeader> RenderHeader(TableSort sort, Action<string>? onSort = null) =>
        Render<SortableHeader>(p => p
            .Add(x => x.Title, "Jméno")
            .Add(x => x.Key, "name")
            .Add(x => x.Sort, sort)
            .Add(x => x.OnSort, EventCallback.Factory.Create<string>(this, k => onSort?.Invoke(k))));

    [Test]
    public void Unsorted_HasNoAriaSort_AndKeepsTheTitleAsItsText()
    {
        var cut = RenderHeader(new TableSort("age", false));

        var th = cut.Find("th");
        Assert.Multiple(() =>
        {
            Assert.That(th.HasAttribute("aria-sort"), Is.False);
            Assert.That(th.GetAttribute("scope"), Is.EqualTo("col"));
            Assert.That(th.TextContent.Trim(), Is.EqualTo("Jméno"), "the direction mark is an SVG, not ligature text");
            Assert.That(cut.Find("svg").GetAttribute("data-sort-mark"), Is.EqualTo("none"));
        });
    }

    [TestCase(false, "ascending")]
    [TestCase(true, "descending")]
    public void Sorted_SaysItsDirection(bool descending, string expected)
    {
        var cut = RenderHeader(new TableSort("name", descending));

        Assert.That(cut.Find("th").GetAttribute("aria-sort"), Is.EqualTo(expected));
        Assert.That(cut.Find("svg").GetAttribute("data-sort-mark"), Is.EqualTo(expected));
    }

    [Test]
    public void Click_AsksTheTableToSortByItsKey()
    {
        string? asked = null;
        var cut = RenderHeader(default, k => asked = k);

        cut.Find("th button").Click();

        Assert.That(asked, Is.EqualTo("name"));
    }
}
