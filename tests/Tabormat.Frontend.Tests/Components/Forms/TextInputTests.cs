using Bunit;
using NUnit.Framework;
using Tabormat.Frontend.Components.Forms;

namespace Tabormat.Frontend.Tests.Components.Forms;

[TestFixture]
public class TextInputTests : BunitContext
{
    [Test]
    public void RendersInput_WithDefaultType()
    {
        var cut = Render<TextInput>();

        var input = cut.Find("input");
        Assert.That(input.GetAttribute("type"), Is.EqualTo("text"));
    }

    // A13: the autocomplete purpose reaches the input; nothing is rendered when it is not set.
    [Test]
    public void Autocomplete_IsRenderedOnlyWhenSet()
    {
        var plain = Render<TextInput>();
        var password = Render<TextInput>(parameters => parameters
            .Add(p => p.Type, "password")
            .Add(p => p.Autocomplete, "new-password"));

        Assert.That(plain.Find("input").HasAttribute("autocomplete"), Is.False);
        Assert.That(password.Find("input").GetAttribute("autocomplete"), Is.EqualTo("new-password"));
    }

    [Test]
    public void RendersLabel_WhenProvided()
    {
        var cut = Render<TextInput>(parameters => parameters
            .Add(p => p.Label, "E-mail"));

        var label = cut.Find("label");
        Assert.That(label.TextContent.Trim(), Is.EqualTo("E-mail"));
    }

    [Test]
    public void DoesNotRenderLabel_WhenNotProvided()
    {
        var cut = Render<TextInput>();

        Assert.That(cut.FindAll("label"), Has.Count.EqualTo(0));
    }

    [Test]
    public void RequiredStar_ShownWhenRequired()
    {
        var cut = Render<TextInput>(parameters => parameters
            .Add(p => p.Label, "E-mail")
            .Add(p => p.Required, true));

        var star = cut.Find("label span");
        Assert.That(star.TextContent, Is.EqualTo("*"));
        Assert.That(star.ClassList, Does.Contain("text-status-error-text"));
    }

    [Test]
    public void RequiredStar_NotShownWhenNotRequired()
    {
        var cut = Render<TextInput>(parameters => parameters
            .Add(p => p.Label, "E-mail")
            .Add(p => p.Required, false));

        Assert.That(cut.FindAll("label span"), Has.Count.EqualTo(0));
    }

    [Test]
    public void Placeholder_IsApplied()
    {
        var cut = Render<TextInput>(parameters => parameters
            .Add(p => p.Placeholder, "Zadejte e-mail"));

        var input = cut.Find("input");
        Assert.That(input.GetAttribute("placeholder"), Is.EqualTo("Zadejte e-mail"));
    }

    [Test]
    public void Value_IsRendered()
    {
        var cut = Render<TextInput>(parameters => parameters
            .Add(p => p.Value, "test@example.com"));

        var input = cut.Find("input");
        Assert.That(input.GetAttribute("value"), Is.EqualTo("test@example.com"));
    }

    [Test]
    public void TwoWayBinding_ValueChanged()
    {
        string? newValue = null;
        var cut = Render<TextInput>(parameters => parameters
            .Add(p => p.Value, "")
            .Add(p => p.ValueChanged, (string? v) => newValue = v));

        var input = cut.Find("input");
        input.Input("nový text");

        Assert.That(newValue, Is.EqualTo("nový text"));
    }

    [Test]
    public void Type_Email()
    {
        var cut = Render<TextInput>(parameters => parameters
            .Add(p => p.Type, "email"));

        var input = cut.Find("input");
        Assert.That(input.GetAttribute("type"), Is.EqualTo("email"));
    }

    [Test]
    public void Type_Password()
    {
        var cut = Render<TextInput>(parameters => parameters
            .Add(p => p.Type, "password"));

        var input = cut.Find("input");
        Assert.That(input.GetAttribute("type"), Is.EqualTo("password"));
    }

