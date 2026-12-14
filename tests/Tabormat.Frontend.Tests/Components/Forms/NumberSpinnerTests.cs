using Bunit;
using NUnit.Framework;
using Tabormat.Frontend.Components.Forms;

namespace Tabormat.Frontend.Tests.Components.Forms;

[TestFixture]
public class NumberSpinnerTests : BunitContext
{
    // --- Structure ---

    [Test]
    public void RendersDecrementButton_IncrementButton_AndInput()
    {
        var cut = Render<NumberSpinner>();

        var buttons = cut.FindAll("button");
        Assert.That(buttons, Has.Count.EqualTo(2));

        var input = cut.Find("input");
        Assert.That(input.GetAttribute("type"), Is.EqualTo("number"));
    }

    [Test]
    public void DecrementButton_IsFirst_HasRemoveIcon()
    {
        var cut = Render<NumberSpinner>();

        var firstButton = cut.FindAll("button")[0];
        Assert.That(firstButton.InnerHtml, Does.Contain("remove"));
    }

    [Test]
    public void IncrementButton_IsLast_HasAddIcon()
    {
        var cut = Render<NumberSpinner>();

        var lastButton = cut.FindAll("button")[1];
        Assert.That(lastButton.InnerHtml, Does.Contain("add"));
    }

    // --- Label ---

    [Test]
    public void RendersLabel_WhenProvided()
    {
        var cut = Render<NumberSpinner>(parameters => parameters
            .Add(p => p.Label, "Počet"));

        var label = cut.Find("label");
        Assert.That(label.TextContent.Trim(), Does.Contain("Počet"));
    }

    [Test]
    public void NoLabel_WhenNotProvided()
    {
        var cut = Render<NumberSpinner>();

        Assert.Throws<Bunit.ElementNotFoundException>(() => cut.Find("label"));
    }

    [Test]
    public void RequiredAsterisk_ShownWhenRequired()
    {
        var cut = Render<NumberSpinner>(parameters => parameters
            .Add(p => p.Label, "Počet")
            .Add(p => p.Required, true));

        var asterisk = cut.Find("label span");
        Assert.That(asterisk.TextContent, Is.EqualTo("*"));
        Assert.That(asterisk.ClassList, Does.Contain("text-status-error-text"));
    }

    [Test]
    public void RequiredAsterisk_HiddenWhenNotRequired()
    {
        var cut = Render<NumberSpinner>(parameters => parameters
            .Add(p => p.Label, "Počet")
            .Add(p => p.Required, false));

        Assert.Throws<Bunit.ElementNotFoundException>(() => cut.Find("label span"));
    }

    [Test]
    public void LabelFor_MatchesInputId()
    {
        var cut = Render<NumberSpinner>(parameters => parameters
            .Add(p => p.Label, "Počet"));

        var label = cut.Find("label");
        var input = cut.Find("input");
        Assert.That(label.GetAttribute("for"), Is.EqualTo(input.Id));
    }

    // --- Default value ---

    [Test]
    public void DefaultValue_IsZero()
    {
        var cut = Render<NumberSpinner>();

        var input = cut.Find("input");
        Assert.That(input.GetAttribute("value"), Is.EqualTo("0"));
    }

    [Test]
    public void RendersProvidedValue()
    {
        var cut = Render<NumberSpinner>(parameters => parameters
            .Add(p => p.Value, 5));

        var input = cut.Find("input");
        Assert.That(input.GetAttribute("value"), Is.EqualTo("5"));
    }

    // --- Increment ---

    [Test]
    public void IncrementButton_IncreasesValueByStep()
    {
        int newValue = 0;
        var cut = Render<NumberSpinner>(parameters => parameters
            .Add(p => p.Value, 5)
            .Add(p => p.Step, 1)
            .Add(p => p.ValueChanged, (int v) => newValue = v));

        var incrementButton = cut.FindAll("button")[1];
        incrementButton.Click();

        Assert.That(newValue, Is.EqualTo(6));
    }

    [Test]
    public void IncrementButton_IncreasesValueByCustomStep()
    {
        int newValue = 0;
        var cut = Render<NumberSpinner>(parameters => parameters
            .Add(p => p.Value, 10)
            .Add(p => p.Step, 5)
            .Add(p => p.ValueChanged, (int v) => newValue = v));

        var incrementButton = cut.FindAll("button")[1];
        incrementButton.Click();

        Assert.That(newValue, Is.EqualTo(15));
    }

    // --- Decrement ---

