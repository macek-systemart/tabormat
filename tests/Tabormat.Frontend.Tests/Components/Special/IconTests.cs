using Bunit;
using NUnit.Framework;
using Tabormat.Frontend.Components.Special;
using static Tabormat.Frontend.Components.Special.Icon;

namespace Tabormat.Frontend.Tests.Components.Special;

[TestFixture]
public class IconTests : BunitContext
{
    [Test]
    public void DefaultIcon_RendersSpanWithMaterialClass()
    {
        var cut = Render<Icon>(parameters => parameters
            .Add(p => p.Name, "dashboard"));

        var span = cut.Find("span");
        Assert.That(span.TextContent, Is.EqualTo("dashboard"));
        Assert.That(span.ClassList, Does.Contain("material-symbols-outlined"));
    }

    [Test]
    public void DefaultIcon_HasMediumSize()
    {
        var cut = Render<Icon>(parameters => parameters
            .Add(p => p.Name, "dashboard"));

        var span = cut.Find("span");
        Assert.That(span.ClassList, Does.Contain("text-[20px]"));
    }

    [Test]
    public void SizeSm_RendersSmallIcon()
    {
        var cut = Render<Icon>(parameters => parameters
            .Add(p => p.Name, "search")
            .Add(p => p.Size, IconSize.Sm));

        var span = cut.Find("span");
        Assert.That(span.ClassList, Does.Contain("text-[16px]"));
        Assert.That(span.ClassList, Does.Not.Contain("text-[20px]"));
    }

    [Test]
    public void SizeMd_RendersMediumIcon()
    {
        var cut = Render<Icon>(parameters => parameters
            .Add(p => p.Name, "home")
            .Add(p => p.Size, IconSize.Md));

        var span = cut.Find("span");
        Assert.That(span.ClassList, Does.Contain("text-[20px]"));
    }

    [Test]
    public void SizeLg_RendersLargeIcon()
    {
        var cut = Render<Icon>(parameters => parameters
            .Add(p => p.Name, "settings")
            .Add(p => p.Size, IconSize.Lg));

        var span = cut.Find("span");
        Assert.That(span.ClassList, Does.Contain("text-2xl"));
        Assert.That(span.ClassList, Does.Not.Contain("text-[20px]"));
    }

    [Test]
    public void Filled_AddsFillClass()
    {
        var cut = Render<Icon>(parameters => parameters
            .Add(p => p.Name, "favorite")
            .Add(p => p.Filled, true));

        var span = cut.Find("span");
        Assert.That(span.ClassList, Does.Contain("filled"));
    }

    [Test]
    public void NotFilled_DoesNotAddFillClass()
    {
        var cut = Render<Icon>(parameters => parameters
            .Add(p => p.Name, "favorite")
            .Add(p => p.Filled, false));

        var span = cut.Find("span");
        Assert.That(span.ClassList, Does.Not.Contain("filled"));
    }

    [Test]
    public void ExtraClass_IsApplied()
    {
        var cut = Render<Icon>(parameters => parameters
            .Add(p => p.Name, "add")
            .Add(p => p.Class, "text-red-500 mr-2"));

        var span = cut.Find("span");
        Assert.That(span.ClassList, Does.Contain("text-red-500"));
        Assert.That(span.ClassList, Does.Contain("mr-2"));
    }

    [Test]
    public void NullClass_DoesNotBreakRendering()
    {
        var cut = Render<Icon>(parameters => parameters
            .Add(p => p.Name, "check"));

        var span = cut.Find("span");
        Assert.That(span.ClassList, Does.Contain("material-symbols-outlined"));
    }

    [Test]
    public void AriaHidden_IsSet()
    {
        var cut = Render<Icon>(parameters => parameters
            .Add(p => p.Name, "close"));

        var span = cut.Find("span");
        Assert.That(span.GetAttribute("aria-hidden"), Is.EqualTo("true"));
    }

    [Test]
    public void AllParameters_WorkTogether()
    {
        var cut = Render<Icon>(parameters => parameters
            .Add(p => p.Name, "camping")
            .Add(p => p.Size, IconSize.Lg)
            .Add(p => p.Filled, true)
            .Add(p => p.Class, "custom-class"));

        var span = cut.Find("span");
        Assert.That(span.TextContent, Is.EqualTo("camping"));
        Assert.That(span.ClassList, Does.Contain("material-symbols-outlined"));
        Assert.That(span.ClassList, Does.Contain("text-2xl"));
        Assert.That(span.ClassList, Does.Contain("filled"));
        Assert.That(span.ClassList, Does.Contain("custom-class"));
        Assert.That(span.GetAttribute("aria-hidden"), Is.EqualTo("true"));
    }
}
