using Bunit;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared.Branding;

namespace Tabormat.Frontend.Tests.Services;

// The colours of the brand on the page through wwwroot/js/tabormat.js: the preview is the stylesheet of BrandPalette for the colour being chosen (the default
// green for a blank one, nothing for a colour that is not one yet), and the saved brand is read again before the stylesheet is loaded again and the preview goes.
[TestFixture]
public class BrandStylesTests
{
    private BunitContext _ctx = null!;
    private FakeInstanceApiClient _api = null!;
    private InstanceInfo _instance = null!;

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _api = new FakeInstanceApiClient();
        _instance = new InstanceInfo(_api);
    }

    [TearDown]
    public void TearDown() => _ctx.Dispose();

    private BrandStyles Sut() => new(_ctx.JSInterop.JSRuntime, _instance);

    [TestCase("#1D4ED8")]
    [TestCase(" #1d4ed8 ")]
    public async Task AColour_IsPreviewedWithItsPalette(string colour)
    {
        var preview = _ctx.JSInterop.SetupVoid("Tabormat.previewBrand", _ => true);
        preview.SetVoidResult();

        await Sut().PreviewAsync(colour);

        Assert.That(preview.Invocations.Single().Arguments.Single(), Is.EqualTo(BrandPalette.From("#1D4ED8").ToCss()));
    }

    // A blank colour is no brand colour: the preview shows the default green over a saved colour of the server.
    [TestCase(null)]
    [TestCase("")]
    [TestCase("  ")]
    public async Task ABlankColour_PreviewsTheDefaultGreen(string? colour)
    {
        var preview = _ctx.JSInterop.SetupVoid("Tabormat.previewBrand", _ => true);
        preview.SetVoidResult();

        await Sut().PreviewAsync(colour);

        Assert.That(preview.Invocations.Single().Arguments.Single(), Is.EqualTo(BrandPalette.Neutral.ToCss()));
    }

    // A colour being typed (#1A7) changes nothing: the last preview stays.
    [TestCase("#1A7")]
    [TestCase("modrá")]
    public async Task AColourThatIsNotOneYet_ChangesNothing(string colour)
    {
        _ctx.JSInterop.Mode = JSRuntimeMode.Strict;

        await Sut().PreviewAsync(colour);

        Assert.That(_ctx.JSInterop.Invocations, Is.Empty);
    }

    [Test]
    public async Task ClearPreview_RemovesThePreview()
    {
        var clear = _ctx.JSInterop.SetupVoid("Tabormat.clearBrandPreview");
        clear.SetVoidResult();

        await Sut().ClearPreviewAsync();

        Assert.That(clear.Invocations, Has.Count.EqualTo(1));
    }

    // The demo: the stylesheet of the instance is the one of the sample organization for everybody, so the signed-in account gets its own colours over it, the
    // default green included, and a saved profile shows them anew.
    [TestCase("#1D4ED8")]
    [TestCase(null)]
    public async Task TheBrandOfTheAccount_IsShownOverTheInstance_AndFollowsASavedProfile(string? colour)
    {
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        var styles = Sut();
        _api.Answer = FakeInstanceApiClient.Instance("Skauti") with { BrandColor = colour };
        await styles.ShowAccountBrandAsync(signedIn: true);
        _api.Answer = _api.Answer with { BrandColor = "#B91C1C" };
        await styles.ApplySavedAsync();

        var shown = _ctx.JSInterop.Invocations.Where(i => i.Identifier == "Tabormat.showAccountBrand").Select(i => i.Arguments.Single());
        Assert.That(shown, Is.EqualTo(new[] { (colour is null ? BrandPalette.Neutral : BrandPalette.From(colour)).ToCss(), BrandPalette.From("#B91C1C").ToCss() }));
        Assert.That(_instance.Current!.BrandColor, Is.EqualTo("#B91C1C"));
    }

    [Test]
    public async Task AfterTheLogout_TheBrandOfTheInstanceIsBack()
    {
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        var styles = Sut();
        await styles.ShowAccountBrandAsync(signedIn: true);
        _api.Answer = FakeInstanceApiClient.Instance("Táborníci");

        await styles.ShowAccountBrandAsync(signedIn: false);

        Assert.That(_ctx.JSInterop.Invocations.Last().Identifier, Is.EqualTo("Tabormat.clearAccountBrand"));
        Assert.That(_instance.Current!.OrganizationName, Is.EqualTo("Táborníci"));
    }

    // The facts first (the name and the logo of the layouts), then the stylesheet of the brand, and the preview only once the saved colours are there.
    [Test]
    public async Task ApplySaved_ReadsTheBrandAgain_ReloadsTheStylesheet_ThenDropsThePreview()
    {
        _ctx.JSInterop.SetupVoid("Tabormat.reloadStylesheet", "brand-css").SetVoidResult();
        _ctx.JSInterop.SetupVoid("Tabormat.clearBrandPreview").SetVoidResult();

        await Sut().ApplySavedAsync();

        Assert.Multiple(() =>
        {
            Assert.That(_api.Reads, Is.EqualTo(1));
            Assert.That(_ctx.JSInterop.Invocations.Select(i => i.Identifier), Is.EqualTo(new[] { "Tabormat.reloadStylesheet", "Tabormat.clearBrandPreview" }));
            Assert.That(BrandStyles.StylesheetId, Is.EqualTo("brand-css"), "the id of the <link> in index.html");
        });
    }
}
