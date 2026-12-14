using Bunit;
using NUnit.Framework;
using Tabormat.Frontend.Components.Forms;

namespace Tabormat.Frontend.Tests.Components.Forms;

[TestFixture]
public class DatePickerTests : BunitContext
{
    // --- Structure ---

    [Test]
    public void RendersDateInput()
    {
        var cut = Render<DatePicker>();

        var input = cut.Find("input");
        Assert.That(input.GetAttribute("type"), Is.EqualTo("date"));
    }

    // Regression: a decorative Material calendar icon sat in front of the native date input's own calendar button,
    // so every date field showed two calendars. The native button is the only one (it opens the picker).
    [Test]
    public void HasNoDecorativeCalendarIcon_TheNativePickerButtonIsTheOnlyOne()
    {
        var cut = Render<DatePicker>(p => p.Add(x => x.Label, "Datum narození"));

        // A Material calendar icon on the left plus the browser's own picker button on the right showed two
        // calendars in one field.
        Assert.That(cut.FindAll("span.material-symbols-outlined"), Is.Empty);
    }

    // --- Label ---

    [Test]
    public void RendersLabel_WhenProvided()
    {
        var cut = Render<DatePicker>(parameters => parameters
            .Add(p => p.Label, "Datum narození"));

        var label = cut.Find("label");
        Assert.That(label.TextContent.Trim(), Does.Contain("Datum narození"));
    }

    [Test]
    public void NoLabel_WhenNotProvided()
    {
        var cut = Render<DatePicker>();

        Assert.Throws<Bunit.ElementNotFoundException>(() => cut.Find("label"));
    }

    [Test]
    public void RequiredAsterisk_ShownWhenRequired()
    {
        var cut = Render<DatePicker>(parameters => parameters
            .Add(p => p.Label, "Datum")
            .Add(p => p.Required, true));

        var asterisk = cut.Find("label span");
        Assert.That(asterisk.TextContent, Is.EqualTo("*"));
        Assert.That(asterisk.ClassList, Does.Contain("text-status-error-text"));
    }

    [Test]
    public void RequiredAsterisk_HiddenWhenNotRequired()
    {
        var cut = Render<DatePicker>(parameters => parameters
            .Add(p => p.Label, "Datum")
            .Add(p => p.Required, false));

        Assert.Throws<Bunit.ElementNotFoundException>(() => cut.Find("label span"));
    }

    [Test]
    public void LabelFor_MatchesInputId()
    {
        var cut = Render<DatePicker>(parameters => parameters
            .Add(p => p.Label, "Datum"));

        var label = cut.Find("label");
        var input = cut.Find("input");
        Assert.That(label.GetAttribute("for"), Is.EqualTo(input.Id));
    }

    // --- Value binding ---

    [Test]
    public void DefaultValue_IsEmpty()
    {
        var cut = Render<DatePicker>();

        var input = cut.Find("input");
        Assert.That(input.GetAttribute("value"), Is.Null.Or.Empty);
    }

    [Test]
    public void RendersProvidedValue_InIsoFormat()
    {
        var date = new DateOnly(2025, 3, 15);
        var cut = Render<DatePicker>(parameters => parameters
            .Add(p => p.Value, date));

        var input = cut.Find("input");
        Assert.That(input.GetAttribute("value"), Is.EqualTo("2025-03-15"));
    }

    [Test]
    public void TwoWayBinding_UpdatesValue()
    {
        DateOnly? newValue = null;
        var cut = Render<DatePicker>(parameters => parameters
            .Add(p => p.ValueChanged, (DateOnly? v) => newValue = v));

        var input = cut.Find("input");
        input.Change("2025-06-20");

        Assert.That(newValue, Is.EqualTo(new DateOnly(2025, 6, 20)));
    }

    [Test]
    public void TwoWayBinding_ClearsValue_WhenEmpty()
    {
        DateOnly? newValue = new DateOnly(2025, 1, 1);
        var cut = Render<DatePicker>(parameters => parameters
            .Add(p => p.Value, new DateOnly(2025, 1, 1))
            .Add(p => p.ValueChanged, (DateOnly? v) => newValue = v));

        var input = cut.Find("input");
        input.Change("");

        Assert.That(newValue, Is.Null);
    }

    // --- Min/Max constraints ---

