using Bunit;
using NUnit.Framework;
using Tabormat.Frontend.Components.Forms;
using static Tabormat.Frontend.Components.Forms.Select;

namespace Tabormat.Frontend.Tests.Components.Forms;

[TestFixture]
public class SelectTests : BunitContext
{
    private static List<SelectOption> SampleOptions => new()
    {
        new SelectOption("cz", "Česká republika"),
        new SelectOption("sk", "Slovensko"),
        new SelectOption("pl", "Polsko")
    };

    [Test]
    public void RendersSelect_Element()
    {
        var cut = Render<Select>(parameters => parameters
            .Add(p => p.Options, SampleOptions));

        var select = cut.Find("select");
        Assert.That(select, Is.Not.Null);
    }

    [Test]
    public void RendersLabel_WhenProvided()
    {
        var cut = Render<Select>(parameters => parameters
            .Add(p => p.Label, "Země")
            .Add(p => p.Options, SampleOptions));

        var label = cut.Find("label");
        Assert.That(label.TextContent.Trim(), Is.EqualTo("Země"));
    }

    [Test]
    public void DoesNotRenderLabel_WhenNotProvided()
    {
        var cut = Render<Select>(parameters => parameters
            .Add(p => p.Options, SampleOptions));

        Assert.That(cut.FindAll("label"), Has.Count.EqualTo(0));
    }

    [Test]
    public void RequiredStar_ShownWhenRequired()
    {
        var cut = Render<Select>(parameters => parameters
            .Add(p => p.Label, "Země")
            .Add(p => p.Required, true)
            .Add(p => p.Options, SampleOptions));

        var star = cut.Find("label span");
        Assert.That(star.TextContent, Is.EqualTo("*"));
        Assert.That(star.ClassList, Does.Contain("text-status-error-text"));
    }

    [Test]
    public void RequiredStar_NotShownWhenNotRequired()
    {
        var cut = Render<Select>(parameters => parameters
            .Add(p => p.Label, "Země")
            .Add(p => p.Required, false)
            .Add(p => p.Options, SampleOptions));

        Assert.That(cut.FindAll("label span"), Has.Count.EqualTo(0));
    }

    [Test]
    public void RendersOptions_FromList()
    {
        var cut = Render<Select>(parameters => parameters
            .Add(p => p.Options, SampleOptions));

        var options = cut.FindAll("select option");
        Assert.That(options, Has.Count.EqualTo(3));
        Assert.That(options[0].GetAttribute("value"), Is.EqualTo("cz"));
        Assert.That(options[0].TextContent, Is.EqualTo("Česká republika"));
        Assert.That(options[1].GetAttribute("value"), Is.EqualTo("sk"));
        Assert.That(options[1].TextContent, Is.EqualTo("Slovensko"));
        Assert.That(options[2].GetAttribute("value"), Is.EqualTo("pl"));
        Assert.That(options[2].TextContent, Is.EqualTo("Polsko"));
    }

    [Test]
    public void Placeholder_RenderedAsFirstDisabledOption()
    {
        var cut = Render<Select>(parameters => parameters
            .Add(p => p.Placeholder, "Vyberte zemi")
            .Add(p => p.Options, SampleOptions));

        var options = cut.FindAll("select option");
        Assert.That(options, Has.Count.EqualTo(4));
        Assert.That(options[0].TextContent, Is.EqualTo("Vyberte zemi"));
        Assert.That(options[0].HasAttribute("disabled"), Is.True);
        Assert.That(options[0].GetAttribute("value"), Is.EqualTo(""));
    }

    [Test]
    public void Placeholder_SelectedWhenNoValue()
    {
        var cut = Render<Select>(parameters => parameters
            .Add(p => p.Placeholder, "Vyberte zemi")
            .Add(p => p.Options, SampleOptions));

        var placeholderOption = cut.FindAll("select option")[0];
        Assert.That(placeholderOption.HasAttribute("selected"), Is.True);
    }

    [Test]
    public void Placeholder_NotSelectedWhenValueSet()
    {
        var cut = Render<Select>(parameters => parameters
            .Add(p => p.Placeholder, "Vyberte zemi")
            .Add(p => p.Value, "cz")
            .Add(p => p.Options, SampleOptions));

        var placeholderOption = cut.FindAll("select option")[0];
        Assert.That(placeholderOption.HasAttribute("selected"), Is.False);
    }