    // B-071: a password field can show what was typed (a typo on a phone); the button keeps its name, says the state
    // with aria-pressed and is not part of the label (getByLabel(/^Heslo/) finds only the input).
    [Test]
    public void Password_EyeButton_ShowsAndHidesThePassword()
    {
        var cut = Render<TextInput>(parameters => parameters
            .Add(p => p.Type, "password")
            .Add(p => p.Label, "Heslo"));

        var toggle = cut.Find("button[data-password-toggle]");
        Assert.That(toggle.GetAttribute("type"), Is.EqualTo("button"), "never submits the form");
        Assert.That(toggle.GetAttribute("aria-label"), Is.EqualTo("Zobrazit heslo"));
        Assert.That(toggle.GetAttribute("aria-pressed"), Is.EqualTo("false"));
        Assert.That(toggle.GetAttribute("aria-controls"), Is.EqualTo(cut.Find("input").Id));
        Assert.That(cut.Find("label").QuerySelector("button"), Is.Null);

        toggle.Click();

        Assert.That(cut.Find("input").GetAttribute("type"), Is.EqualTo("text"));
        Assert.That(cut.Find("button[data-password-toggle]").GetAttribute("aria-pressed"), Is.EqualTo("true"));
        Assert.That(cut.Find("button[data-password-toggle]").GetAttribute("title"), Is.EqualTo("Skrýt heslo"));

        cut.Find("button[data-password-toggle]").Click();

        Assert.That(cut.Find("input").GetAttribute("type"), Is.EqualTo("password"));
        Assert.That(cut.Find("button[data-password-toggle]").GetAttribute("aria-pressed"), Is.EqualTo("false"));
    }

    [Test]
    public void Password_EyeButton_CanBeTurnedOff_AndOtherTypesHaveNone()
    {
        var withoutToggle = Render<TextInput>(parameters => parameters
            .Add(p => p.Type, "password")
            .Add(p => p.ShowPasswordToggle, false));
        var email = Render<TextInput>(parameters => parameters.Add(p => p.Type, "email"));

        Assert.That(withoutToggle.FindAll("button"), Is.Empty);
        Assert.That(email.FindAll("button"), Is.Empty);
    }

    [Test]
    public void Type_Tel()
    {
        var cut = Render<TextInput>(parameters => parameters
            .Add(p => p.Type, "tel"));

        var input = cut.Find("input");
        Assert.That(input.GetAttribute("type"), Is.EqualTo("tel"));
    }

    [Test]
    public void ErrorMessage_RenderedInRed()
    {
        var cut = Render<TextInput>(parameters => parameters
            .Add(p => p.ErrorMessage, "Pole je povinné"));

        var errorP = cut.Find("p");
        Assert.That(errorP.TextContent, Is.EqualTo("Pole je povinné"));
        Assert.That(errorP.ClassList, Does.Contain("text-status-error-text"));
        Assert.That(errorP.ClassList, Does.Contain("text-xs"));
    }

    [Test]
    public void ErrorMessage_InputHasErrorBorder()
    {
        var cut = Render<TextInput>(parameters => parameters
            .Add(p => p.ErrorMessage, "Chyba"));

        var input = cut.Find("input");
        Assert.That(input.ClassList, Does.Contain("border-status-error-text"));
    }

    [Test]
    public void NoErrorMessage_InputHasNormalBorder()
    {
        var cut = Render<TextInput>();

        var input = cut.Find("input");
        Assert.That(input.ClassList, Does.Contain("border-border-input"));
        Assert.That(input.ClassList, Does.Not.Contain("border-status-error-text"));
    }

    [Test]
    public void HelperText_RenderedInGray()
    {
        var cut = Render<TextInput>(parameters => parameters
            .Add(p => p.HelperText, "Zadejte platný e-mail"));

        var helperP = cut.Find("p");
        Assert.That(helperP.TextContent, Is.EqualTo("Zadejte platný e-mail"));
        Assert.That(helperP.ClassList, Does.Contain("text-text-muted"));
        Assert.That(helperP.ClassList, Does.Contain("text-xs"));
    }

    [Test]
    public void ErrorMessage_TakesPriorityOverHelperText()
    {
        var cut = Render<TextInput>(parameters => parameters
            .Add(p => p.ErrorMessage, "Chyba")
            .Add(p => p.HelperText, "Nápověda"));

        var paragraphs = cut.FindAll("p");
        Assert.That(paragraphs, Has.Count.EqualTo(1));
        Assert.That(paragraphs[0].TextContent, Is.EqualTo("Chyba"));
        Assert.That(paragraphs[0].ClassList, Does.Contain("text-status-error-text"));
    }

    [Test]
    public void NoErrorNoHelper_NoParagraph()
    {
        var cut = Render<TextInput>();

        Assert.That(cut.FindAll("p"), Has.Count.EqualTo(0));
    }