    [Test]
    public void MinAttribute_SetWhenMinProvided()
    {
        var min = new DateOnly(2025, 1, 1);
        var cut = Render<DatePicker>(parameters => parameters
            .Add(p => p.Min, min));

        var input = cut.Find("input");
        Assert.That(input.GetAttribute("min"), Is.EqualTo("2025-01-01"));
    }

    [Test]
    public void MaxAttribute_SetWhenMaxProvided()
    {
        var max = new DateOnly(2025, 12, 31);
        var cut = Render<DatePicker>(parameters => parameters
            .Add(p => p.Max, max));

        var input = cut.Find("input");
        Assert.That(input.GetAttribute("max"), Is.EqualTo("2025-12-31"));
    }

    [Test]
    public void MinAttribute_NotSet_WhenMinNull()
    {
        var cut = Render<DatePicker>();

        var input = cut.Find("input");
        Assert.That(input.GetAttribute("min"), Is.Null.Or.Empty);
    }

    [Test]
    public void MaxAttribute_NotSet_WhenMaxNull()
    {
        var cut = Render<DatePicker>();

        var input = cut.Find("input");
        Assert.That(input.GetAttribute("max"), Is.Null.Or.Empty);
    }

    // Min/Max only limit the native calendar. A typed date outside the range is passed on as typed – the page that owns
    // the field reports it in words (CampCreate: "Datum zahájení musí být v budoucnosti"). Clamping it here replaced
    // the date with Min or Max without a word and, while the year was typed, destroyed the input (O4).
    [Test]
    public void Value_BelowMin_IsPassedOnAsTyped_NotClamped()
    {
        DateOnly? newValue = null;
        var cut = Render<DatePicker>(parameters => parameters
            .Add(p => p.Min, new DateOnly(2025, 3, 1))
            .Add(p => p.ValueChanged, (DateOnly? v) => newValue = v));

        cut.Find("input").Change("2025-01-15");

        Assert.That(newValue, Is.EqualTo(new DateOnly(2025, 1, 15)));
        Assert.That(cut.Find("input").GetAttribute("value"), Is.EqualTo("2025-01-15"));
    }

    [Test]
    public void Value_AboveMax_IsPassedOnAsTyped_NotClamped()
    {
        DateOnly? newValue = null;
        var cut = Render<DatePicker>(parameters => parameters
            .Add(p => p.Max, new DateOnly(2025, 6, 30))
            .Add(p => p.ValueChanged, (DateOnly? v) => newValue = v));

        cut.Find("input").Change("2025-12-25");

        Assert.That(newValue, Is.EqualTo(new DateOnly(2025, 12, 25)));
        Assert.That(cut.Find("input").GetAttribute("value"), Is.EqualTo("2025-12-25"));
    }

    // O4: Chrome fires "change" after every digit typed into the year: 0002-07-15, 0020-07-15, 0202-07-15, 2027-07-15.
    // Each intermediate value is below Min; clamping it to Min wrote Min over the input and the typed date was lost.
    [Test]
    public void TypingTheYearDigitByDigit_IntoAFieldWithMin_KeepsWhatIsTyped()
    {
        var passedOn = new List<DateOnly?>();
        var shown = new List<string?>();
        var cut = Render<DatePicker>(parameters => parameters
            .Add(p => p.Min, new DateOnly(2026, 11, 25))
            .Add(p => p.ValueChanged, (DateOnly? v) => passedOn.Add(v)));

        foreach (var typed in new[] { "0002-07-15", "0020-07-15", "0202-07-15", "2027-07-15" })
        {
            cut.Find("input").Change(typed);
            shown.Add(cut.Find("input").GetAttribute("value"));
        }

        Assert.Multiple(() =>
        {
            Assert.That(shown, Is.EqualTo(new[] { "0002-07-15", "0020-07-15", "0202-07-15", "2027-07-15" }),
                "the input keeps showing what was typed");
            Assert.That(passedOn.Last(), Is.EqualTo(new DateOnly(2027, 7, 15)));
            Assert.That(cut.Find("input").GetAttribute("min"), Is.EqualTo("2026-11-25"), "the calendar still offers only dates from Min");
        });
    }

