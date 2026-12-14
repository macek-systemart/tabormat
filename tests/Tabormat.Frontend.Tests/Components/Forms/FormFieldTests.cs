using Bunit;
using NUnit.Framework;
using Tabormat.Frontend.Components.Forms;

namespace Tabormat.Frontend.Tests.Components.Forms;

[TestFixture]
public class FormFieldTests : BunitContext
{
    // --- Structure ---

    [Test]
    public void RendersChildContent()
    {
        var cut = Render<FormField>(p => p
            .AddChildContent("<input type='text' class='test-input' />"));

        var input = cut.Find("input.test-input");
        Assert.That(input, Is.Not.Null);
    }

    [Test]
    public void RendersChildContent_InsideWrapper()
    {
        var cut = Render<FormField>(p => p
            .AddChildContent("<span class='child-element'>Test</span>"));

        var wrapper = cut.Find("div");
        var child = wrapper.QuerySelector("span.child-element");
        Assert.That(child, Is.Not.Null);
        Assert.That(child!.TextContent, Is.EqualTo("Test"));
    }

    // --- Label ---

    [Test]
    public void RendersLabel_WhenProvided()
    {
        var cut = Render<FormField>(p => p
            .Add(x => x.Label, "Jméno"));

        var label = cut.Find("label");
        Assert.That(label.TextContent.Trim(), Does.Contain("Jméno"));
    }

    [Test]
    public void Label_NotRendered_WhenNull()
    {
        var cut = Render<FormField>();

        var labels = cut.FindAll("label");
        Assert.That(labels, Has.Count.EqualTo(0));
    }

    [Test]
    public void Label_NotRendered_WhenEmpty()
    {
        var cut = Render<FormField>(p => p
            .Add(x => x.Label, ""));

        var labels = cut.FindAll("label");
        Assert.That(labels, Has.Count.EqualTo(0));
    }

    [Test]
    public void Label_AboveChildContent()
    {
        var cut = Render<FormField>(p => p
            .Add(x => x.Label, "Pole")
            .AddChildContent("<input class='test-child' />"));

        var wrapper = cut.Find("div");
        var children = wrapper.Children;
        // Label should be first, then child content
        Assert.That(children[0].TagName, Is.EqualTo("LABEL"));
        Assert.That(children[1].TagName, Is.EqualTo("INPUT"));
    }

    [Test]
    public void Label_HasForAttribute_WhenProvided()
    {
        var cut = Render<FormField>(p => p
            .Add(x => x.Label, "Pole")
            .Add(x => x.For, "my-input-id"));

        var label = cut.Find("label");
        Assert.That(label.GetAttribute("for"), Is.EqualTo("my-input-id"));
    }

    [Test]
    public void Label_ForAttribute_Null_WhenNotProvided()
    {
        var cut = Render<FormField>(p => p
            .Add(x => x.Label, "Pole"));

        var label = cut.Find("label");
        Assert.That(label.GetAttribute("for"), Is.Null);
    }

    // --- Required asterisk ---

    [Test]
    public void ShowsRequiredAsterisk_WhenRequired()
    {
        var cut = Render<FormField>(p => p
            .Add(x => x.Label, "Email")
            .Add(x => x.Required, true));

        var asterisk = cut.Find("label span");
        Assert.That(asterisk.TextContent, Is.EqualTo("*"));
    }

    [Test]
    public void NoAsterisk_WhenNotRequired()
    {
        var cut = Render<FormField>(p => p
            .Add(x => x.Label, "Email")
            .Add(x => x.Required, false));

        var spans = cut.FindAll("label span");
        Assert.That(spans, Has.Count.EqualTo(0));
    }

    [Test]
    public void NoAsterisk_WhenRequiredDefault()
    {
        var cut = Render<FormField>(p => p
            .Add(x => x.Label, "Email"));

        var spans = cut.FindAll("label span");
        Assert.That(spans, Has.Count.EqualTo(0));
    }

    // --- Error message ---

    [Test]
    public void RendersErrorMessage_WhenProvided()
    {
        var cut = Render<FormField>(p => p
            .Add(x => x.ErrorMessage, "Toto pole je povinné"));

        var error = cut.Find("p");
        Assert.That(error.TextContent, Is.EqualTo("Toto pole je povinné"));
    }

    [Test]
    public void ErrorMessage_NotRendered_WhenNull()
    {
        var cut = Render<FormField>();

        var paragraphs = cut.FindAll("p");
        Assert.That(paragraphs, Has.Count.EqualTo(0));
    }

    [Test]
    public void ErrorMessage_NotRendered_WhenEmpty()
    {
        var cut = Render<FormField>(p => p
            .Add(x => x.ErrorMessage, ""));

        var paragraphs = cut.FindAll("p");
        Assert.That(paragraphs, Has.Count.EqualTo(0));
    }

    [Test]
    public void ErrorMessage_BelowChildContent()
    {
        var cut = Render<FormField>(p => p
            .Add(x => x.Label, "Pole")
            .Add(x => x.ErrorMessage, "Chyba")
            .AddChildContent("<input class='test-child' />"));

        var wrapper = cut.Find("div");
        var children = wrapper.Children;
        // Label first, then child, then error
        Assert.That(children[0].TagName, Is.EqualTo("LABEL"));
        Assert.That(children[1].TagName, Is.EqualTo("INPUT"));
        Assert.That(children[2].TagName, Is.EqualTo("P"));
        Assert.That(children[2].TextContent, Is.EqualTo("Chyba"));
    }