    [Test]
    public void DecrementButton_DecreasesValueByStep()
    {
        int newValue = 0;
        var cut = Render<NumberSpinner>(parameters => parameters
            .Add(p => p.Value, 5)
            .Add(p => p.Step, 1)
            .Add(p => p.ValueChanged, (int v) => newValue = v));

        var decrementButton = cut.FindAll("button")[0];
        decrementButton.Click();

        Assert.That(newValue, Is.EqualTo(4));
    }

    [Test]
    public void DecrementButton_DecreasesValueByCustomStep()
    {
        int newValue = 0;
        var cut = Render<NumberSpinner>(parameters => parameters
            .Add(p => p.Value, 10)
            .Add(p => p.Step, 3)
            .Add(p => p.ValueChanged, (int v) => newValue = v));

        var decrementButton = cut.FindAll("button")[0];
        decrementButton.Click();

        Assert.That(newValue, Is.EqualTo(7));
    }

    // --- Step default ---

    [Test]
    public void DefaultStep_IsOne()
    {
        int newValue = 0;
        var cut = Render<NumberSpinner>(parameters => parameters
            .Add(p => p.Value, 0)
            .Add(p => p.ValueChanged, (int v) => newValue = v));

        var incrementButton = cut.FindAll("button")[1];
        incrementButton.Click();

        Assert.That(newValue, Is.EqualTo(1));
    }

    // --- Min limit ---

    [Test]
    public void DecrementButton_DisabledAtMin()
    {
        var cut = Render<NumberSpinner>(parameters => parameters
            .Add(p => p.Value, 0)
            .Add(p => p.Min, 0));

        var decrementButton = cut.FindAll("button")[0];
        Assert.That(decrementButton.HasAttribute("disabled"), Is.True);
    }

    [Test]
    public void DecrementButton_HasDisabledStyling_AtMin()
    {
        var cut = Render<NumberSpinner>(parameters => parameters
            .Add(p => p.Value, 0)
            .Add(p => p.Min, 0));

        var decrementButton = cut.FindAll("button")[0];
        Assert.That(decrementButton.ClassList, Does.Contain("opacity-50"));
        Assert.That(decrementButton.ClassList, Does.Contain("cursor-not-allowed"));
    }

    [Test]
    public void DecrementButton_NotDisabled_AboveMin()
    {
        var cut = Render<NumberSpinner>(parameters => parameters
            .Add(p => p.Value, 5)
            .Add(p => p.Min, 0));

        var decrementButton = cut.FindAll("button")[0];
        Assert.That(decrementButton.HasAttribute("disabled"), Is.False);
    }

    [Test]
    public void IncrementButton_NotDisabled_AtMin()
    {
        var cut = Render<NumberSpinner>(parameters => parameters
            .Add(p => p.Value, 0)
            .Add(p => p.Min, 0));

        var incrementButton = cut.FindAll("button")[1];
        Assert.That(incrementButton.HasAttribute("disabled"), Is.False);
    }

    [Test]
    public void Decrement_ClampsToMin()
    {
        int newValue = 0;
        var cut = Render<NumberSpinner>(parameters => parameters
            .Add(p => p.Value, 2)
            .Add(p => p.Min, 0)
            .Add(p => p.Step, 5)
            .Add(p => p.ValueChanged, (int v) => newValue = v));

        var decrementButton = cut.FindAll("button")[0];
        decrementButton.Click();

        Assert.That(newValue, Is.EqualTo(0));
    }

    // --- Max limit ---

    [Test]
    public void IncrementButton_DisabledAtMax()
    {
        var cut = Render<NumberSpinner>(parameters => parameters
            .Add(p => p.Value, 10)
            .Add(p => p.Max, 10));

        var incrementButton = cut.FindAll("button")[1];
        Assert.That(incrementButton.HasAttribute("disabled"), Is.True);
    }

    [Test]
    public void IncrementButton_HasDisabledStyling_AtMax()
    {
        var cut = Render<NumberSpinner>(parameters => parameters
            .Add(p => p.Value, 10)
            .Add(p => p.Max, 10));

        var incrementButton = cut.FindAll("button")[1];
        Assert.That(incrementButton.ClassList, Does.Contain("opacity-50"));
        Assert.That(incrementButton.ClassList, Does.Contain("cursor-not-allowed"));
    }

    [Test]
    public void IncrementButton_NotDisabled_BelowMax()
    {
        var cut = Render<NumberSpinner>(parameters => parameters
            .Add(p => p.Value, 5)
            .Add(p => p.Max, 10));

        var incrementButton = cut.FindAll("button")[1];
        Assert.That(incrementButton.HasAttribute("disabled"), Is.False);
    }

