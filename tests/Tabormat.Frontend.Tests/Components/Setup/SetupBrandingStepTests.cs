using AngleSharp.Dom;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Components.Setup;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared;

namespace Tabormat.Frontend.Tests.Components.Setup;

/// <summary>
/// The optional last step: the logo goes through the logo upload of the organizer, the color through the profile (which is saved as a whole, so the profile
/// is read first and goes back as it is); nothing chosen saves nothing; a refusal stays at the step. The organization is the brand of the instance from the
/// completion of the setup on, so the end of the step (saved or skipped) shows its brand on the page.
/// </summary>
[TestFixture]
public class SetupBrandingStepTests
{
    private BunitContext _ctx = null!;
    private FakeSetupApiClient _api = null!;
    private FakeFileUploadService _uploads = null!;
    private FakeBrandStyles _brand = null!;
    private int _finished;

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        _api = new FakeSetupApiClient();
        _uploads = new FakeFileUploadService();
        _brand = new FakeBrandStyles();
        _finished = 0;
        _ctx.Services.AddSingleton<ITabormatApiClient>(_api);
        _ctx.Services.AddSingleton<IFileUploadService>(_uploads);
        _ctx.Services.AddSingleton<IBrandStyles>(_brand);
    }

    [TearDown]
    public void TearDown() => _ctx.Dispose();

    private IRenderedComponent<SetupBrandingStep> Render() =>
        _ctx.Render<SetupBrandingStep>(p => p
            .Add(x => x.OrganizerId, FakeSetupApiClient.OrganizerId)
            .Add(x => x.OnFinish, EventCallback.Factory.Create(this, () => _finished++)));

    private static IElement ColorField(IRenderedComponent<SetupBrandingStep> cut)
    {
        var label = cut.FindAll("label").Single(l => l.TextContent.Trim().StartsWith("Barva organizace", StringComparison.Ordinal));
        return cut.Find($"#{label.GetAttribute("for")}");
    }

    private static void Save(IRenderedComponent<SetupBrandingStep> cut) => cut.Find("form[data-setup-form='branding']").Submit();

    [Test]
    public void NothingChosen_SavesNothing_AndFinishes()
    {
        var cut = Render();

        Save(cut);

        Assert.Multiple(() =>
        {
            Assert.That(_finished, Is.EqualTo(1));
            Assert.That(_api.ProfileReads, Is.Zero);
            Assert.That(_api.ProfileUpdates, Is.Empty);
            Assert.That(_uploads.UploadLogoCount, Is.Zero);
            Assert.That(_brand.SavedApplied, Is.EqualTo(1), "the new organization names the page even without a logo and a colour");
        });
    }

    [Test]
    public void Skip_Finishes_WithoutSaving()
    {
        var cut = Render();
        ColorField(cut).Input("#1A7F4B");

        cut.Find("button[data-setup-skip]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(_finished, Is.EqualTo(1));
            Assert.That(_api.ProfileUpdates, Is.Empty);
            Assert.That(_brand.SavedApplied, Is.EqualTo(1), "skipped: the organization made by the setup is the brand all the same");
        });
    }

    [Test]
    public void AColor_IsSavedWithTheProfileAsItWas_AndUpperCase()
    {
        var cut = Render();
        ColorField(cut).Input(" #1a7f4b ");

        Save(cut);

        var update = _api.ProfileUpdates.Single();
        Assert.Multiple(() =>
        {
            Assert.That(update.BrandColor, Is.EqualTo("#1A7F4B"));
            Assert.That(update.OrganizationName, Is.EqualTo("Orlíci z.s."), "the rest of the profile goes back unchanged");
            Assert.That((update.ShortName, update.Website, update.ContactEmail, update.ContactPhone),
                Is.EqualTo(("Orlíci", "https://orlici.example", "vlastnik@orlici.example", "+420 123 456 789")));
            Assert.That(_finished, Is.EqualTo(1));
            Assert.That(_brand.SavedApplied, Is.EqualTo(1), "the page takes up the saved colour without a reload");
        });
    }

    // The brand is read again before the last screen: meanwhile neither button starts the end a second time, and the save button does not claim to save.
    [Test]
    public void WhileTheBrandIsReadAgain_TheButtonsWait()
    {
        _brand.ApplyGate = new TaskCompletionSource();
        var cut = Render();

        cut.Find("[data-setup-skip]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-setup-skip]").HasAttribute("disabled"), Is.True);
            Assert.That(cut.Find("[data-setup-save]").HasAttribute("disabled"), Is.True);
            Assert.That(cut.Find("[data-setup-save]").TextContent, Does.Contain("Uložit a dokončit"));
            Assert.That(_finished, Is.Zero);
        });

        cut.InvokeAsync(() => _brand.ApplyGate.SetResult());

        cut.WaitForAssertion(() => Assert.That(_finished, Is.EqualTo(1)));
        Assert.That(_brand.SavedApplied, Is.EqualTo(1));
    }

    // The brand is a convenience of the page: a failure to show it does not keep the owner in the setup, which is done.
    [Test]
    public void AFailureToShowTheBrand_StillFinishesTheStep()
    {
        _brand.ApplyFailure = new InvalidOperationException("JS");
        var cut = Render();
        ColorField(cut).Input("#1A7F4B");

        Save(cut);

        Assert.Multiple(() =>
        {
            Assert.That(_api.ProfileUpdates, Has.Count.EqualTo(1));
            Assert.That(_finished, Is.EqualTo(1));
            Assert.That(cut.FindAll("[data-setup-error]"), Is.Empty);
        });
    }

    [TestCase("1A7F4B")]
    [TestCase("#1A7F4")]
    [TestCase("#GGGGGG")]
    [TestCase("red")]
    public void ANotHexColor_IsRefusedBeforeAnythingIsSent(string color)
    {
        var cut = Render();
        ColorField(cut).Input(color);

        Save(cut);

        Assert.Multiple(() =>
        {
            Assert.That(cut.Markup, Does.Contain(BrandColor.InvalidMessage));
            Assert.That(_api.ProfileReads, Is.Zero);
            Assert.That(_finished, Is.Zero);
            Assert.That(_brand.SavedApplied, Is.Zero);
        });
    }

    [Test]
    public void TheColorPicker_FillsTheTextOfTheColor()
    {
        var cut = Render();

        cut.Find("input[data-brand-color-picker]").Change("#336699");

        Assert.That(ColorField(cut).GetAttribute("value"), Is.EqualTo("#336699"));
    }

    [Test]
    public void ALogo_GoesThroughTheLogoUpload_ForTheNewOrganizer()
    {
        var cut = Render();
        var logo = new FakeBrowserFile("logo.png", "image/png", 3, [1, 2, 3]);
        BrowserFiles.SelectInto(cut, "input[type='file']", logo);

        Save(cut);

        Assert.Multiple(() =>
        {
            Assert.That(_uploads.LastUploadLogoOrganizerId, Is.EqualTo(FakeSetupApiClient.OrganizerId));
            Assert.That(_uploads.LastUploadLogoFile, Is.SameAs(logo));
            Assert.That(_api.ProfileUpdates, Is.Empty, "no color: the profile is not touched");
            Assert.That(_finished, Is.EqualTo(1));
        });
    }

    [Test]
    public void ARefusedLogo_StaysAtTheStep_WithTheReason_AndTheColorIsNotSaved()
    {
        _uploads.UploadLogoResult = new FileUploadResult { Success = false, ErrorMessage = "Logo je příliš velké." };
        var cut = Render();
        BrowserFiles.SelectInto(cut, "input[type='file']", new FakeBrowserFile("logo.png", "image/png", 3, [1, 2, 3]));
        ColorField(cut).Input("#1A7F4B");

        Save(cut);

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-setup-logo-error]").TextContent, Is.EqualTo("Logo je příliš velké."));
            Assert.That(_finished, Is.Zero);
            Assert.That(_api.ProfileUpdates, Is.Empty);
        });
    }

    [TestCase("logo.gif", "image/gif", 1024, "má nepodporovaný typ")]
    [TestCase("logo.png", "image/png", 6 * 1024 * 1024, "překračuje maximální velikost 5 MB")]
    public void ALogoTheFieldRefuses_IsSaidThere_AndTheOneBeforeIsNotSent(string name, string type, long size, string message)
    {
        var cut = Render();
        BrowserFiles.SelectInto(cut, "input[type='file']", new FakeBrowserFile("logo.png", "image/png", 3, [1, 2, 3]));

        BrowserFiles.SelectInto(cut, "input[type='file']", new FakeBrowserFile(name, type, size));

        Assert.That(cut.Find("[data-upload-error]").TextContent, Does.Contain(message));
        Save(cut);
        Assert.That(_uploads.LastUploadLogoFile, Is.Null);
    }

    [Test]
    public void AFailedSave_StaysAtTheStep_WithAMessage()
    {
        _api.UpdateException = ApiErrorResponses.ServiceError(403, "Přístup odepřen.");
        var cut = Render();
        ColorField(cut).Input("#1A7F4B");

        Save(cut);

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-setup-error]").TextContent, Does.Contain("Přístup odepřen."));
            Assert.That(_finished, Is.Zero);
            Assert.That(_brand.SavedApplied, Is.Zero);
        });
    }
}