    [Test]
    public void NoPlaceholder_NoDisabledOption()
    {
        var cut = Render<Select>(parameters => parameters
            .Add(p => p.Options, SampleOptions));

        var options = cut.FindAll("select option");
        Assert.That(options, Has.Count.EqualTo(3));
        Assert.That(options[0].HasAttribute("disabled"), Is.False);
    }

    [Test]
    public void Value_SetsSelectedOption()
    {
        var cut = Render<Select>(parameters => parameters
            .Add(p => p.Value, "sk")
            .Add(p => p.Options, SampleOptions));

        var select = cut.Find("select");
        Assert.That(select.GetAttribute("value"), Is.EqualTo("sk"));
    }

    [Test]
    public void TwoWayBinding_ValueChanged()
    {
        string? newValue = null;
        var cut = Render<Select>(parameters => parameters
            .Add(p => p.Value, "")
            .Add(p => p.ValueChanged, (string? v) => newValue = v)
            .Add(p => p.Options, SampleOptions));

        var select = cut.Find("select");
        select.Change("sk");

        Assert.That(newValue, Is.EqualTo("sk"));
    }

    [Test]
    public void AppearanceNone_Applied()
    {
        var cut = Render<Select>(parameters => parameters
            .Add(p => p.Options, SampleOptions));

        var select = cut.Find("select");
        Assert.That(select.ClassList, Does.Contain("appearance-none"));
    }

    // Regression: @tailwindcss/forms draws its own arrow as a background image, so the select showed two arrows
    // next to the keyboard_arrow_down icon.
    [Test]
    public void FormsPluginArrow_IsRemoved_OnlyTheIconRemains()
    {
        var cut = Render<Select>(parameters => parameters
            .Add(p => p.Options, SampleOptions));

        Assert.That(cut.Find("select").ClassList, Does.Contain("bg-none"));
        Assert.That(cut.FindAll("span.material-symbols-outlined"), Has.Count.EqualTo(1));
    }

    [Test]
    public void CustomArrow_RenderedAsIcon()
    {
        var cut = Render<Select>(parameters => parameters
            .Add(p => p.Options, SampleOptions));

        var icon = cut.Find("span.material-symbols-outlined");
        Assert.That(icon.TextContent.Trim(), Is.EqualTo("keyboard_arrow_down"));
    }

    [Test]
    public void ErrorMessage_RenderedInRed()
    {
        var cut = Render<Select>(parameters => parameters
            .Add(p => p.ErrorMessage, "Vyberte položku")
            .Add(p => p.Options, SampleOptions));

        var errorP = cut.Find("p");
        Assert.That(errorP.TextContent, Is.EqualTo("Vyberte položku"));
        Assert.That(errorP.ClassList, Does.Contain("text-status-error-text"));
        Assert.That(errorP.ClassList, Does.Contain("text-xs"));
        Assert.That(errorP.ClassList, Does.Contain("font-medium"));
    }

    [Test]
    public void ErrorMessage_SelectHasErrorBorder()
    {
        var cut = Render<Select>(parameters => parameters
            .Add(p => p.ErrorMessage, "Chyba")
            .Add(p => p.Options, SampleOptions));

        var select = cut.Find("select");
        Assert.That(select.ClassList, Does.Contain("border-status-error-text"));
    }

    [Test]
    public void NoErrorMessage_SelectHasNormalBorder()
    {
        var cut = Render<Select>(parameters => parameters
            .Add(p => p.Options, SampleOptions));

        var select = cut.Find("select");
        Assert.That(select.ClassList, Does.Contain("border-border-input"));
        Assert.That(select.ClassList, Does.Not.Contain("border-status-error-text"));
    }

    [Test]
    public void NoErrorMessage_NoParagraph()
    {
        var cut = Render<Select>(parameters => parameters
            .Add(p => p.Options, SampleOptions));

        Assert.That(cut.FindAll("p"), Has.Count.EqualTo(0));
    }