    [Test]
    public void DecrementButton_NotDisabled_AtMax()
    {
        var cut = Render<NumberSpinner>(parameters => parameters
            .Add(p => p.Value, 10)
            .Add(p => p.Max, 10));

        var decrementButton = cut.FindAll("button")[0];
        Assert.That(decrementButton.HasAttribute("disabled"), Is.False);
    }

    [Test]
    public void Increment_ClampsToMax()
    {
        int newValue = 0;
        var cut = Render<NumberSpinner>(parameters => parameters
            .Add(p => p.Value, 8)
            .Add(p => p.Max, 10)
            .Add(p => p.Step, 5)
            .Add(p => p.ValueChanged, (int v) => newValue = v));

        var incrementButton = cut.FindAll("button")[1];
        incrementButton.Click();

        Assert.That(newValue, Is.EqualTo(10));
    }

    // --- Manual input ---

    [Test]
    public void ManualInput_UpdatesValue()
    {
        int newValue = 0;
        var cut = Render<NumberSpinner>(parameters => parameters
            .Add(p => p.Value, 5)
            .Add(p => p.ValueChanged, (int v) => newValue = v));

        var input = cut.Find("input");
        input.Change("7");

        Assert.That(newValue, Is.EqualTo(7));
    }

    [Test]
    public void ManualInput_ClampsToMin()
    {
        int newValue = 0;
        var cut = Render<NumberSpinner>(parameters => parameters
            .Add(p => p.Value, 5)
            .Add(p => p.Min, 0)
            .Add(p => p.ValueChanged, (int v) => newValue = v));

        var input = cut.Find("input");
        input.Change("-5");

        Assert.That(newValue, Is.EqualTo(0));
    }

    [Test]
    public void ManualInput_ClampsToMax()
    {
        int newValue = 0;
        var cut = Render<NumberSpinner>(parameters => parameters
            .Add(p => p.Value, 5)
            .Add(p => p.Max, 10)
            .Add(p => p.ValueChanged, (int v) => newValue = v));

        var input = cut.Find("input");
        input.Change("100");

        Assert.That(newValue, Is.EqualTo(10));
    }

    [Test]
    public void ManualInput_InvalidText_DoesNotUpdate()
    {
        int callCount = 0;
        var cut = Render<NumberSpinner>(parameters => parameters
            .Add(p => p.Value, 5)
            .Add(p => p.ValueChanged, (int v) => callCount++));

        var input = cut.Find("input");
        input.Change("abc");

        Assert.That(callCount, Is.EqualTo(0));
    }

    // --- Input attributes ---

    [Test]
    public void Input_HasMinAttribute_WhenSet()
    {
        var cut = Render<NumberSpinner>(parameters => parameters
            .Add(p => p.Min, 0));

        var input = cut.Find("input");
        Assert.That(input.GetAttribute("min"), Is.EqualTo("0"));
    }

    [Test]
    public void Input_HasMaxAttribute_WhenSet()
    {
        var cut = Render<NumberSpinner>(parameters => parameters
            .Add(p => p.Max, 100));

        var input = cut.Find("input");
        Assert.That(input.GetAttribute("max"), Is.EqualTo("100"));
    }

    [Test]
    public void Input_HasStepAttribute()
    {
        var cut = Render<NumberSpinner>(parameters => parameters
            .Add(p => p.Step, 5));

        var input = cut.Find("input");
        Assert.That(input.GetAttribute("step"), Is.EqualTo("5"));
    }

    // --- Error message ---

    [Test]
    public void ErrorMessage_RenderedWhenProvided()
    {
        var cut = Render<NumberSpinner>(parameters => parameters
            .Add(p => p.ErrorMessage, "Chybná hodnota"));

        var errorP = cut.Find("p");
        Assert.That(errorP.TextContent, Is.EqualTo("Chybná hodnota"));
        Assert.That(errorP.ClassList, Does.Contain("text-xs"));
        Assert.That(errorP.ClassList, Does.Contain("text-status-error-text"));
        Assert.That(errorP.ClassList, Does.Contain("font-medium"));
    }

    [Test]
    public void ErrorMessage_NotRenderedWhenEmpty()
    {
        var cut = Render<NumberSpinner>();

        Assert.Throws<Bunit.ElementNotFoundException>(() => cut.Find("p"));
    }

    [Test]
    public void ErrorMessage_InputBorderRed()
    {
        var cut = Render<NumberSpinner>(parameters => parameters
            .Add(p => p.ErrorMessage, "Chyba"));

        var input = cut.Find("input");
        Assert.That(input.ClassList, Does.Contain("border-status-error-text"));
    }

