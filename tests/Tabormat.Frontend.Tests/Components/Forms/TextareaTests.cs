using Bunit;
using NUnit.Framework;
using Tabormat.Frontend.Components.Forms;

namespace Tabormat.Frontend.Tests.Components.Forms;

[TestFixture]
public class TextareaTests : BunitContext
{
    [Test]
    public void RendersTextarea_DefaultRows()
    {
        var cut = Render<Textarea>();

        var textarea = cut.Find("textarea");
        Assert.That(textarea.GetAttribute("rows"), Is.EqualTo("4"));
    }

    [Test]
    public void RendersTextarea_CustomRows()
    {
        var cut = Render<Textarea>(parameters => parameters
            .Add(p => p.Rows, 8));

        var textarea = cut.Find("textarea");
        Assert.That(textarea.GetAttribute("rows"), Is.EqualTo("8"));
    }

    [Test]
    public void RendersLabel_WhenProvided()
    {
        var cut = Render<Textarea>(parameters => parameters
            .Add(p => p.Label, "Popis"));

        var label = cut.Find("label");
        Assert.That(label.TextContent.Trim(), Is.EqualTo("Popis"));
    }

    [Test]
    public void DoesNotRenderLabel_WhenNotProvided()
    {
        var cut = Render<Textarea>();

        Assert.That(cut.FindAll("label"), Has.Count.EqualTo(0));
    }

    [Test]
    public void RequiredStar_ShownWhenRequired()
    {
        var cut = Render<Textarea>(parameters => parameters
            .Add(p => p.Label, "Popis")
            .Add(p => p.Required, true));

        var star = cut.Find("label span");
        Assert.That(star.TextContent, Is.EqualTo("*"));
        Assert.That(star.ClassList, Does.Contain("text-status-error-text"));
    }

    [Test]
    public void RequiredStar_NotShownWhenNotRequired()
    {
        var cut = Render<Textarea>(parameters => parameters
            .Add(p => p.Label, "Popis")
            .Add(p => p.Required, false));

        Assert.That(cut.FindAll("label span"), Has.Count.EqualTo(0));
    }

    [Test]
    public void Placeholder_IsApplied()
    {
        var cut = Render<Textarea>(parameters => parameters
            .Add(p => p.Placeholder, "Zadejte popis"));

        var textarea = cut.Find("textarea");
        Assert.That(textarea.GetAttribute("placeholder"), Is.EqualTo("Zadejte popis"));
    }

    [Test]
    public void Value_IsRendered()
    {
        var cut = Render<Textarea>(parameters => parameters
            .Add(p => p.Value, "Obsah textu"));

        var textarea = cut.Find("textarea");
        Assert.That(textarea.TextContent, Is.EqualTo("Obsah textu"));
    }

    [Test]
    public void TwoWayBinding_ValueChanged()
    {
        string? newValue = null;
        var cut = Render<Textarea>(parameters => parameters
            .Add(p => p.Value, "")
            .Add(p => p.ValueChanged, (string? v) => newValue = v));

        var textarea = cut.Find("textarea");
        textarea.Input("nový text");

        Assert.That(newValue, Is.EqualTo("nový text"));
    }

    [Test]
    public void MaxLength_IsApplied()
    {
        var cut = Render<Textarea>(parameters => parameters
            .Add(p => p.MaxLength, 200));

        var textarea = cut.Find("textarea");
        Assert.That(textarea.GetAttribute("maxlength"), Is.EqualTo("200"));
    }

    [Test]
    public void NoMaxLength_AttributeNotSet()
    {
        var cut = Render<Textarea>();

        var textarea = cut.Find("textarea");
        Assert.That(textarea.GetAttribute("maxlength"), Is.Null);
    }

    [Test]
    public void Counter_ShownWhenMaxLength()
    {
        var cut = Render<Textarea>(parameters => parameters
            .Add(p => p.MaxLength, 100)
            .Add(p => p.Value, "Hello"));

        var counter = cut.Find("[data-char-counter]");
        Assert.That(counter.TextContent, Is.EqualTo("5/100"));
    }

    [Test]
    public void Counter_NotShownWhenNoMaxLength()
    {
        var cut = Render<Textarea>(parameters => parameters
            .Add(p => p.Value, "Hello"));

        Assert.That(cut.FindAll("[data-char-counter]"), Has.Count.EqualTo(0));
    }

    [Test]
    public void Counter_ShowsZeroWhenEmpty()
    {
        var cut = Render<Textarea>(parameters => parameters
            .Add(p => p.MaxLength, 100));

        var counter = cut.Find("[data-char-counter]");
        Assert.That(counter.TextContent, Is.EqualTo("0/100"));
    }

    [Test]
    public void Counter_NormalColor_UnderThreshold()
    {
        var cut = Render<Textarea>(parameters => parameters
            .Add(p => p.MaxLength, 100)
            .Add(p => p.Value, "Hello"));

        var counter = cut.Find("[data-char-counter]");
        Assert.That(counter.ClassList, Does.Contain("text-text-muted"));
        Assert.That(counter.ClassList, Does.Not.Contain("text-status-error-text"));
    }

    [Test]
    public void Counter_RedColor_Over90Percent()
    {
        var value = new string('a', 91);
        var cut = Render<Textarea>(parameters => parameters
            .Add(p => p.MaxLength, 100)
            .Add(p => p.Value, value));

        var counter = cut.Find("[data-char-counter]");
        Assert.That(counter.ClassList, Does.Contain("text-status-error-text"));
        Assert.That(counter.ClassList, Does.Not.Contain("text-text-muted"));
    }