    [Test]
    public void Value_NotClamped_WhenWithinRange()
    {
        DateOnly? newValue = null;
        var min = new DateOnly(2025, 1, 1);
        var max = new DateOnly(2025, 12, 31);
        var cut = Render<DatePicker>(parameters => parameters
            .Add(p => p.Min, min)
            .Add(p => p.Max, max)
            .Add(p => p.ValueChanged, (DateOnly? v) => newValue = v));

        var input = cut.Find("input");
        input.Change("2025-06-15");

        Assert.That(newValue, Is.EqualTo(new DateOnly(2025, 6, 15)));
    }

    // --- Input styling ---

    // --- Error state ---

    [Test]
    public void ErrorMessage_RenderedWhenProvided()
    {
        var cut = Render<DatePicker>(parameters => parameters
            .Add(p => p.ErrorMessage, "Neplatné datum"));

        var errorP = cut.Find("p");
        Assert.That(errorP.TextContent, Is.EqualTo("Neplatné datum"));
    }

    [Test]
    public void ErrorMessage_NotRenderedWhenEmpty()
    {
        var cut = Render<DatePicker>();

        Assert.Throws<Bunit.ElementNotFoundException>(() => cut.Find("p"));
    }

    [Test]
    public void ErrorMessage_InputBorderRed()
    {
        var cut = Render<DatePicker>(parameters => parameters
            .Add(p => p.ErrorMessage, "Chyba"));

        var input = cut.Find("input");
        Assert.That(input.ClassList, Does.Contain("border-status-error-text"));
    }

    [Test]
    public void NoError_InputBorderNormal()
    {
        var cut = Render<DatePicker>();

        var input = cut.Find("input");
        Assert.That(input.ClassList, Does.Contain("border-border-input"));
    }

    // --- Aria ---

    [Test]
    public void AriaInvalid_SetWhenError()
    {
        var cut = Render<DatePicker>(parameters => parameters
            .Add(p => p.ErrorMessage, "Chyba"));

        var input = cut.Find("input");
        Assert.That(input.GetAttribute("aria-invalid"), Is.EqualTo("true"));
    }

    [Test]
    public void AriaInvalid_NotSetWithoutError()
    {
        var cut = Render<DatePicker>();

        var input = cut.Find("input");
        Assert.That(input.GetAttribute("aria-invalid"), Is.Null);
    }

    [Test]
    public void AriaDescribedBy_LinkedToError()
    {
        var cut = Render<DatePicker>(parameters => parameters
            .Add(p => p.ErrorMessage, "Chyba"));

        var input = cut.Find("input");
        var errorP = cut.Find("p");
        Assert.That(input.GetAttribute("aria-describedby"), Is.EqualTo(errorP.Id));
    }

    [Test]
    public void AriaDescribedBy_NotSetWithoutError()
    {
        var cut = Render<DatePicker>();

        var input = cut.Find("input");
        Assert.That(input.GetAttribute("aria-describedby"), Is.Null);
    }

    // --- Wrapper ---

    // --- Combined test ---

    [Test]
    public void AllParametersCombined()
    {
        DateOnly? newValue = null;
        var date = new DateOnly(2025, 5, 10);
        var min = new DateOnly(2025, 1, 1);
        var max = new DateOnly(2025, 12, 31);
        var cut = Render<DatePicker>(parameters => parameters
            .Add(p => p.Label, "Datum začátku")
            .Add(p => p.Value, date)
            .Add(p => p.Min, min)
            .Add(p => p.Max, max)
            .Add(p => p.Required, true)
            .Add(p => p.ErrorMessage, "Neplatné datum")
            .Add(p => p.ValueChanged, (DateOnly? v) => newValue = v));

        // Label with asterisk
        var label = cut.Find("label");
        Assert.That(label.TextContent, Does.Contain("Datum začátku"));
        Assert.That(label.TextContent, Does.Contain("*"));

        // Value shown in ISO format
        var input = cut.Find("input");
        Assert.That(input.GetAttribute("value"), Is.EqualTo("2025-05-10"));

        // Min/Max set
        Assert.That(input.GetAttribute("min"), Is.EqualTo("2025-01-01"));
        Assert.That(input.GetAttribute("max"), Is.EqualTo("2025-12-31"));

        // Error shown
        var error = cut.Find("p");
        Assert.That(error.TextContent, Is.EqualTo("Neplatné datum"));

        // Only the native picker button, no decorative icon
        Assert.That(cut.FindAll("span.material-symbols-outlined"), Is.Empty);
    }
}