    [Test]
    public void NoError_InputBorderNormal()
    {
        var cut = Render<NumberSpinner>();

        var input = cut.Find("input");
        Assert.That(input.ClassList, Does.Contain("border-border-input"));
    }

    // --- Aria ---

    [Test]
    public void AriaInvalid_SetWhenError()
    {
        var cut = Render<NumberSpinner>(parameters => parameters
            .Add(p => p.ErrorMessage, "Chyba"));

        var input = cut.Find("input");
        Assert.That(input.GetAttribute("aria-invalid"), Is.EqualTo("true"));
    }

    [Test]
    public void AriaInvalid_NotSetWithoutError()
    {
        var cut = Render<NumberSpinner>();

        var input = cut.Find("input");
        Assert.That(input.GetAttribute("aria-invalid"), Is.Null);
    }

    [Test]
    public void AriaDescribedBy_LinkedToError()
    {
        var cut = Render<NumberSpinner>(parameters => parameters
            .Add(p => p.ErrorMessage, "Chyba"));

        var input = cut.Find("input");
        var errorP = cut.Find("p");
        Assert.That(input.GetAttribute("aria-describedby"), Is.EqualTo(errorP.Id));
    }

    [Test]
    public void AriaDescribedBy_NotSetWithoutError()
    {
        var cut = Render<NumberSpinner>();

        var input = cut.Find("input");
        Assert.That(input.GetAttribute("aria-describedby"), Is.Null);
    }

    // --- Button aria-labels ---

    [Test]
    public void DecrementButton_HasAriaLabel()
    {
        var cut = Render<NumberSpinner>();

        var decrementButton = cut.FindAll("button")[0];
        Assert.That(decrementButton.GetAttribute("aria-label"), Is.EqualTo("Snížit hodnotu"));
    }

    [Test]
    public void IncrementButton_HasAriaLabel()
    {
        var cut = Render<NumberSpinner>();

        var incrementButton = cut.FindAll("button")[1];
        Assert.That(incrementButton.GetAttribute("aria-label"), Is.EqualTo("Zvýšit hodnotu"));
    }

    // --- Button type ---

    [Test]
    public void Buttons_HaveTypeButton()
    {
        var cut = Render<NumberSpinner>();

        var buttons = cut.FindAll("button");
        Assert.That(buttons[0].GetAttribute("type"), Is.EqualTo("button"));
        Assert.That(buttons[1].GetAttribute("type"), Is.EqualTo("button"));
    }

    // --- Button styling ---

    // --- Input styling ---

    [Test]
    public void Input_HidesNativeSpinButtons()
    {
        var cut = Render<NumberSpinner>();

        var input = cut.Find("input");
        Assert.That(input.ClassList, Does.Contain("[appearance:textfield]"));
    }

    // --- Wrapper spacing ---

    // --- Min/Max not set ---

    [Test]
    public void NoMin_DecrementNeverDisabled()
    {
        var cut = Render<NumberSpinner>(parameters => parameters
            .Add(p => p.Value, -100));

        var decrementButton = cut.FindAll("button")[0];
        Assert.That(decrementButton.HasAttribute("disabled"), Is.False);
    }

    [Test]
    public void NoMax_IncrementNeverDisabled()
    {
        var cut = Render<NumberSpinner>(parameters => parameters
            .Add(p => p.Value, 100));

        var incrementButton = cut.FindAll("button")[1];
        Assert.That(incrementButton.HasAttribute("disabled"), Is.False);
    }

    // --- Combined test ---

    [Test]
    public void AllParametersCombined()
    {
        int newValue = 0;
        var cut = Render<NumberSpinner>(parameters => parameters
            .Add(p => p.Label, "Kapacita")
            .Add(p => p.Value, 5)
            .Add(p => p.Min, 1)
            .Add(p => p.Max, 20)
            .Add(p => p.Step, 2)
            .Add(p => p.Required, true)
            .Add(p => p.ErrorMessage, "Mimo rozsah")
            .Add(p => p.ValueChanged, (int v) => newValue = v));

        // Label with asterisk
        var label = cut.Find("label");
        Assert.That(label.TextContent, Does.Contain("Kapacita"));
        Assert.That(label.TextContent, Does.Contain("*"));

        // Value shown
        var input = cut.Find("input");
        Assert.That(input.GetAttribute("value"), Is.EqualTo("5"));

        // Error shown
        var error = cut.Find("p");
        Assert.That(error.TextContent, Is.EqualTo("Mimo rozsah"));

        // Buttons present
        var buttons = cut.FindAll("button");
        Assert.That(buttons, Has.Count.EqualTo(2));
    }
}
