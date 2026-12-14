using Bunit;
using NUnit.Framework;
using Tabormat.Frontend.Components.Forms;

namespace Tabormat.Frontend.Tests.Components.Forms;

[TestFixture]
public class NumberInputTests : BunitContext
{
    [Test]
    public void EmptyValue_RendersAnEmptyInput_NotZero()
    {
        var cut = Render<NumberInput>();

        Assert.That(cut.Find("input").GetAttribute("value") ?? string.Empty, Is.Empty);
    }

    [Test]
    public void Zero_IsRenderedAsZero()
    {
        var cut = Render<NumberInput>(p => p.Add(x => x.Value, 0m));

        Assert.That(cut.Find("input").GetAttribute("value"), Is.EqualTo("0"));
    }

    [Test]
    public void Decimal_IsRenderedWithAPoint_WhateverTheCulture()
    {
        var cut = Render<NumberInput>(p => p.Add(x => x.Value, 2.5m));

        Assert.That(cut.Find("input").GetAttribute("value"), Is.EqualTo("2.5"));
    }

    [Test]
    public void RendersLabelAndRequiredMarker()
    {
        var cut = Render<NumberInput>(p => p.Add(x => x.Label, "Počet sourozenců").Add(x => x.Required, true));

        Assert.That(cut.Find("label").TextContent, Does.Contain("Počet sourozenců"));
        Assert.That(cut.Find("label").GetAttribute("for"), Is.EqualTo(cut.Find("input").Id));
        Assert.That(cut.Find("input").GetAttribute("aria-required"), Is.EqualTo("true"));
    }

    [TestCase("0", 0)]
    [TestCase("2.5", 2.5)]
    [TestCase("2,5", 2.5)]
    [TestCase(" 7 ", 7)]
    [TestCase("-1.25", -1.25)]
    public void Change_ParsesTheNumberTheBrowserSends(string typed, double expected)
    {
        decimal? received = null;
        var cut = Render<NumberInput>(p => p.Add(x => x.ValueChanged, (decimal? v) => received = v));

        cut.Find("input").Change(typed);

        Assert.That(received, Is.EqualTo((decimal)expected));
    }

    [TestCase("")]
    [TestCase("  ")]
    [TestCase("abc")]
    public void Change_WithNoNumber_ReportsNoValue(string typed)
    {
        decimal? received = 99m;
        var cut = Render<NumberInput>(p => p
            .Add(x => x.Value, 3m)
            .Add(x => x.ValueChanged, (decimal? v) => received = v));

        cut.Find("input").Change(typed);

        Assert.That(received, Is.Null);
    }

    [Test]
    public void ErrorMessage_IsLinkedToTheInput()
    {
        var cut = Render<NumberInput>(p => p.Add(x => x.ErrorMessage, "Pole je povinné"));

        var input = cut.Find("input");
        Assert.That(input.GetAttribute("aria-invalid"), Is.EqualTo("true"));
        Assert.That(cut.Find($"#{input.GetAttribute("aria-describedby")}").TextContent, Is.EqualTo("Pole je povinné"));
    }

    [Test]
    public void MinAndMax_AreOnlyHintsForTheBrowser()
    {
        var cut = Render<NumberInput>(p => p.Add(x => x.Min, 0m).Add(x => x.Max, 10m));

        var input = cut.Find("input");
        Assert.That(input.GetAttribute("min"), Is.EqualTo("0"));
        Assert.That(input.GetAttribute("max"), Is.EqualTo("10"));
        Assert.That(input.GetAttribute("step"), Is.EqualTo("any"));
    }
}
