using Bunit;
using NUnit.Framework;
using Tabormat.Frontend.Components.Forms;

namespace Tabormat.Frontend.Tests.Components.Forms;

[TestFixture]
public class CheckboxTests : BunitContext
{
    [Test]
    public void RendersCheckbox_WithTypeCheckbox()
    {
        var cut = Render<Checkbox>();

        var input = cut.Find("input");
        Assert.That(input.GetAttribute("type"), Is.EqualTo("checkbox"));
    }

    [Test]
    public void RendersLabel_WhenProvided()
    {
        var cut = Render<Checkbox>(parameters => parameters
            .Add(p => p.Label, "Souhlasím s podmínkami"));

        var label = cut.Find("label");
        Assert.That(label.TextContent.Trim(), Is.EqualTo("Souhlasím s podmínkami"));
    }

    // An organizer's own consent text may run over several lines: its line breaks stay and the box sits at the first line.
    [TestCase(true)]
    [TestCase(false)]
    public void Multiline_KeepsTheLineBreaks_AndAlignsTheBoxToTheFirstLine(bool multiline)
    {
        var cut = Render<Checkbox>(parameters => parameters
            .Add(p => p.Label, "První řádek\nDruhý řádek")
            .Add(p => p.Multiline, multiline));

        Assert.That(cut.Find("label").ClassList.Contains("whitespace-pre-line"), Is.EqualTo(multiline));
        Assert.That(cut.Find("div").ClassList.Contains(multiline ? "items-start" : "items-center"), Is.True);
        Assert.That(cut.Find("input").ClassList.Contains("shrink-0"), Is.EqualTo(multiline));
    }

    // Regression: required boxes put a literal " *" into the label text, so screen readers read "hvězdička".
    [Test]
    public void Required_MarksInputAndHidesTheAsteriskFromScreenReaders()
    {
        var cut = Render<Checkbox>(parameters => parameters
            .Add(p => p.Label, "Umí plavat")
            .Add(p => p.Required, true));

        Assert.That(cut.Find("input").GetAttribute("aria-required"), Is.EqualTo("true"));
        var asterisk = cut.Find("label span");
        Assert.That(asterisk.TextContent, Is.EqualTo("*"));
        Assert.That(asterisk.GetAttribute("aria-hidden"), Is.EqualTo("true"));
        Assert.That(cut.Find("label").FirstChild!.TextContent.Trim(), Is.EqualTo("Umí plavat"));
    }

    [Test]
    public void NotRequired_HasNoAsteriskOrAriaRequired()
    {
        var cut = Render<Checkbox>(parameters => parameters.Add(p => p.Label, "Umí plavat"));

        Assert.That(cut.Find("input").HasAttribute("aria-required"), Is.False);
        Assert.That(cut.FindAll("label span"), Is.Empty);
    }

    [Test]
    public void DoesNotRenderLabel_WhenNotProvided()
    {
        var cut = Render<Checkbox>();

        Assert.That(cut.FindAll("label"), Has.Count.EqualTo(0));
    }

    [Test]
    public void LabelIsClickable_LinkedToCheckbox()
    {
        var cut = Render<Checkbox>(parameters => parameters
            .Add(p => p.Label, "Klikni na mě"));

        var label = cut.Find("label");
        var input = cut.Find("input");
        var inputId = input.GetAttribute("id");

        Assert.That(label.GetAttribute("for"), Is.EqualTo(inputId));
    }

    [Test]
    public void LabelHasCursorPointer_WhenNotDisabled()
    {
        var cut = Render<Checkbox>(parameters => parameters
            .Add(p => p.Label, "Podmínky"));

        var label = cut.Find("label");
        Assert.That(label.ClassList, Does.Contain("cursor-pointer"));
    }

    [Test]
    public void Checked_DefaultsFalse()
    {
        var cut = Render<Checkbox>();

        var input = cut.Find("input");
        Assert.That(input.GetAttribute("aria-checked"), Is.EqualTo("false"));
    }

    [Test]
    public void Checked_RendersCheckedState()
    {
        var cut = Render<Checkbox>(parameters => parameters
            .Add(p => p.Checked, true));

        var input = cut.Find("input");
        Assert.That(input.GetAttribute("aria-checked"), Is.EqualTo("true"));
    }

    [Test]
    public void TwoWayBinding_CheckedChanged_FiresOnChange()
    {
        bool newValue = false;
        var cut = Render<Checkbox>(parameters => parameters
            .Add(p => p.Checked, false)
            .Add(p => p.CheckedChanged, (bool value) => newValue = value));

        var input = cut.Find("input");
        input.Change(true);

        Assert.That(newValue, Is.True);
    }

