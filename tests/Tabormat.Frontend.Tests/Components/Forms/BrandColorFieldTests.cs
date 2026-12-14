using Bunit;
using Tabormat.Frontend.Components.Forms;

namespace Tabormat.Frontend.Tests.Components.Forms;

/// <summary>
/// The brand colour of the organization in the setup and the profile: the text of the colour and the native picker that fills it upper-case; a very light
/// colour gets a warning that does not stop the save.
/// </summary>
[TestFixture]
public class BrandColorFieldTests
{
    private BunitContext _ctx = null!;
    private List<string?> _changes = null!;

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _changes = [];
    }

    [TearDown]
    public void TearDown() => _ctx.Dispose();

    private IRenderedComponent<BrandColorField> Render(string? value, string? error = null) =>
        _ctx.Render<BrandColorField>(p => p
            .Add(x => x.Value, value)
            .Add(x => x.ErrorMessage, error)
            .Add(x => x.ValueChanged, (string? v) => _changes.Add(v)));

    private static AngleSharp.Dom.IElement Input(IRenderedComponent<BrandColorField> cut) =>
        cut.Find($"#{cut.Find("label").GetAttribute("for")}");

    [Test]
    public void TheField_IsNamedBarvaOrganizace_AndTheSwatchHasItsOwnName()
    {
        var cut = Render("#1D4ED8");

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("label").TextContent.Trim(), Does.StartWith("Barva organizace"));
            Assert.That(Input(cut).GetAttribute("value"), Is.EqualTo("#1D4ED8"));
            Assert.That(cut.Find("input[data-brand-color-picker]").GetAttribute("aria-label"), Is.EqualTo("Vybrat barvu ze vzorníku"));
            Assert.That(cut.Find("input[data-brand-color-picker]").GetAttribute("value"), Is.EqualTo("#1d4ed8"));
        });
    }

    [Test]
    public void ATypedColour_IsReported_AsTyped()
    {
        var cut = Render(null);

        Input(cut).Input(" #1a7f4b");

        Assert.That(_changes, Is.EqualTo(new[] { " #1a7f4b" }));
    }

    [Test]
    public void ThePickedColour_IsReported_UpperCase()
    {
        var cut = Render(null);

        cut.Find("input[data-brand-color-picker]").Change("#336699");

        Assert.That(_changes, Is.EqualTo(new[] { "#336699".ToUpperInvariant() }));
    }

    [Test]
    public void AColourThatIsNotOneYet_ShowsTheBlackOfThePicker() =>
        Assert.That(Render("#1A7").Find("input[data-brand-color-picker]").GetAttribute("value"), Is.EqualTo("#000000"));

    [Test]
    public void TheMessageOfTheForm_IsShownAtTheField()
    {
        var cut = Render("modrá", error: "Barva musí mít tvar #RRGGBB, například #1A7F4B.");

        Assert.Multiple(() =>
        {
            Assert.That(cut.Markup, Does.Contain("Barva musí mít tvar #RRGGBB"));
            Assert.That(Input(cut).GetAttribute("aria-invalid"), Is.EqualTo("true"));
        });
    }

    // A very light colour (under 1.5:1 on white) is allowed, with a warning in a live region that is there before its text.
    [TestCase("#FFFFFF", true)]
    [TestCase("#FDE047", true)]
    [TestCase("#1D4ED8", false)]
    [TestCase("#13EC5B", false)]
    [TestCase("", false)]
    [TestCase("#FFF", false)]
    public void AVeryLightColour_GetsAWarning(string value, bool warned)
    {
        var cut = Render(value);

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-brand-color-light]"), Has.Count.EqualTo(warned ? 1 : 0));
            Assert.That(cut.Find("[data-brand-color-field] [role='status']"), Is.Not.Null);
        });
    }
}