    [Test]
    public void AriaInvalid_SetWhenError()
    {
        var cut = Render<Select>(parameters => parameters
            .Add(p => p.ErrorMessage, "Chyba")
            .Add(p => p.Options, SampleOptions));

        var select = cut.Find("select");
        Assert.That(select.GetAttribute("aria-invalid"), Is.EqualTo("true"));
    }

    [Test]
    public void AriaInvalid_NotSetWhenNoError()
    {
        var cut = Render<Select>(parameters => parameters
            .Add(p => p.Options, SampleOptions));

        var select = cut.Find("select");
        Assert.That(select.GetAttribute("aria-invalid"), Is.Null);
    }

    [Test]
    public void AriaDescribedBy_LinksToError()
    {
        var cut = Render<Select>(parameters => parameters
            .Add(p => p.ErrorMessage, "Chyba")
            .Add(p => p.Options, SampleOptions));

        var select = cut.Find("select");
        var errorP = cut.Find("p");
        var describedBy = select.GetAttribute("aria-describedby");
        Assert.That(describedBy, Is.Not.Null);
        Assert.That(errorP.Id, Is.EqualTo(describedBy));
    }

    [Test]
    public void AriaDescribedBy_NotSetWhenNoError()
    {
        var cut = Render<Select>(parameters => parameters
            .Add(p => p.Options, SampleOptions));

        var select = cut.Find("select");
        Assert.That(select.GetAttribute("aria-describedby"), Is.Null);
    }

    [Test]
    public void LabelFor_MatchesSelectId()
    {
        var cut = Render<Select>(parameters => parameters
            .Add(p => p.Label, "Země")
            .Add(p => p.Options, SampleOptions));

        var label = cut.Find("label");
        var select = cut.Find("select");
        Assert.That(label.GetAttribute("for"), Is.EqualTo(select.Id));
    }

    [Test]
    public void NullOptions_RendersNoOptions()
    {
        var cut = Render<Select>(parameters => parameters
            .Add(p => p.Placeholder, "Vyberte"));

        var options = cut.FindAll("select option");
        Assert.That(options, Has.Count.EqualTo(1)); // Only placeholder
    }

    [Test]
    public void EmptyOptions_RendersNoRegularOptions()
    {
        var cut = Render<Select>(parameters => parameters
            .Add(p => p.Placeholder, "Vyberte")
            .Add(p => p.Options, new List<SelectOption>()));

        var options = cut.FindAll("select option");
        Assert.That(options, Has.Count.EqualTo(1)); // Only placeholder
    }

    [Test]
    public void AllParameters_WorkTogether()
    {
        string? result = null;
        var cut = Render<Select>(parameters => parameters
            .Add(p => p.Label, "Země")
            .Add(p => p.Placeholder, "Vyberte zemi")
            .Add(p => p.Value, "cz")
            .Add(p => p.ValueChanged, (string? v) => result = v)
            .Add(p => p.Required, true)
            .Add(p => p.Options, SampleOptions)
            .Add(p => p.ErrorMessage, "Pole je povinné"));

        var label = cut.Find("label");
        Assert.That(label.TextContent, Does.Contain("Země"));
        Assert.That(label.TextContent, Does.Contain("*"));

        var select = cut.Find("select");
        Assert.That(select.GetAttribute("value"), Is.EqualTo("cz"));
        Assert.That(select.ClassList, Does.Contain("appearance-none"));
        Assert.That(select.ClassList, Does.Contain("h-12"));
        Assert.That(select.ClassList, Does.Contain("pl-4"));
        Assert.That(select.ClassList, Does.Contain("pr-10"));
        Assert.That(select.ClassList, Does.Contain("border-status-error-text"));
        Assert.That(select.GetAttribute("aria-invalid"), Is.EqualTo("true"));

        var options = cut.FindAll("select option");
        Assert.That(options[0].TextContent, Is.EqualTo("Vyberte zemi"));
        Assert.That(options[0].HasAttribute("disabled"), Is.True);

        var errorP = cut.Find("p");
        Assert.That(errorP.TextContent, Is.EqualTo("Pole je povinné"));

        var icon = cut.Find("span.material-symbols-outlined");
        Assert.That(icon.TextContent.Trim(), Is.EqualTo("keyboard_arrow_down"));
    }
}