    [Test]
    public void Counter_NormalColor_AtExactly90Percent()
    {
        var value = new string('a', 90);
        var cut = Render<Textarea>(parameters => parameters
            .Add(p => p.MaxLength, 100)
            .Add(p => p.Value, value));

        var counter = cut.Find("[data-char-counter]");
        Assert.That(counter.ClassList, Does.Contain("text-text-muted"));
    }

    [Test]
    public void Counter_RedColor_At100Percent()
    {
        var value = new string('a', 100);
        var cut = Render<Textarea>(parameters => parameters
            .Add(p => p.MaxLength, 100)
            .Add(p => p.Value, value));

        var counter = cut.Find("[data-char-counter]");
        Assert.That(counter.ClassList, Does.Contain("text-status-error-text"));
    }

    [Test]
    public void ErrorMessage_RenderedInRed()
    {
        var cut = Render<Textarea>(parameters => parameters
            .Add(p => p.ErrorMessage, "Pole je povinne"));

        var errorP = cut.Find("p");
        Assert.That(errorP.TextContent, Is.EqualTo("Pole je povinne"));
        Assert.That(errorP.ClassList, Does.Contain("text-status-error-text"));
        Assert.That(errorP.ClassList, Does.Contain("text-xs"));
    }

    [Test]
    public void ErrorMessage_TextareaHasErrorBorder()
    {
        var cut = Render<Textarea>(parameters => parameters
            .Add(p => p.ErrorMessage, "Chyba"));

        var textarea = cut.Find("textarea");
        Assert.That(textarea.ClassList, Does.Contain("border-status-error-text"));
    }

    [Test]
    public void NoErrorMessage_TextareaHasNormalBorder()
    {
        var cut = Render<Textarea>();

        var textarea = cut.Find("textarea");
        Assert.That(textarea.ClassList, Does.Contain("border-border-input"));
        Assert.That(textarea.ClassList, Does.Not.Contain("border-status-error-text"));
    }

    [Test]
    public void NoErrorMessage_NoParagraph()
    {
        var cut = Render<Textarea>();

        Assert.That(cut.FindAll("p"), Has.Count.EqualTo(0));
    }

    [Test]
    public void AriaInvalid_SetWhenError()
    {
        var cut = Render<Textarea>(parameters => parameters
            .Add(p => p.ErrorMessage, "Chyba"));

        var textarea = cut.Find("textarea");
        Assert.That(textarea.GetAttribute("aria-invalid"), Is.EqualTo("true"));
    }

    [Test]
    public void AriaInvalid_NotSetWhenNoError()
    {
        var cut = Render<Textarea>();

        var textarea = cut.Find("textarea");
        Assert.That(textarea.GetAttribute("aria-invalid"), Is.Null);
    }

    [Test]
    public void AriaDescribedBy_LinksToError()
    {
        var cut = Render<Textarea>(parameters => parameters
            .Add(p => p.ErrorMessage, "Chyba"));

        var textarea = cut.Find("textarea");
        var errorP = cut.Find("p");
        var describedBy = textarea.GetAttribute("aria-describedby");
        Assert.That(describedBy, Is.Not.Null);
        Assert.That(errorP.Id, Is.EqualTo(describedBy));
    }

    [Test]
    public void LabelFor_MatchesTextareaId()
    {
        var cut = Render<Textarea>(parameters => parameters
            .Add(p => p.Label, "Test"));

        var label = cut.Find("label");
        var textarea = cut.Find("textarea");
        Assert.That(label.GetAttribute("for"), Is.EqualTo(textarea.Id));
    }

    [Test]
    public void Counter_UpdatesOnInput()
    {
        var cut = Render<Textarea>(parameters => parameters
            .Add(p => p.MaxLength, 100)
            .Add(p => p.Value, "")
            .Add(p => p.ValueChanged, (string? _) => { }));

        var textarea = cut.Find("textarea");
        textarea.Input("abc");

        var counter = cut.Find("[data-char-counter]");
        Assert.That(counter.TextContent, Is.EqualTo("3/100"));
    }

    [Test]
    public void AllParameters_WorkTogether()
    {
        string? result = null;
        var cut = Render<Textarea>(parameters => parameters
            .Add(p => p.Label, "Popis")
            .Add(p => p.Placeholder, "Zadejte popis")
            .Add(p => p.Value, "Obsah")
            .Add(p => p.ValueChanged, (string? v) => result = v)
            .Add(p => p.MaxLength, 200)
            .Add(p => p.Rows, 6)
            .Add(p => p.Required, true)
            .Add(p => p.ErrorMessage, "Popis je povinny"));

        var label = cut.Find("label");
        Assert.That(label.TextContent, Does.Contain("Popis"));
        Assert.That(label.TextContent, Does.Contain("*"));

        var textarea = cut.Find("textarea");
        Assert.That(textarea.GetAttribute("placeholder"), Is.EqualTo("Zadejte popis"));
        Assert.That(textarea.GetAttribute("rows"), Is.EqualTo("6"));
        Assert.That(textarea.GetAttribute("maxlength"), Is.EqualTo("200"));
        Assert.That(textarea.TextContent, Is.EqualTo("Obsah"));
        Assert.That(textarea.ClassList, Does.Contain("border-status-error-text"));
        Assert.That(textarea.GetAttribute("aria-invalid"), Is.EqualTo("true"));

        var counter = cut.Find("[data-char-counter]");
        Assert.That(counter.TextContent, Is.EqualTo("5/200"));

        var errorP = cut.Find("p");
        Assert.That(errorP.TextContent, Is.EqualTo("Popis je povinny"));
    }
}