    // --- Helper text ---

    [Test]
    public void RendersHelperText_WhenProvided()
    {
        var cut = Render<FormField>(p => p
            .Add(x => x.HelperText, "Zadejte celé jméno"));

        var helper = cut.Find("p");
        Assert.That(helper.TextContent, Is.EqualTo("Zadejte celé jméno"));
    }

    [Test]
    public void HelperText_NotRendered_WhenNull()
    {
        var cut = Render<FormField>();

        var paragraphs = cut.FindAll("p");
        Assert.That(paragraphs, Has.Count.EqualTo(0));
    }

    [Test]
    public void HelperText_NotRendered_WhenEmpty()
    {
        var cut = Render<FormField>(p => p
            .Add(x => x.HelperText, ""));

        var paragraphs = cut.FindAll("p");
        Assert.That(paragraphs, Has.Count.EqualTo(0));
    }

    // --- Error takes priority over helper text ---

    [Test]
    public void ErrorMessage_TakesPriorityOverHelperText()
    {
        var cut = Render<FormField>(p => p
            .Add(x => x.ErrorMessage, "Chyba")
            .Add(x => x.HelperText, "Nápověda"));

        var paragraphs = cut.FindAll("p");
        Assert.That(paragraphs, Has.Count.EqualTo(1));
        Assert.That(paragraphs[0].TextContent, Is.EqualTo("Chyba"));
        Assert.That(paragraphs[0].ClassList, Does.Contain("text-status-error-text"));
    }

    [Test]
    public void HelperText_ShownWhenNoError()
    {
        var cut = Render<FormField>(p => p
            .Add(x => x.HelperText, "Nápověda"));

        var paragraphs = cut.FindAll("p");
        Assert.That(paragraphs, Has.Count.EqualTo(1));
        Assert.That(paragraphs[0].TextContent, Is.EqualTo("Nápověda"));
        Assert.That(paragraphs[0].ClassList, Does.Contain("text-text-muted"));
    }

    // --- Consistent spacing ---

    // --- Combined parameters ---

    [Test]
    public void AllParameters_Combined()
    {
        var cut = Render<FormField>(p => p
            .Add(x => x.Label, "Email")
            .Add(x => x.Required, true)
            .Add(x => x.ErrorMessage, "Neplatný email")
            .Add(x => x.For, "email-field")
            .AddChildContent("<input id='email-field' type='email' class='test-input' />"));

        // Wrapper with spacing
        var wrapper = cut.Find("div");
        Assert.That(wrapper, Is.Not.Null);

        // Label with required asterisk and for attribute
        var label = cut.Find("label");
        Assert.That(label.TextContent.Trim(), Does.Contain("Email"));
        Assert.That(label.TextContent.Trim(), Does.Contain("*"));
        Assert.That(label.GetAttribute("for"), Is.EqualTo("email-field"));

        // Child content rendered
        var input = cut.Find("input.test-input");
        Assert.That(input, Is.Not.Null);
        Assert.That(input.GetAttribute("type"), Is.EqualTo("email"));

        // Error message shown
        var error = cut.Find("p");
        Assert.That(error.TextContent, Is.EqualTo("Neplatný email"));
        Assert.That(error.ClassList, Does.Contain("text-status-error-text"));
    }

    [Test]
    public void AllParameters_WithHelperText_NoError()
    {
        var cut = Render<FormField>(p => p
            .Add(x => x.Label, "Heslo")
            .Add(x => x.Required, true)
            .Add(x => x.HelperText, "Minimálně 8 znaků")
            .Add(x => x.For, "password-field")
            .AddChildContent("<input id='password-field' type='password' />"));

        // Label
        var label = cut.Find("label");
        Assert.That(label.TextContent.Trim(), Does.Contain("Heslo"));
        Assert.That(label.TextContent.Trim(), Does.Contain("*"));

        // Helper text (not error)
        var helper = cut.Find("p");
        Assert.That(helper.TextContent, Is.EqualTo("Minimálně 8 znaků"));
        Assert.That(helper.ClassList, Does.Contain("text-text-muted"));
    }

    [Test]
    public void NoLabel_NoError_NoHelper_OnlyChildContent()
    {
        var cut = Render<FormField>(p => p
            .AddChildContent("<div class='custom-field'>Custom</div>"));

        var wrapper = cut.Find("div");
        Assert.That(wrapper, Is.Not.Null);

        // Only child content, no label or paragraphs
        var labels = cut.FindAll("label");
        Assert.That(labels, Has.Count.EqualTo(0));

        var paragraphs = cut.FindAll("p");
        Assert.That(paragraphs, Has.Count.EqualTo(0));

        var custom = cut.Find("div.custom-field");
        Assert.That(custom.TextContent, Is.EqualTo("Custom"));
    }

    [Test]
    public void NoChildContent_StillRendersWrapper()
    {
        var cut = Render<FormField>(p => p
            .Add(x => x.Label, "Prázdné pole"));

        var wrapper = cut.Find("div");
        Assert.That(wrapper, Is.Not.Null);

        var label = cut.Find("label");
        Assert.That(label.TextContent.Trim(), Does.Contain("Prázdné pole"));
    }

    // --- Dark mode classes ---
}
