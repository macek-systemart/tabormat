using Bunit;
using Microsoft.AspNetCore.Components;
using Tabormat.Frontend.Components.Data;

namespace Tabormat.Frontend.Tests.Components.Data;

[TestFixture]
public class CardTests : BunitContext
{
    private static RenderFragment Text(string text) => b => b.AddContent(0, text);

    [Test]
    public void Slots_RenderHeaderBodyFooterInThisOrder()
    {
        var cut = Render<Card>(p => p
            .Add(x => x.Header, Text("Hlavička"))
            .Add(x => x.ChildContent, Text("Obsah"))
            .Add(x => x.Footer, Text("Patička")));

        var sections = cut.Find("div").Children.Select(c => c.TextContent.Trim());
        Assert.That(sections, Is.EqualTo(new[] { "Hlavička", "Obsah", "Patička" }));
    }

    [Test]
    public void WithoutHeaderAndFooter_RendersOnlyTheBody()
    {
        var cut = Render<Card>(p => p.Add(x => x.ChildContent, Text("Obsah")));

        var sections = cut.Find("div").Children.Select(c => c.TextContent.Trim());
        Assert.That(sections, Is.EqualTo(new[] { "Obsah" }));
    }

    // Padding=false lets tables and lists run to the card edge; the default pads every section.
    [TestCase(true, "p-6", "px-6")]
    [TestCase(false, "", "")]
    public void Padding_PadsEverySectionOnlyWhenOn(bool padding, string bodyPadding, string sectionPadding)
    {
        var cut = Render<Card>(p => p
            .Add(x => x.Padding, padding)
            .Add(x => x.Header, Text("H"))
            .Add(x => x.ChildContent, Text("B"))
            .Add(x => x.Footer, Text("F")));

        var sections = cut.Find("div").Children;
        Assert.Multiple(() =>
        {
            Assert.That(sections[1].ClassName ?? "", Is.EqualTo(bodyPadding));
            Assert.That(sections[0].ClassList.Contains("px-6"), Is.EqualTo(sectionPadding != ""));
            Assert.That(sections[2].ClassList.Contains("px-6"), Is.EqualTo(sectionPadding != ""));
        });
    }

    [Test]
    public void Padding_IsOnByDefault()
    {
        var cut = Render<Card>(p => p.Add(x => x.ChildContent, Text("B")));

        Assert.That(cut.Find("div > div").ClassName, Is.EqualTo("p-6"));
    }

    [TestCase(true, true)]
    [TestCase(false, false)]
    public void Hover_RaisesTheShadowOnlyWhenOn(bool hover, bool expectHoverShadow)
    {
        var cut = Render<Card>(p => p.Add(x => x.Hover, hover).Add(x => x.ChildContent, Text("B")));

        Assert.That(cut.Find("div").ClassList.Contains("hover:shadow-md"), Is.EqualTo(expectHoverShadow));
    }
}