    [Test]
    public void Disabled_AppliesDisabledStyles()
    {
        var cut = Render<TextInput>(parameters => parameters
            .Add(p => p.Disabled, true));

        var input = cut.Find("input");
        Assert.That(input.HasAttribute("disabled"), Is.True);
        Assert.That(input.ClassList, Does.Contain("opacity-50"));
        Assert.That(input.ClassList, Does.Contain("cursor-not-allowed"));
    }

    [Test]
    public void NotDisabled_NoDisabledStyles()
    {
        var cut = Render<TextInput>(parameters => parameters
            .Add(p => p.Disabled, false));

        var input = cut.Find("input");
        Assert.That(input.ClassList, Does.Not.Contain("opacity-50"));
        Assert.That(input.ClassList, Does.Not.Contain("cursor-not-allowed"));
    }

    [Test]
    public void MaxLength_IsApplied()
    {
        var cut = Render<TextInput>(parameters => parameters
            .Add(p => p.MaxLength, 100));

        var input = cut.Find("input");
        Assert.That(input.GetAttribute("maxlength"), Is.EqualTo("100"));
    }

    [Test]
    public void NoMaxLength_AttributeNotSet()
    {
        var cut = Render<TextInput>();

        var input = cut.Find("input");
        Assert.That(input.GetAttribute("maxlength"), Is.Null);
    }

    [Test]
    public void AriaInvalid_SetWhenError()
    {
        var cut = Render<TextInput>(parameters => parameters
            .Add(p => p.ErrorMessage, "Chyba"));

        var input = cut.Find("input");
        Assert.That(input.GetAttribute("aria-invalid"), Is.EqualTo("true"));
    }

    [Test]
    public void AriaInvalid_NotSetWhenNoError()
    {
        var cut = Render<TextInput>();

        var input = cut.Find("input");
        Assert.That(input.GetAttribute("aria-invalid"), Is.Null);
    }

    [Test]
    public void AriaDescribedBy_LinksToError()
    {
        var cut = Render<TextInput>(parameters => parameters
            .Add(p => p.ErrorMessage, "Chyba"));

        var input = cut.Find("input");
        var errorP = cut.Find("p");
        var describedBy = input.GetAttribute("aria-describedby");
        Assert.That(describedBy, Is.Not.Null);
        Assert.That(errorP.Id, Is.EqualTo(describedBy));
    }

    [Test]
    public void AriaDescribedBy_LinksToHelper()
    {
        var cut = Render<TextInput>(parameters => parameters
            .Add(p => p.HelperText, "Nápověda"));

        var input = cut.Find("input");
        var helperP = cut.Find("p");
        var describedBy = input.GetAttribute("aria-describedby");
        Assert.That(describedBy, Is.Not.Null);
        Assert.That(helperP.Id, Is.EqualTo(describedBy));
    }

    [Test]
    public void LabelFor_MatchesInputId()
    {
        var cut = Render<TextInput>(parameters => parameters
            .Add(p => p.Label, "Test"));

        var label = cut.Find("label");
        var input = cut.Find("input");
        Assert.That(label.GetAttribute("for"), Is.EqualTo(input.Id));
    }

    [Test]
    public void AllParameters_WorkTogether()
    {
        string? result = null;
        var cut = Render<TextInput>(parameters => parameters
            .Add(p => p.Label, "Heslo")
            .Add(p => p.Placeholder, "Zadejte heslo")
            .Add(p => p.Value, "tajné")
            .Add(p => p.ValueChanged, (string? v) => result = v)
            .Add(p => p.Type, "password")
            .Add(p => p.Required, true)
            .Add(p => p.MaxLength, 50)
            .Add(p => p.ErrorMessage, "Heslo je příliš krátké"));

        var label = cut.Find("label");
        Assert.That(label.TextContent, Does.Contain("Heslo"));
        Assert.That(label.TextContent, Does.Contain("*"));

        var input = cut.Find("input");
        Assert.That(input.GetAttribute("type"), Is.EqualTo("password"));
        Assert.That(input.GetAttribute("placeholder"), Is.EqualTo("Zadejte heslo"));
        Assert.That(input.GetAttribute("value"), Is.EqualTo("tajné"));
        Assert.That(input.GetAttribute("maxlength"), Is.EqualTo("50"));
        Assert.That(input.ClassList, Does.Contain("border-status-error-text"));
        Assert.That(input.GetAttribute("aria-invalid"), Is.EqualTo("true"));

        var errorP = cut.Find("p");
        Assert.That(errorP.TextContent, Is.EqualTo("Heslo je příliš krátké"));
    }
}