    [Test]
    public void TwoWayBinding_Uncheck_FiresOnChange()
    {
        bool newValue = true;
        var cut = Render<Checkbox>(parameters => parameters
            .Add(p => p.Checked, true)
            .Add(p => p.CheckedChanged, (bool value) => newValue = value));

        var input = cut.Find("input");
        input.Change(false);

        Assert.That(newValue, Is.False);
    }

    [Test]
    public void CheckboxHasCursorPointer_WhenNotDisabled()
    {
        var cut = Render<Checkbox>();

        var input = cut.Find("input");
        Assert.That(input.ClassList, Does.Contain("cursor-pointer"));
    }

    [Test]
    public void Disabled_AddsDisabledAttribute()
    {
        var cut = Render<Checkbox>(parameters => parameters
            .Add(p => p.Disabled, true));

        var input = cut.Find("input");
        Assert.That(input.HasAttribute("disabled"), Is.True);
    }

    [Test]
    public void Disabled_CheckboxHasOpacity()
    {
        var cut = Render<Checkbox>(parameters => parameters
            .Add(p => p.Disabled, true));

        var input = cut.Find("input");
        Assert.That(input.ClassList, Does.Contain("opacity-50"));
    }

    [Test]
    public void Disabled_CheckboxHasCursorNotAllowed()
    {
        var cut = Render<Checkbox>(parameters => parameters
            .Add(p => p.Disabled, true));

        var input = cut.Find("input");
        Assert.That(input.ClassList, Does.Contain("cursor-not-allowed"));
    }

    [Test]
    public void Disabled_LabelHasOpacity()
    {
        var cut = Render<Checkbox>(parameters => parameters
            .Add(p => p.Label, "Podmínky")
            .Add(p => p.Disabled, true));

        var label = cut.Find("label");
        Assert.That(label.ClassList, Does.Contain("opacity-50"));
    }

    [Test]
    public void Disabled_LabelHasCursorNotAllowed()
    {
        var cut = Render<Checkbox>(parameters => parameters
            .Add(p => p.Label, "Podmínky")
            .Add(p => p.Disabled, true));

        var label = cut.Find("label");
        Assert.That(label.ClassList, Does.Contain("cursor-not-allowed"));
    }

    [Test]
    public void NotDisabled_NoDisabledAttribute()
    {
        var cut = Render<Checkbox>();

        var input = cut.Find("input");
        Assert.That(input.HasAttribute("disabled"), Is.False);
    }

    [Test]
    public void Indeterminate_AriaCheckedMixed()
    {
        var cut = Render<Checkbox>(parameters => parameters
            .Add(p => p.Indeterminate, true));

        var input = cut.Find("input");
        Assert.That(input.GetAttribute("aria-checked"), Is.EqualTo("mixed"));
    }

    [Test]
    public void Indeterminate_WithCheckedTrue_AriaCheckedMixed()
    {
        var cut = Render<Checkbox>(parameters => parameters
            .Add(p => p.Checked, true)
            .Add(p => p.Indeterminate, true));

        var input = cut.Find("input");
        Assert.That(input.GetAttribute("aria-checked"), Is.EqualTo("mixed"));
    }

    [Test]
    public void NotIndeterminate_CheckedFalse_AriaCheckedFalse()
    {
        var cut = Render<Checkbox>(parameters => parameters
            .Add(p => p.Checked, false)
            .Add(p => p.Indeterminate, false));

        var input = cut.Find("input");
        Assert.That(input.GetAttribute("aria-checked"), Is.EqualTo("false"));
    }

    [Test]
    public void NotIndeterminate_CheckedTrue_AriaCheckedTrue()
    {
        var cut = Render<Checkbox>(parameters => parameters
            .Add(p => p.Checked, true)
            .Add(p => p.Indeterminate, false));

        var input = cut.Find("input");
        Assert.That(input.GetAttribute("aria-checked"), Is.EqualTo("true"));
    }

    [Test]
    public void AllParametersCombined()
    {
        bool changed = false;
        var cut = Render<Checkbox>(parameters => parameters
            .Add(p => p.Label, "Aktivní")
            .Add(p => p.Checked, true)
            .Add(p => p.CheckedChanged, (bool _) => changed = true)
            .Add(p => p.Disabled, false)
            .Add(p => p.Indeterminate, false));

        var input = cut.Find("input");
        var label = cut.Find("label");

        Assert.That(input.GetAttribute("type"), Is.EqualTo("checkbox"));
        Assert.That(label.TextContent.Trim(), Is.EqualTo("Aktivní"));
        Assert.That(input.GetAttribute("aria-checked"), Is.EqualTo("true"));
        Assert.That(input.ClassList, Does.Contain("w-4"));
        Assert.That(input.ClassList, Does.Contain("h-4"));
        Assert.That(input.ClassList, Does.Contain("rounded"));
        Assert.That(label.GetAttribute("for"), Is.EqualTo(input.GetAttribute("id")));

        input.Change(false);
        Assert.That(changed, Is.True);
    }
}
