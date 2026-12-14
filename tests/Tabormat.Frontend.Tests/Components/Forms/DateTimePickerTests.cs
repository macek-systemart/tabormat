using Bunit;
using NUnit.Framework;
using Tabormat.Frontend.Components.Forms;

namespace Tabormat.Frontend.Tests.Components.Forms;

/// <summary>B-014: a point in time picked as Prague wall-clock time; UTC in and out.</summary>
[TestFixture]
public class DateTimePickerTests : BunitContext
{
    // 1. 3. 2027 07:00 UTC is 08:00 in Prague (CET), 1. 7. 2027 06:00 UTC is 08:00 (CEST).
    private static readonly DateTime WinterUtc = new(2027, 3, 1, 7, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime SummerUtc = new(2027, 7, 1, 6, 0, 0, DateTimeKind.Utc);

    [Test]
    public void RendersADateTimeInputLabelledByItsLabel()
    {
        var cut = Render<DateTimePicker>(p => p.Add(x => x.Label, "Otevřít registraci od"));

        var input = cut.Find("input");
        Assert.Multiple(() =>
        {
            Assert.That(input.GetAttribute("type"), Is.EqualTo("datetime-local"));
            Assert.That(cut.Find("label").GetAttribute("for"), Is.EqualTo(input.Id));
            Assert.That(cut.Find("label").TextContent.Trim(), Is.EqualTo("Otevřít registraci od"));
        });
    }

    // The browser's time zone does not matter: the field shows Prague time, in winter and in summer.
    [TestCase(true, "2027-03-01T08:00")]
    [TestCase(false, "2027-07-01T08:00")]
    public void ShowsTheValueInPragueTime(bool winter, string expected)
    {
        var cut = Render<DateTimePicker>(p => p.Add(x => x.Value, winter ? WinterUtc : SummerUtc));

        Assert.That(cut.Find("input").GetAttribute("value"), Is.EqualTo(expected));
    }

    [TestCase("2027-03-01T08:00", true)]
    [TestCase("2027-07-01T08:00", false)]
    public void APickedPragueTime_IsHandedOnAsUtc(string picked, bool winter)
    {
        DateTime? changed = null;
        var cut = Render<DateTimePicker>(p => p.Add(x => x.ValueChanged, (DateTime? v) => changed = v));

        cut.Find("input").Change(picked);

        Assert.That(changed, Is.EqualTo(winter ? WinterUtc : SummerUtc));
        Assert.That(changed!.Value.Kind, Is.EqualTo(DateTimeKind.Utc));
    }

    // The hour skipped when summer time starts (28. 3. 2027 02:00–03:00) does not exist: it is the same time an hour
    // later on the clock after the change, never an error.
    [Test]
    public void ATimeInTheSkippedHour_IsTheTimeAfterTheChange()
    {
        DateTime? changed = null;
        var cut = Render<DateTimePicker>(p => p.Add(x => x.ValueChanged, (DateTime? v) => changed = v));

        cut.Find("input").Change("2027-03-28T02:30");

        Assert.That(changed, Is.EqualTo(new DateTime(2027, 3, 28, 1, 30, 0, DateTimeKind.Utc)));
    }

    [Test]
    public void AnEmptiedField_IsNoValue()
    {
        DateTime? changed = WinterUtc;
        var cut = Render<DateTimePicker>(p => p.Add(x => x.Value, WinterUtc).Add(x => x.ValueChanged, (DateTime? v) => changed = v));

        cut.Find("input").Change("");

        Assert.That(changed, Is.Null);
    }

    // "Vymazat" removes the time (the native input cannot always be emptied with the keyboard); it is there only with a value.
    [Test]
    public void Clear_RemovesTheValue()
    {
        DateTime? changed = WinterUtc;
        var cut = Render<DateTimePicker>(p => p
            .Add(x => x.Label, "Otevřít registraci do")
            .Add(x => x.Value, WinterUtc)
            .Add(x => x.ValueChanged, (DateTime? v) => changed = v));

        var clear = cut.Find("[data-datetime-clear]");
        Assert.That(clear.GetAttribute("aria-label"), Is.EqualTo("Vymazat: Otevřít registraci do"));
        clear.Click();

        Assert.That(changed, Is.Null);
    }

    [Test]
    public void WithoutAValue_ThereIsNothingToClear()
    {
        var cut = Render<DateTimePicker>(p => p.Add(x => x.Label, "Otevřít registraci od"));

        Assert.That(cut.FindAll("[data-datetime-clear]"), Is.Empty);
    }

    [Test]
    public void AnError_IsAnnouncedWithTheInput()
    {
        var cut = Render<DateTimePicker>(p => p
            .Add(x => x.HelperText, "Nejpozději v poslední den akce.")
            .Add(x => x.ErrorMessage, "Otevření registrace nesmí být v minulosti."));

        var input = cut.Find("input");
        var error = cut.Find($"#{input.GetAttribute("aria-describedby")}");
        Assert.Multiple(() =>
        {
            Assert.That(input.GetAttribute("aria-invalid"), Is.EqualTo("true"));
            Assert.That(error.TextContent.Trim(), Is.EqualTo("Otevření registrace nesmí být v minulosti."));
            Assert.That(cut.Markup, Does.Not.Contain("Nejpozději v poslední den akce."), "the error replaces the hint");
        });
    }
}
