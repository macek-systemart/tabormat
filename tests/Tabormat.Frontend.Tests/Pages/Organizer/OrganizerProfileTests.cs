using Bunit;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Pages.Organizer;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Store.Auth;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Fluxor;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Tabormat.Frontend.Tests.TestDoubles;

namespace Tabormat.Frontend.Tests.Pages.Organizer;

[TestFixture]
public class OrganizerProfileTests
{
    private BunitContext _ctx = null!;
    private FakeApiClient _apiClient = null!;
    private FakeNotificationService _notificationService = null!;
    private FakeFileUploadService _fileUploadService = null!;
    private RecordingDispatcher _dispatcher = null!;
    private FakeBrandStyles _brand = null!;
    private FakeInstanceFeatures _features = null!;
    private static readonly Guid TestOrganizerId = Guid.NewGuid();

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _apiClient = new FakeApiClient();
        _notificationService = new FakeNotificationService();
        _fileUploadService = new FakeFileUploadService();
        _dispatcher = new RecordingDispatcher();
        _brand = new FakeBrandStyles();

        _ctx.Services.AddSingleton<ITabormatApiClient>(_apiClient);
        _ctx.Services.AddSingleton<IBrandStyles>(_brand);
        _ctx.Services.AddSingleton<INotificationService>(_notificationService);
        _ctx.Services.AddSingleton<IFileUploadService>(_fileUploadService);
        _ctx.Services.AddSingleton<IDispatcher>(_dispatcher);
        _features = new FakeInstanceFeatures();
        _ctx.Services.AddSingleton<IInstanceFeatures>(_features);

        var authState = new FakeState<AuthState>(new());
        authState.SetState(new AuthState { OrganizerId = TestOrganizerId });
        _ctx.Services.AddSingleton<IState<AuthState>>(authState);
        _ctx.Services.AddSingleton(new ApiUrlProvider("http://localhost:5269"));
    }

    [TearDown]
    public void TearDown()
    {
        _ctx.Dispose();
    }

    private IRenderedComponent<OrganizerProfile> Render()
    {
        return _ctx.Render<OrganizerProfile>();
    }

    private void SetupDefaultProfile(OrganizerProfileResponse? profile = null)
    {
        _apiClient.OrganizersGETResult = profile ?? new OrganizerProfileResponse
        {
            OrganizerId = TestOrganizerId,
            OrganizationName = "Tábor s.r.o.",
            ShortName = "Tábor",
            Website = "https://www.tabor.cz",
            ContactEmail = "info@tabor.cz",
            ContactPhone = "+420 123 456 789",
            LogoUrl = "/api/organizers/logo.png",
            BillingInfo = new BillingInfoResponse
            {
                BillingInfoId = Guid.NewGuid(),
                OrganizerId = TestOrganizerId,
                BillingName = "Tábor s.r.o.",
                ICO = "12345678",
                DIC = "CZ12345678",
                Street = "Táborská 1",
                City = "Praha",
                PostalCode = "110 00",
                Country = "CZ",
                BankAccount = "123456789/0100"
            }
        };
    }

    // ============================================================
    // INITIALIZATION / RENDERING & STRUCTURE
    // ============================================================

    [Test]
    public void RendersPageHeadingText()
    {
        SetupDefaultProfile();
        var cut = Render();
        var h1 = cut.Find("h1");
        Assert.That(h1.TextContent.Trim(), Is.EqualTo("Profil organizace"));
    }

    [Test]
    public void RendersBreadcrumb()
    {
        SetupDefaultProfile();
        var cut = Render();
        var dashboardLink = cut.Find("a[href='/organizer/dashboard']");
        Assert.That(dashboardLink.TextContent, Does.Contain("Přehled"));
        Assert.That(cut.Markup, Does.Contain("Profil organizace"));
    }

    [Test]
    public void RendersThreeTabs()
    {
        SetupDefaultProfile();
        var cut = Render();
        var profileTab = cut.Find("[data-tab='profile']");
        var billingTab = cut.Find("[data-tab='billing']");
        var homePageTab = cut.Find("[data-tab='home-page']");
        // Not "Profil organizace" again: that is the h1 right above the tabs.
        Assert.That(profileTab.TextContent, Does.Contain("Základní údaje"));
        Assert.That(billingTab.TextContent, Does.Contain("Fakturační údaje"));
        Assert.That(homePageTab.TextContent, Does.Contain("Úvodní stránka"));
    }

    // The forms are max-w-2xl inside full-width cards; the column is narrowed so the cards hug them.
    [Test]
    public void TabsFormsAndDpaCard_ShareOneNarrowColumn()
    {
        SetupDefaultProfile();
        var cut = Render();

        var column = cut.Find("[data-profile-column]");
        Assert.That(column.ClassList, Does.Contain("max-w-3xl"));
        Assert.That(column.QuerySelector("[data-profile-tab]"), Is.Not.Null);
        Assert.That(column.QuerySelector("[data-tab='billing']"), Is.Not.Null);
    }

    [Test]
    public void Tabs_ArrowRightMovesToBillingTab()
    {
        SetupDefaultProfile();
        var cut = Render();

        cut.Find("[data-tab='profile']").KeyDown(new Microsoft.AspNetCore.Components.Web.KeyboardEventArgs { Key = "ArrowRight" });

        Assert.That(cut.Find("[data-tab='billing']").GetAttribute("aria-selected"), Is.EqualTo("true"));
        Assert.That(cut.Find("[data-tab='billing']").GetAttribute("tabindex"), Is.EqualTo("0"));
        Assert.That(cut.Find("[data-tab='profile']").GetAttribute("tabindex"), Is.EqualTo("-1"));
    }

    [Test]
    public void ProfileTabIsActiveByDefault()
    {
        SetupDefaultProfile();
        var cut = Render();
        var profileTab = cut.Find("[data-tab='profile']");
        Assert.That(profileTab.GetAttribute("aria-selected"), Is.EqualTo("true"));
    }

    // ============================================================
    // API CALLS
    // ============================================================

    [Test]
    public void OnInit_CallsOrganizersGETAsync_WithOrganizerId()
    {
        SetupDefaultProfile();
        Render();
        Assert.That(_apiClient.LastOrganizersGETOrganizerId, Is.EqualTo(TestOrganizerId));
    }

    // ============================================================
    // LOADING STATE
    // ============================================================

    [Test]
    public void Loading_ShowsLoadingSkeleton()
    {
        _apiClient.OrganizersGETGate = new TaskCompletionSource();
        var cut = Render();
        Assert.That(cut.FindAll("[role='status'][aria-label='Načítání']"), Is.Not.Empty);
    }

    [Test]
    public void Loading_HidesTabsWhileLoading()
    {
        _apiClient.OrganizersGETGate = new TaskCompletionSource();
        var cut = Render();
        var tabs = cut.FindAll("[data-tab='profile']");
        Assert.That(tabs.Count, Is.EqualTo(0));
    }

    // ============================================================
    // ERROR STATES
    // ============================================================

    [Test]
    public void Error_ApiExceptionProblemDetails_ShowsDetail()
    {
        _apiClient.OrganizersGETException = new ApiException<ProblemDetails>(
            "Error", 400, "response",
            new Dictionary<string, IEnumerable<string>>(),
            new ProblemDetails { Detail = "Nemáte oprávnění." }, null);
        var cut = Render();
        Assert.That(cut.Markup, Does.Contain("Nemáte oprávnění."));
    }

    [Test]
    public void Error_ApiException403_ShowsForbiddenMessage()
    {
        _apiClient.OrganizersGETException = new ApiException(
            "Forbidden", 403, "response",
            new Dictionary<string, IEnumerable<string>>(), null);
        var cut = Render();
        Assert.That(cut.Markup, Does.Contain("Nemáte oprávnění k zobrazení tohoto profilu."));
    }

    [Test]
    public void Error_HttpRequestException_ShowsConnectionError()
    {
        _apiClient.OrganizersGETException = new HttpRequestException("connection failed");
        var cut = Render();
        Assert.That(cut.Markup, Does.Contain("Nepodařilo se připojit k serveru."));
    }

    [Test]
    public void Error_GenericException_ShowsGenericError()
    {
        _apiClient.OrganizersGETException = new Exception("unexpected");
        var cut = Render();
        Assert.That(cut.Markup, Does.Contain("Nepodařilo se načíst profil."));
    }

    // ============================================================
    // PROFILE TAB – FORM PREFILL
    // ============================================================

    private static string? FieldValue(IRenderedComponent<OrganizerProfile> cut, string label)
    {
        var forId = cut.FindAll("label[for]").Single(l => l.TextContent.Trim().StartsWith(label, StringComparison.Ordinal)).GetAttribute("for");
        return cut.Find($"#{forId}").GetAttribute("value");
    }

    // Each field of the profile form is prefilled with its own value from the API.
    [TestCase("Název organizace", "Tábor s.r.o.")]
    [TestCase("Zkrácený název", "Tábor")]
    [TestCase("Web", "https://www.tabor.cz")]
    [TestCase("Kontaktní e-mail", "info@tabor.cz")]
    [TestCase("Kontaktní telefon", "+420 123 456 789")]
    public void ProfileTab_PrefillsTheField(string label, string expected)
    {
        SetupDefaultProfile();
        var cut = Render();

        Assert.That(FieldValue(cut, label), Is.EqualTo(expected));
    }

    [Test]
    public void ProfileTab_ShowsCurrentLogo()
    {
        SetupDefaultProfile();
        var cut = Render();
        var logoSection = cut.Find("[data-current-logo]");
        var img = logoSection.QuerySelector("img");
        Assert.That(img, Is.Not.Null);
        Assert.That(img!.GetAttribute("src"), Is.EqualTo("http://localhost:5269/api/organizers/logo.png"));
        Assert.That(img.GetAttribute("loading"), Is.EqualTo("lazy"));
    }

    [Test]
    public void ProfileTab_NoLogo_HidesCurrentLogo()
    {
        SetupDefaultProfile(new OrganizerProfileResponse
        {
            OrganizerId = TestOrganizerId,
            OrganizationName = "Test",
            ContactEmail = "test@test.cz",
            LogoUrl = null
        });
        var cut = Render();
        var logos = cut.FindAll("[data-current-logo]");
        Assert.That(logos.Count, Is.EqualTo(0));
    }

    [Test]
    public void ProfileTab_HasSaveButton()
    {
        SetupDefaultProfile();
        var cut = Render();
        var btn = cut.Find("[data-save-profile]");
        Assert.That(btn.TextContent, Does.Contain("Uložit profil"));
    }

    [Test]
    public void ProfileTab_ShowsRequiredFields()
    {
        SetupDefaultProfile();
        var cut = Render();
        Assert.That(cut.Markup, Does.Contain("Název organizace"));
        Assert.That(cut.Markup, Does.Contain("Kontaktní e-mail"));
    }

    // ============================================================
    // PROFILE TAB – SAVE
    // ============================================================

    [Test]
    public async Task ProfileTab_SaveProfile_CallsOrganizersPUTAsync()
    {
        SetupDefaultProfile();
        _apiClient.OrganizersPUTResult = new UpdateOrganizerResponse
        {
            OrganizerId = TestOrganizerId,
            OrganizationName = "Tábor s.r.o.",
            ContactEmail = "info@tabor.cz"
        };
        var cut = Render();
        var saveBtn = cut.Find("[data-save-profile]");
        await cut.InvokeAsync(() => saveBtn.Click());
        Assert.That(_apiClient.LastOrganizersPUTOrganizerId, Is.EqualTo(TestOrganizerId));
        Assert.That(_apiClient.LastOrganizersPUTRequest, Is.Not.Null);
        Assert.That(_apiClient.LastOrganizersPUTRequest!.OrganizationName, Is.EqualTo("Tábor s.r.o."));
    }

    // O2: clearing the optional Web field must save "no web" – the form sent "" and the server's URL check refused it,
    // so the organizer could never remove the address.
    [Test]
    public async Task ProfileTab_SaveProfile_ClearedWeb_SendsNoUrl()
    {
        SetupDefaultProfile();
        _apiClient.OrganizersPUTResult = new UpdateOrganizerResponse
        {
            OrganizerId = TestOrganizerId,
            OrganizationName = "Tábor s.r.o.",
            ContactEmail = "info@tabor.cz"
        };
        var cut = Render();

        await cut.InvokeAsync(() => cut.Find("input[placeholder='https://www.vase-organizace.cz']").Input(string.Empty));
        await cut.InvokeAsync(() => cut.Find("[data-save-profile]").Click());

        Assert.That(_apiClient.LastOrganizersPUTRequest!.Website, Is.Null);
    }

    // The server's field message ("errors") is shown at the field, not only as a generic failure toast.
    [Test]
    public async Task ProfileTab_SaveProfile_InvalidWebRefusedByServer_ShowsTheMessageAtTheField()
    {
        SetupDefaultProfile();
        const string json = "{\"title\":\"One or more validation errors occurred.\",\"status\":400," +
                            "\"errors\":{\"Website\":[\"Web musí být platná URL adresa\"]}}";
        var problem = System.Text.Json.JsonSerializer.Deserialize<ProblemDetails>(json,
            new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
        _apiClient.OrganizersPUTException = new ApiException<ProblemDetails>(
            "Error", 400, json, new Dictionary<string, IEnumerable<string>>(), problem, null);
        var cut = Render();

        await cut.InvokeAsync(() => cut.Find("[data-save-profile]").Click());

        Assert.That(cut.Find("[data-profile-tab]").TextContent, Does.Contain("Web musí být platná URL adresa"));
    }

    [Test]
    public async Task ProfileTab_SaveProfile_ShowsSuccessToast()
    {
        SetupDefaultProfile();
        _apiClient.OrganizersPUTResult = new UpdateOrganizerResponse
        {
            OrganizerId = TestOrganizerId,
            OrganizationName = "Tábor s.r.o.",
            ContactEmail = "info@tabor.cz"
        };
        var cut = Render();
        var saveBtn = cut.Find("[data-save-profile]");
        await cut.InvokeAsync(() => saveBtn.Click());
        Assert.That(_notificationService.LastSuccessMessage, Is.EqualTo("Profil byl úspěšně uložen."));
    }

    [Test]
    public async Task ProfileTab_SaveProfile_ApiError_ShowsErrorToast()
    {
        SetupDefaultProfile();
        _apiClient.OrganizersPUTException = new ApiException(
            "Error", 400, "response",
            new Dictionary<string, IEnumerable<string>>(), null);
        var cut = Render();
        var saveBtn = cut.Find("[data-save-profile]");
        await cut.InvokeAsync(() => saveBtn.Click());
        Assert.That(_notificationService.LastErrorMessage, Is.EqualTo("Nepodařilo se uložit profil."));
    }

    [Test]
    public async Task ProfileTab_SaveProfile_ProblemDetailsError_ShowsDetail()
    {
        SetupDefaultProfile();
        _apiClient.OrganizersPUTException = new ApiException<ProblemDetails>(
            "Error", 400, "response",
            new Dictionary<string, IEnumerable<string>>(),
            new ProblemDetails { Detail = "Název organizace je povinný." }, null);
        var cut = Render();
        var saveBtn = cut.Find("[data-save-profile]");
        await cut.InvokeAsync(() => saveBtn.Click());
        Assert.That(_notificationService.LastErrorMessage, Is.EqualTo("Název organizace je povinný."));
    }

    [Test]
    public async Task ProfileTab_SaveProfile_HttpRequestException_ShowsConnectionError()
    {
        SetupDefaultProfile();
        _apiClient.OrganizersPUTException = new HttpRequestException("connection failed");
        var cut = Render();
        var saveBtn = cut.Find("[data-save-profile]");
        await cut.InvokeAsync(() => saveBtn.Click());
        Assert.That(_notificationService.LastErrorMessage, Is.EqualTo("Nepodařilo se připojit k serveru."));
    }

    // ============================================================
    // PROFILE TAB – FLUXOR DISPATCH AFTER SAVE
    // ============================================================

    [Test]
    public async Task ProfileTab_SaveProfile_DispatchesUpdateOrganizationNameAction()
    {
        SetupDefaultProfile();
        _apiClient.OrganizersPUTResult = new UpdateOrganizerResponse
        {
            OrganizerId = TestOrganizerId,
            OrganizationName = "Tábor s.r.o.",
            ContactEmail = "info@tabor.cz"
        };
        var cut = Render();
        var saveBtn = cut.Find("[data-save-profile]");
        await cut.InvokeAsync(() => saveBtn.Click());
        var action = _dispatcher.DispatchedActions.OfType<UpdateOrganizationNameAction>().FirstOrDefault();
        Assert.That(action, Is.Not.Null);
        Assert.That(action!.OrganizationName, Is.EqualTo("Tábor s.r.o."));
    }

    [Test]
    public async Task ProfileTab_SaveProfile_DispatchesUpdatedName_AfterChange()
    {
        SetupDefaultProfile();
        _apiClient.OrganizersPUTResult = new UpdateOrganizerResponse
        {
            OrganizerId = TestOrganizerId,
            OrganizationName = "Nový Tábor z.s.",
            ContactEmail = "info@tabor.cz"
        };
        var cut = Render();

        // Simulate user changing the name in the form (TextInput uses oninput)
        var nameInput = cut.Find("input[placeholder='Název vaší organizace']");
        await cut.InvokeAsync(() => nameInput.Input("Nový Tábor z.s."));

        var saveBtn = cut.Find("[data-save-profile]");
        await cut.InvokeAsync(() => saveBtn.Click());

        var action = _dispatcher.DispatchedActions.OfType<UpdateOrganizationNameAction>().FirstOrDefault();
        Assert.That(action, Is.Not.Null);
        Assert.That(action!.OrganizationName, Is.EqualTo("Nový Tábor z.s."));
    }

    [Test]
    public async Task ProfileTab_SaveProfile_ApiError_DoesNotDispatchOrganizationNameAction()
    {
        SetupDefaultProfile();
        _apiClient.OrganizersPUTException = new ApiException(
            "Error", 400, "response",
            new Dictionary<string, IEnumerable<string>>(), null);
        var cut = Render();
        var saveBtn = cut.Find("[data-save-profile]");
        await cut.InvokeAsync(() => saveBtn.Click());
        var action = _dispatcher.DispatchedActions.OfType<UpdateOrganizationNameAction>().FirstOrDefault();
        Assert.That(action, Is.Null);
    }

    // ============================================================
    // LOGO UPLOAD
    // ============================================================

    [Test]
    public async Task ProfileTab_LogoUpload_CallsFileUploadService()
    {
        SetupDefaultProfile();
        _apiClient.OrganizersPUTResult = new UpdateOrganizerResponse
        {
            OrganizerId = TestOrganizerId,
            OrganizationName = "Tábor s.r.o.",
            ContactEmail = "info@tabor.cz"
        };
        _fileUploadService.UploadLogoResult = new FileUploadResult { Success = true };

        var cut = Render();
        var fakeFile = new FakeBrowserFile("logo.png", "image/png", 1024);
        BrowserFiles.SelectInto(cut, "input[type='file']", fakeFile);

        var saveBtn = cut.Find("[data-save-profile]");
        await cut.InvokeAsync(() => saveBtn.Click());
        Assert.That(_fileUploadService.LastUploadLogoOrganizerId, Is.EqualTo(TestOrganizerId));
        Assert.That(_fileUploadService.LastUploadLogoFile, Is.SameAs(fakeFile));
        Assert.That(_apiClient.LastOrganizersPUTOrganizerId, Is.EqualTo(TestOrganizerId));
    }

    // The picker itself refuses a logo that is not jpg/png; nothing is uploaded on save.
    [Test]
    public async Task ProfileTab_LogoOfDisallowedType_IsNotUploaded()
    {
        SetupDefaultProfile();
        var cut = Render();

        BrowserFiles.SelectInto(cut, "input[type='file']", new FakeBrowserFile("logo.bmp", "image/bmp", 1024));
        Assert.That(cut.Markup, Does.Contain("Soubor 'logo.bmp' má nepodporovaný typ."));

        await cut.InvokeAsync(() => cut.Find("[data-save-profile]").Click());
        Assert.That(_fileUploadService.LastUploadLogoFile, Is.Null);
    }

    [Test]
    public async Task ProfileTab_LogoUpload_Failure_ShowsLogoError()
    {
        SetupDefaultProfile();
        _fileUploadService.UploadLogoResult = new FileUploadResult
        {
            Success = false,
            ErrorMessage = "Nepodporovaný typ souboru."
        };

        var cut = Render();
        BrowserFiles.SelectInto(cut, "input[type='file']", new FakeBrowserFile("logo.png", "image/png", 1024));

        var saveBtn = cut.Find("[data-save-profile]");
        await cut.InvokeAsync(() => saveBtn.Click());
        Assert.That(cut.Find("[data-logo-error]").TextContent.Trim(), Is.EqualTo("Nepodporovaný typ souboru."));
    }

    [Test]
    public async Task ProfileTab_LogoUpload_Failure_DoesNotCallOrganizersPUT()
    {
        SetupDefaultProfile();
        _fileUploadService.UploadLogoResult = new FileUploadResult
        {
            Success = false,
            ErrorMessage = "Soubor je příliš velký."
        };

        var cut = Render();
        BrowserFiles.SelectInto(cut, "input[type='file']", new FakeBrowserFile("logo.png", "image/png", 1024));

        var saveBtn = cut.Find("[data-save-profile]");
        await cut.InvokeAsync(() => saveBtn.Click());
        Assert.That(_apiClient.LastOrganizersPUTOrganizerId, Is.Null);
    }

    // The refused logo is dropped: the next "Uložit profil" saves the other fields instead of sending the same file again
    // (before, the profile could not be saved at all without picking another logo).
    [Test]
    public async Task ProfileTab_LogoUpload_Failure_TheNextSaveSavesTheProfileWithoutTheLogo()
    {
        SetupDefaultProfile();
        _apiClient.OrganizersPUTResult = new UpdateOrganizerResponse
        {
            OrganizerId = TestOrganizerId,
            OrganizationName = "Tábor s.r.o.",
            ContactEmail = "info@tabor.cz"
        };
        _fileUploadService.UploadLogoResult = new FileUploadResult
        {
            Success = false,
            ErrorMessage = "Obrázek se nepodařilo načíst. Nahrajte platný obrázek JPG nebo PNG."
        };
        var cut = Render();
        BrowserFiles.SelectInto(cut, "input[type='file']", new FakeBrowserFile("logo.jpg", "image/jpeg", 1024));
        await cut.InvokeAsync(() => cut.Find("[data-save-profile]").Click());
        Assert.That(cut.Find("[data-logo-error]").GetAttribute("role"), Is.EqualTo("alert"));

        await cut.InvokeAsync(() => cut.Find("[data-save-profile]").Click());

        Assert.Multiple(() =>
        {
            Assert.That(_fileUploadService.UploadLogoCount, Is.EqualTo(1), "the refused logo is not sent again");
            Assert.That(_apiClient.LastOrganizersPUTOrganizerId, Is.EqualTo(TestOrganizerId));
            Assert.That(cut.FindAll("[data-logo-error]"), Is.Empty, "the saved profile has no pending logo error");
        });
    }

    // ============================================================
    // PROFILE TAB – THE LOOK (LOGO AND COLOUR, THE BRAND OF THE INSTANCE)
    // ============================================================

    private static AngleSharp.Dom.IElement ColorField(IRenderedComponent<OrganizerProfile> cut)
    {
        var forId = cut.FindAll("label[for]").Single(l => l.TextContent.Trim().StartsWith("Barva organizace", StringComparison.Ordinal)).GetAttribute("for");
        return cut.Find($"#{forId}");
    }

    private void SetupProfileWithColor(string? brandColor)
    {
        SetupDefaultProfile();
        _apiClient.OrganizersGETResult!.BrandColor = brandColor;
        _apiClient.OrganizersPUTResult = new UpdateOrganizerResponse { OrganizerId = TestOrganizerId, OrganizationName = "Tábor s.r.o.", ContactEmail = "info@tabor.cz" };
    }

    [Test]
    public void TheLook_HasTheLogoAndTheColour_UnderItsHeading()
    {
        SetupProfileWithColor("#1D4ED8");
        var cut = Render();

        var look = cut.Find("[data-profile-appearance]");
        Assert.Multiple(() =>
        {
            Assert.That(look.QuerySelector("h2")!.TextContent, Is.EqualTo("Vzhled"));
            Assert.That(look.QuerySelector("#logo-label"), Is.Not.Null, "the logo is part of the look");
            Assert.That(look.QuerySelector("[data-brand-color-field]"), Is.Not.Null);
            Assert.That(ColorField(cut).GetAttribute("value"), Is.EqualTo("#1D4ED8"), "the saved colour fills the field");
        });
    }

    // The form carries the colour now: an unchanged one goes back as it is, and a profile without a colour sends an empty one (null would mean "keep").
    [TestCase("#1D4ED8", "#1D4ED8")]
    [TestCase(null, "")]
    public async Task Save_SendsTheColourOfTheForm(string? saved, string expected)
    {
        SetupProfileWithColor(saved);
        var cut = Render();

        await cut.InvokeAsync(() => cut.Find("[data-save-profile]").Click());

        Assert.That(_apiClient.LastOrganizersPUTRequest!.BrandColor, Is.EqualTo(expected));
    }

    [Test]
    public async Task AChosenColour_IsPreviewed_AndSaved()
    {
        SetupProfileWithColor(null);
        var cut = Render();

        ColorField(cut).Input("#B91C1C");
        await cut.InvokeAsync(() => cut.Find("[data-save-profile]").Click());

        Assert.Multiple(() =>
        {
            Assert.That(_brand.Previews, Is.EqualTo(new[] { "#B91C1C" }));
            Assert.That(_apiClient.LastOrganizersPUTRequest!.BrandColor, Is.EqualTo("#B91C1C"));
        });
    }

    // As the setup sends it: a pasted colour goes trimmed and upper-case.
    [Test]
    public async Task ATypedColour_IsSentTrimmedAndUpperCase()
    {
        SetupProfileWithColor(null);
        var cut = Render();

        ColorField(cut).Input(" #1d4ed8 ");
        await cut.InvokeAsync(() => cut.Find("[data-save-profile]").Click());

        Assert.Multiple(() =>
        {
            Assert.That(_apiClient.LastOrganizersPUTRequest!.BrandColor, Is.EqualTo("#1D4ED8"));
            Assert.That(_brand.Previews, Is.EqualTo(new[] { " #1d4ed8 " }), "the preview takes the colour as typed (BrandStyles trims it)");
        });
    }

    [Test]
    public void ThePicker_FillsTheColour_AndPreviewsIt()
    {
        SetupProfileWithColor(null);
        var cut = Render();

        cut.Find("input[data-brand-color-picker]").Change("#336699");

        Assert.Multiple(() =>
        {
            Assert.That(ColorField(cut).GetAttribute("value"), Is.EqualTo("#336699"));
            Assert.That(_brand.Previews, Is.EqualTo(new[] { "#336699" }));
        });
    }

    [TestCase("1A7F4B")]
    [TestCase("#GGGGGG")]
    [TestCase("modrá")]
    public async Task ANotHexColour_IsRefusedAtTheField_AndNothingIsSaved(string colour)
    {
        SetupProfileWithColor(null);
        var cut = Render();
        ColorField(cut).Input(colour);

        await cut.InvokeAsync(() => cut.Find("[data-save-profile]").Click());

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-brand-color-field]").TextContent, Does.Contain(BrandColor.InvalidMessage));
            Assert.That(ColorField(cut).GetAttribute("aria-invalid"), Is.EqualTo("true"));
            Assert.That(_apiClient.LastOrganizersPUTOrganizerId, Is.Null);
            Assert.That(_brand.SavedApplied, Is.Zero);
        });
    }

    // The name, the logo and the colour are the brand: after a save the page shows the saved one without a reload (and drops the preview).
    [Test]
    public async Task ASavedProfile_ShowsTheSavedBrand()
    {
        SetupProfileWithColor("#1D4ED8");
        var cut = Render();

        await cut.InvokeAsync(() => cut.Find("[data-save-profile]").Click());

        Assert.That(_brand.SavedApplied, Is.EqualTo(1));
    }

    [Test]
    public async Task AFailedSave_KeepsThePreview_AndShowsNoSavedBrand()
    {
        SetupProfileWithColor(null);
        _apiClient.OrganizersPUTException = new ApiException("Server error", 500, null, new Dictionary<string, IEnumerable<string>>(), null);
        var cut = Render();
        ColorField(cut).Input("#B91C1C");

        await cut.InvokeAsync(() => cut.Find("[data-save-profile]").Click());

        Assert.Multiple(() =>
        {
            Assert.That(_brand.SavedApplied, Is.Zero);
            Assert.That(_brand.PreviewsCleared, Is.Zero, "the colour is still being chosen");
        });
    }

    // The profile is saved: a failure to show the saved brand is no failure of the save.
    [Test]
    public async Task AFailureToShowTheSavedBrand_IsNoFailureOfTheSave()
    {
        SetupProfileWithColor("#1D4ED8");
        _brand.ApplyFailure = new InvalidOperationException("JS");
        var cut = Render();

        await cut.InvokeAsync(() => cut.Find("[data-save-profile]").Click());

        Assert.Multiple(() =>
        {
            Assert.That(_notificationService.SuccessMessages, Has.Count.EqualTo(1));
            Assert.That(_notificationService.ErrorMessages, Is.Empty);
        });
    }

    // The saved brand could not be shown: the preview of the chosen colour still goes when the page is left.
    [Test]
    public async Task AFailureToShowTheSavedBrand_LeavesThePreviewToBeDroppedOnLeaving()
    {
        SetupProfileWithColor(null);
        _brand.ApplyFailure = new InvalidOperationException("JS");
        var cut = Render();
        ColorField(cut).Input("#B91C1C");
        await cut.InvokeAsync(() => cut.Find("[data-save-profile]").Click());

        await cut.Instance.DisposeAsync();

        Assert.That(_brand.PreviewsCleared, Is.EqualTo(1));
    }

    // A colour that was not saved does not outlive the page.
    [Test]
    public async Task LeavingThePage_DropsAnUnsavedPreview()
    {
        SetupProfileWithColor(null);
        var cut = Render();
        ColorField(cut).Input("#B91C1C");

        await cut.Instance.DisposeAsync();

        Assert.That(_brand.PreviewsCleared, Is.EqualTo(1));
    }

    [Test]
    public async Task LeavingThePage_WithoutAPreview_LeavesTheStylesAlone()
    {
        SetupProfileWithColor(null);
        var cut = Render();

        await cut.Instance.DisposeAsync();

        Assert.That(_brand.PreviewsCleared, Is.Zero);
    }

    // ============================================================
    // TAB SWITCHING
    // ============================================================

    [Test]
    public async Task ClickBillingTab_SwitchesToBillingTab()
    {
        SetupDefaultProfile();
        var cut = Render();
        var billingTab = cut.Find("[data-tab='billing']");
        await cut.InvokeAsync(() => billingTab.Click());
        Assert.That(cut.Markup, Does.Contain("data-billing-tab"));
    }

    // D-097: how the e-mails are sent and where the replies go is a page of its own; the profile only leads to it.
    [Test]
    public void ProfileTab_LinksToTheMailSettings()
    {
        SetupDefaultProfile();
        var cut = Render();

        var card = cut.Find("[data-mail-settings-link-card]");
        Assert.Multiple(() =>
        {
            Assert.That(card.QuerySelector("h2")!.TextContent.Trim(), Is.EqualTo("Nastavení pošty"));
            Assert.That(card.QuerySelector("a[data-mail-settings-link]")!.GetAttribute("href"), Is.EqualTo("/organizer/mail-settings"));
            // UX review P5: without an own server the e-mails go through the server of the instance, the card names both ways.
            Assert.That(card.TextContent, Does.Contain("(přes SMTP server této instalace, nebo přes váš vlastní SMTP server)"));
        });
    }

    // D-054: the billing tab also holds the numbering of invoices, a card with its own save below the billing form.
    [Test]
    public async Task ClickBillingTab_ShowsTheInvoiceNumberingCard()
    {
        SetupDefaultProfile();
        var cut = Render();
        var billingTab = cut.Find("[data-tab='billing']");
        await cut.InvokeAsync(() => billingTab.Click());

        cut.WaitForAssertion(() => Assert.That(cut.Find("[data-invoice-numbering-card] [data-invoice-preview-numbers]").TextContent,
            Is.EqualTo("20260001, 20260002, 20260003")));
        Assert.That(cut.Find("[data-invoice-numbering-card] h2").TextContent.Trim(), Is.EqualTo("Číslování faktur"));
        Assert.That(cut.FindAll("[data-profile-column] [data-invoice-numbering-card]"), Has.Count.EqualTo(1));
    }

    [Test]
    public async Task ClickBillingTab_HidesProfileContent()
    {
        SetupDefaultProfile();
        var cut = Render();
        var billingTab = cut.Find("[data-tab='billing']");
        await cut.InvokeAsync(() => billingTab.Click());
        var profileTabs = cut.FindAll("[data-profile-tab]");
        Assert.That(profileTabs.Count, Is.EqualTo(0));
    }

    [Test]
    public async Task ClickProfileTab_SwitchesBack()
    {
        SetupDefaultProfile();
        var cut = Render();

        // Switch to billing
        var billingTab = cut.Find("[data-tab='billing']");
        await cut.InvokeAsync(() => billingTab.Click());

        // Switch back to profile
        var profileTab = cut.Find("[data-tab='profile']");
        await cut.InvokeAsync(() => profileTab.Click());
        Assert.That(cut.Markup, Does.Contain("data-profile-tab"));
    }

    [Test]
    public async Task BillingTab_AriaSelectedUpdatesCorrectly()
    {
        SetupDefaultProfile();
        var cut = Render();
        var billingTab = cut.Find("[data-tab='billing']");
        await cut.InvokeAsync(() => billingTab.Click());
        var billingTabAfter = cut.Find("[data-tab='billing']");
        Assert.That(billingTabAfter.GetAttribute("aria-selected"), Is.EqualTo("true"));
        var profileTabAfter = cut.Find("[data-tab='profile']");
        Assert.That(profileTabAfter.GetAttribute("aria-selected"), Is.EqualTo("false"));
    }

    // ============================================================
    // BILLING TAB – FORM PREFILL
    // ============================================================

    // Each field of the billing form is prefilled with its own value from the API.
    [TestCase("Fakturační název", "Tábor s.r.o.")]
    [TestCase("IČO", "12345678")]
    [TestCase("DIČ", "CZ12345678")]
    [TestCase("Ulice", "Táborská 1")]
    [TestCase("Město", "Praha")]
    [TestCase("PSČ", "110 00")]
    [TestCase("Bankovní účet", "123456789/0100")]
    public async Task BillingTab_PrefillsTheField(string label, string expected)
    {
        SetupDefaultProfile();
        var cut = Render();
        await cut.InvokeAsync(() => cut.Find("[data-tab='billing']").Click());

        Assert.That(FieldValue(cut, label), Is.EqualTo(expected));
    }

    [Test]
    public async Task BillingTab_HasSaveButton()
    {
        SetupDefaultProfile();
        var cut = Render();
        var billingTab = cut.Find("[data-tab='billing']");
        await cut.InvokeAsync(() => billingTab.Click());
        var btn = cut.Find("[data-save-billing]");
        Assert.That(btn.TextContent, Does.Contain("Uložit fakturační údaje"));
    }

    [Test]
    public async Task BillingTab_NoBillingInfo_ShowsEmptyForm()
    {
        SetupDefaultProfile(new OrganizerProfileResponse
        {
            OrganizerId = TestOrganizerId,
            OrganizationName = "Test",
            ContactEmail = "test@test.cz",
            BillingInfo = null
        });
        var cut = Render();
        var billingTab = cut.Find("[data-tab='billing']");
        await cut.InvokeAsync(() => billingTab.Click());
        Assert.That(cut.Markup, Does.Contain("Fakturační název"));
        var btn = cut.Find("[data-save-billing]");
        Assert.That(btn, Is.Not.Null);
    }

    // ============================================================
    // BILLING TAB – SAVE
    // ============================================================

    [Test]
    public async Task BillingTab_SaveBilling_CallsBillingAsync()
    {
        SetupDefaultProfile();
        _apiClient.BillingResult = new BillingInfoResponse
        {
            BillingInfoId = Guid.NewGuid(),
            OrganizerId = TestOrganizerId,
            BillingName = "Tábor s.r.o.",
            Street = "Táborská 1",
            City = "Praha",
            PostalCode = "110 00",
            Country = "CZ"
        };
        var cut = Render();
        var billingTab = cut.Find("[data-tab='billing']");
        await cut.InvokeAsync(() => billingTab.Click());
        var saveBtn = cut.Find("[data-save-billing]");
        await cut.InvokeAsync(() => saveBtn.Click());
        Assert.That(_apiClient.LastBillingOrganizerId, Is.EqualTo(TestOrganizerId));
        Assert.That(_apiClient.LastBillingRequest, Is.Not.Null);
    }

    [Test]
    public async Task BillingTab_SaveBilling_ShowsSuccessToast()
    {
        SetupDefaultProfile();
        _apiClient.BillingResult = new BillingInfoResponse
        {
            BillingInfoId = Guid.NewGuid(),
            OrganizerId = TestOrganizerId,
            BillingName = "Tábor s.r.o.",
            Street = "Táborská 1",
            City = "Praha",
            PostalCode = "110 00",
            Country = "CZ"
        };
        var cut = Render();
        var billingTab = cut.Find("[data-tab='billing']");
        await cut.InvokeAsync(() => billingTab.Click());
        var saveBtn = cut.Find("[data-save-billing]");
        await cut.InvokeAsync(() => saveBtn.Click());
        Assert.That(_notificationService.LastSuccessMessage, Is.EqualTo("Fakturační údaje byly úspěšně uloženy."));
    }

    [Test]
    public async Task BillingTab_SaveBilling_ApiError_ShowsErrorToast()
    {
        SetupDefaultProfile();
        _apiClient.BillingException = new ApiException(
            "Error", 400, "response",
            new Dictionary<string, IEnumerable<string>>(), null);
        var cut = Render();
        var billingTab = cut.Find("[data-tab='billing']");
        await cut.InvokeAsync(() => billingTab.Click());
        var saveBtn = cut.Find("[data-save-billing]");
        await cut.InvokeAsync(() => saveBtn.Click());
        Assert.That(_notificationService.LastErrorMessage, Is.EqualTo("Nepodařilo se uložit fakturační údaje."));
    }

    [Test]
    public async Task BillingTab_SaveBilling_ProblemDetailsError_ShowsDetail()
    {
        SetupDefaultProfile();
        _apiClient.BillingException = new ApiException<ProblemDetails>(
            "Error", 400, "response",
            new Dictionary<string, IEnumerable<string>>(),
            new ProblemDetails { Detail = "Fakturační název je povinný." }, null);
        var cut = Render();
        var billingTab = cut.Find("[data-tab='billing']");
        await cut.InvokeAsync(() => billingTab.Click());
        var saveBtn = cut.Find("[data-save-billing]");
        await cut.InvokeAsync(() => saveBtn.Click());
        Assert.That(_notificationService.LastErrorMessage, Is.EqualTo("Fakturační název je povinný."));
    }

    [Test]
    public async Task BillingTab_SaveBilling_ValidationProblem_ShowsMessageAtTheField()
    {
        SetupDefaultProfile();
        const string json = "{\"title\":\"One or more validation errors occurred.\",\"status\":400," +
                            "\"errors\":{\"Street\":[\"Ulice je povinná.\"]}}";
        var problem = System.Text.Json.JsonSerializer.Deserialize<ProblemDetails>(json,
            new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
        _apiClient.BillingException = new ApiException<ProblemDetails>(
            "Error", 400, json, new Dictionary<string, IEnumerable<string>>(), problem, null);
        var cut = Render();
        await cut.InvokeAsync(() => cut.Find("[data-tab='billing']").Click());

        await cut.InvokeAsync(() => cut.Find("[data-save-billing]").Click());

        Assert.That(cut.Find("[data-billing-tab]").TextContent, Does.Contain("Ulice je povinná."));
    }

    [Test]
    public async Task BillingTab_SaveBilling_HttpRequestException_ShowsConnectionError()
    {
        SetupDefaultProfile();
        _apiClient.BillingException = new HttpRequestException("connection failed");
        var cut = Render();
        var billingTab = cut.Find("[data-tab='billing']");
        await cut.InvokeAsync(() => billingTab.Click());
        var saveBtn = cut.Find("[data-save-billing]");
        await cut.InvokeAsync(() => saveBtn.Click());
        Assert.That(_notificationService.LastErrorMessage, Is.EqualTo("Nepodařilo se připojit k serveru."));
    }

    [Test]
    public async Task BillingTab_SaveBilling_SendsCorrectData()
    {
        SetupDefaultProfile();
        _apiClient.BillingResult = new BillingInfoResponse
        {
            BillingInfoId = Guid.NewGuid(),
            OrganizerId = TestOrganizerId,
            BillingName = "Tábor s.r.o.",
            ICO = "12345678",
            DIC = "CZ12345678",
            Street = "Táborská 1",
            City = "Praha",
            PostalCode = "110 00",
            Country = "CZ",
            BankAccount = "123456789/0100"
        };
        var cut = Render();
        var billingTab = cut.Find("[data-tab='billing']");
        await cut.InvokeAsync(() => billingTab.Click());
        var saveBtn = cut.Find("[data-save-billing]");
        await cut.InvokeAsync(() => saveBtn.Click());
        Assert.That(_apiClient.LastBillingRequest!.BillingName, Is.EqualTo("Tábor s.r.o."));
        Assert.That(_apiClient.LastBillingRequest!.ICO, Is.EqualTo("12345678"));
        Assert.That(_apiClient.LastBillingRequest!.Street, Is.EqualTo("Táborská 1"));
        Assert.That(_apiClient.LastBillingRequest!.City, Is.EqualTo("Praha"));
        Assert.That(_apiClient.LastBillingRequest!.PostalCode, Is.EqualTo("110 00"));
        Assert.That(_apiClient.LastBillingRequest!.BankAccount, Is.EqualTo("123456789/0100"));
    }

    // ============================================================
    // IS VAT PAYER CHECKBOX
    // ============================================================

    [Test]
    public async Task BillingTab_ShowsIsVatPayerCheckbox()
    {
        SetupDefaultProfile();
        var cut = Render();
        var billingTab = cut.Find("[data-tab='billing']");
        await cut.InvokeAsync(() => billingTab.Click());
        Assert.That(cut.Markup, Does.Contain("Jsem plátce DPH"));
    }

    [Test]
    public async Task BillingTab_IsVatPayerCheckbox_PrefillsFromProfile()
    {
        SetupDefaultProfile(new OrganizerProfileResponse
        {
            OrganizerId = TestOrganizerId,
            OrganizationName = "Test Org",
            ContactEmail = "test@test.cz",
            IsVatPayer = true,
            BillingInfo = new BillingInfoResponse
            {
                BillingInfoId = Guid.NewGuid(),
                OrganizerId = TestOrganizerId,
                BillingName = "Test Org",
                Street = "Ulice 1",
                City = "Praha",
                PostalCode = "110 00",
                Country = "CZ",
                IsVatPayer = true
            }
        });
        var cut = Render();
        var billingTab = cut.Find("[data-tab='billing']");
        await cut.InvokeAsync(() => billingTab.Click());
        var checkbox = cut.Find("[data-billing-tab] input[type='checkbox']");
        Assert.That(checkbox.GetAttribute("checked"), Is.Not.Null);
    }

    [Test]
    public async Task BillingTab_IsVatPayerCheckbox_UncheckedByDefault()
    {
        SetupDefaultProfile();
        var cut = Render();
        var billingTab = cut.Find("[data-tab='billing']");
        await cut.InvokeAsync(() => billingTab.Click());
        var checkbox = cut.Find("[data-billing-tab] input[type='checkbox']");
        Assert.That(checkbox.HasAttribute("checked"), Is.False);
    }

    [Test]
    public async Task BillingTab_SaveBilling_SendsIsVatPayerTrue()
    {
        SetupDefaultProfile();
        _apiClient.BillingResult = new BillingInfoResponse
        {
            BillingInfoId = Guid.NewGuid(),
            OrganizerId = TestOrganizerId,
            BillingName = "Tábor s.r.o.",
            Street = "Táborská 1",
            City = "Praha",
            PostalCode = "110 00",
            Country = "CZ",
            IsVatPayer = true
        };
        var cut = Render();
        var billingTab = cut.Find("[data-tab='billing']");
        await cut.InvokeAsync(() => billingTab.Click());

        // Check the IsVatPayer checkbox
        var checkbox = cut.Find("[data-billing-tab] input[type='checkbox']");
        await cut.InvokeAsync(() => checkbox.Change(true));

        var saveBtn = cut.Find("[data-save-billing]");
        await cut.InvokeAsync(() => saveBtn.Click());
        Assert.That(_apiClient.LastBillingRequest!.IsVatPayer, Is.True);
    }

    [Test]
    public async Task BillingTab_SaveBilling_SendsIsVatPayerFalse_ByDefault()
    {
        SetupDefaultProfile();
        _apiClient.BillingResult = new BillingInfoResponse
        {
            BillingInfoId = Guid.NewGuid(),
            OrganizerId = TestOrganizerId,
            BillingName = "Tábor s.r.o.",
            Street = "Táborská 1",
            City = "Praha",
            PostalCode = "110 00",
            Country = "CZ"
        };
        var cut = Render();
        var billingTab = cut.Find("[data-tab='billing']");
        await cut.InvokeAsync(() => billingTab.Click());
        var saveBtn = cut.Find("[data-save-billing]");
        await cut.InvokeAsync(() => saveBtn.Click());
        Assert.That(_apiClient.LastBillingRequest!.IsVatPayer, Is.False);
    }

    [Test]
    public async Task BillingTab_SaveBilling_PreservesIsVatPayerFromResponse()
    {
        SetupDefaultProfile(new OrganizerProfileResponse
        {
            OrganizerId = TestOrganizerId,
            OrganizationName = "Test Org",
            ContactEmail = "test@test.cz",
            IsVatPayer = true,
            BillingInfo = new BillingInfoResponse
            {
                BillingInfoId = Guid.NewGuid(),
                OrganizerId = TestOrganizerId,
                BillingName = "Test Org",
                Street = "Ulice 1",
                City = "Praha",
                PostalCode = "110 00",
                Country = "CZ",
                IsVatPayer = true
            }
        });
        _apiClient.BillingResult = new BillingInfoResponse
        {
            BillingInfoId = Guid.NewGuid(),
            OrganizerId = TestOrganizerId,
            BillingName = "Test Org",
            Street = "Ulice 1",
            City = "Praha",
            PostalCode = "110 00",
            Country = "CZ",
            IsVatPayer = true
        };
        var cut = Render();
        var billingTab = cut.Find("[data-tab='billing']");
        await cut.InvokeAsync(() => billingTab.Click());

        // Save and verify IsVatPayer is preserved from response
        var saveBtn = cut.Find("[data-save-billing]");
        await cut.InvokeAsync(() => saveBtn.Click());

        // After save, the form should still show IsVatPayer checked
        var checkbox = cut.Find("[data-billing-tab] input[type='checkbox']");
        Assert.That(checkbox.GetAttribute("checked"), Is.Not.Null);
    }

    // ============================================================
    // FORM LABELS
    // ============================================================

    [Test]
    public void ProfileTab_ShowsAllLabels()
    {
        SetupDefaultProfile();
        var cut = Render();
        Assert.That(cut.Markup, Does.Contain("Název organizace"));
        Assert.That(cut.Markup, Does.Contain("Zkrácený název"));
        Assert.That(cut.Markup, Does.Contain("Web"));
        Assert.That(cut.Markup, Does.Contain("Kontaktní e-mail"));
        Assert.That(cut.Markup, Does.Contain("Kontaktní telefon"));
        Assert.That(cut.Markup, Does.Contain("Logo organizace"));
    }

    [Test]
    public async Task BillingTab_ShowsAllLabels()
    {
        SetupDefaultProfile();
        var cut = Render();
        var billingTab = cut.Find("[data-tab='billing']");
        await cut.InvokeAsync(() => billingTab.Click());
        Assert.That(cut.Markup, Does.Contain("Fakturační název"));
        Assert.That(cut.Markup, Does.Contain("IČO"));
        Assert.That(cut.Markup, Does.Contain("DIČ"));
        Assert.That(cut.Markup, Does.Contain("Ulice"));
        Assert.That(cut.Markup, Does.Contain("Město"));
        Assert.That(cut.Markup, Does.Contain("PSČ"));
        Assert.That(cut.Markup, Does.Contain("Země"));
        Assert.That(cut.Markup, Does.Contain("Bankovní účet"));
    }

    // ============================================================
    // SAVE BUTTON DISABLED STATE
    // ============================================================

    [Test]
    public async Task ProfileTab_SaveButton_DisabledDuringSave()
    {
        SetupDefaultProfile();
        _apiClient.OrganizersPUTGate = new TaskCompletionSource();
        var cut = Render();
        var saveBtn = cut.Find("[data-save-profile]");
        _ = cut.InvokeAsync(() => saveBtn.Click());
        // Re-query after click triggers state change
        cut.Render();
        var saveBtnAfter = cut.Find("[data-save-profile]");
        Assert.That(saveBtnAfter.GetAttribute("disabled"), Is.Not.Null);
    }

    [Test]
    public async Task BillingTab_SaveButton_DisabledDuringSave()
    {
        SetupDefaultProfile();
        _apiClient.BillingGate = new TaskCompletionSource();
        var cut = Render();
        var billingTab = cut.Find("[data-tab='billing']");
        await cut.InvokeAsync(() => billingTab.Click());
        var saveBtn = cut.Find("[data-save-billing]");
        _ = cut.InvokeAsync(() => saveBtn.Click());
        cut.Render();
        var saveBtnAfter = cut.Find("[data-save-billing]");
        Assert.That(saveBtnAfter.GetAttribute("disabled"), Is.Not.Null);
    }

    // ============================================================
    // LOADING TEXT DURING SAVE
    // ============================================================

    [Test]
    public async Task ProfileTab_ShowsLoadingTextDuringSave()
    {
        SetupDefaultProfile();
        _apiClient.OrganizersPUTGate = new TaskCompletionSource();
        var cut = Render();
        var saveBtn = cut.Find("[data-save-profile]");
        _ = cut.InvokeAsync(() => saveBtn.Click());
        cut.Render();
        Assert.That(cut.Markup, Does.Contain("Ukládání..."));
    }

    [Test]
    public async Task BillingTab_ShowsLoadingTextDuringSave()
    {
        SetupDefaultProfile();
        _apiClient.BillingGate = new TaskCompletionSource();
        var cut = Render();
        var billingTab = cut.Find("[data-tab='billing']");
        await cut.InvokeAsync(() => billingTab.Click());
        var saveBtn = cut.Find("[data-save-billing]");
        _ = cut.InvokeAsync(() => saveBtn.Click());
        cut.Render();
        Assert.That(cut.Markup, Does.Contain("Ukládání..."));
    }

    // ============================================================
    // THE TAB "ÚVODNÍ STRÁNKA" (the single event mode)
    // ============================================================

    private async Task OpenHomePageTabAsync(IRenderedComponent<OrganizerProfile> cut) =>
        await cut.InvokeAsync(() => cut.Find("[data-tab='home-page']").Click());

    [Test]
    public async Task HomePageTab_IsNotAskedForUntilItIsOpened()
    {
        SetupDefaultProfile();
        var cut = Render();

        var before = _apiClient.HomePageGETCalls;
        await OpenHomePageTabAsync(cut);

        Assert.Multiple(() =>
        {
            Assert.That(before, Is.Zero, "the profile and the billing are all a visit of the page needs");
            Assert.That(_apiClient.HomePageGETCalls, Is.EqualTo(1));
            Assert.That(_apiClient.LastHomePageGETOrganizerId, Is.EqualTo(TestOrganizerId));
            Assert.That(cut.Find("[data-tab='home-page']").GetAttribute("aria-selected"), Is.EqualTo("true"));
            Assert.That(cut.FindAll("[data-home-page-tab]"), Has.Count.EqualTo(1));
            Assert.That(cut.FindAll("[data-profile-tab]"), Is.Empty, "the other tabs give way");
        });
    }

    [Test]
    public async Task HomePageTab_ShowsTheSettingsOfTheServer_InTheColumnOfTheTabs()
    {
        SetupDefaultProfile();
        _apiClient.HomePageResult = new HomePageSettingsResponse { SingleEventMode = true, NoEventText = "Sledujte web." };
        var cut = Render();

        await OpenHomePageTabAsync(cut);

        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("[data-profile-column] [data-home-page-tab] input[role='switch']").GetAttribute("aria-checked"), Is.EqualTo("true"));
            Assert.That(cut.Find("[data-home-page-tab] textarea").TextContent, Is.EqualTo("Sledujte web."));
        });
    }

    [TestCase("https://www.tabor.cz", false)]
    [TestCase(null, true)]
    public async Task HomePageTab_SaysTheLinkWaitsForTheWeb_OnlyWhenTheProfileHasNone(string? website, bool hint)
    {
        SetupDefaultProfile(new OrganizerProfileResponse { OrganizerId = TestOrganizerId, OrganizationName = "Tábor", ContactEmail = "info@tabor.cz", Website = website });
        var cut = Render();

        await OpenHomePageTabAsync(cut);

        Assert.That(cut.FindAll("[data-home-page-website-hint]"), Has.Count.EqualTo(hint ? 1 : 0));
    }

    [Test]
    public async Task HomePageTab_KeepsWhatWasTyped_WhileTheOrganizerVisitsAnotherTab()
    {
        SetupDefaultProfile();
        var cut = Render();
        await OpenHomePageTabAsync(cut);
        cut.Find("[data-home-page-tab] input[role='switch']").Change(true);
        cut.Find("[data-home-page-tab] textarea").Input("Rozepsaný text");

        await cut.InvokeAsync(() => cut.Find("[data-tab='profile']").Click());
        var whileAway = cut.Find("[data-home-page-tab]").ParentElement!.HasAttribute("hidden");
        await OpenHomePageTabAsync(cut);

        Assert.Multiple(() =>
        {
            Assert.That(whileAway, Is.True, "the tab is out of sight, not gone");
            Assert.That(cut.Find("[data-home-page-tab]").ParentElement!.HasAttribute("hidden"), Is.False);
            Assert.That(cut.Find("[data-home-page-tab] input[role='switch']").GetAttribute("aria-checked"), Is.EqualTo("true"));
            Assert.That(cut.Find("[data-home-page-tab] textarea").TextContent, Is.EqualTo("Rozepsaný text"));
            Assert.That(_apiClient.HomePageGETCalls, Is.EqualTo(1), "it is not loaded again over the draft");
        });
    }

    [Test]
    public async Task HomePageTab_FillingInTheWebInTheProfile_RemovesTheHint()
    {
        SetupDefaultProfile(new OrganizerProfileResponse { OrganizerId = TestOrganizerId, OrganizationName = "Tábor", ContactEmail = "info@tabor.cz", Website = null });
        _apiClient.OrganizersPUTResult = new UpdateOrganizerResponse { OrganizerId = TestOrganizerId, OrganizationName = "Tábor", ContactEmail = "info@tabor.cz" };
        var cut = Render();
        await OpenHomePageTabAsync(cut);
        var hintBefore = cut.FindAll("[data-home-page-website-hint]").Count;

        await cut.InvokeAsync(() => cut.Find("[data-tab='profile']").Click());
        _apiClient.OrganizersGETResult = new OrganizerProfileResponse { OrganizerId = TestOrganizerId, OrganizationName = "Tábor", ContactEmail = "info@tabor.cz", Website = "https://www.tabor.cz" };
        cut.Find("[data-save-profile]").Click();
        await OpenHomePageTabAsync(cut);

        Assert.That(hintBefore, Is.EqualTo(1));
        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[data-home-page-website-hint]"), Is.Empty));
    }

    // Saving the profile reads it again, and a real request takes time: the tabs must not give way to the skeleton for that time, or the tab Úvodní stránka is
    // destroyed with what is typed in it (the web of the profile is filled in another tab, which is what the hint of the tab asks for).
    [Test]
    public async Task HomePageTab_KeepsTheDraft_WhileTheProfileIsReadAgainAfterTheSave()
    {
        SetupDefaultProfile();
        var cut = Render();
        await OpenHomePageTabAsync(cut);
        cut.Find("[data-home-page-tab] input[role='switch']").Change(true);
        cut.Find("[data-home-page-tab] textarea").Input("Rozepsaný text");
        await cut.InvokeAsync(() => cut.Find("[data-tab='profile']").Click());
        var reading = new TaskCompletionSource();
        _apiClient.OrganizersGETGate = reading;

        cut.Find("[data-save-profile]").Click();
        var tabWhileReading = cut.FindAll("[data-home-page-tab]").Count;
        var columnWhileReading = cut.FindAll("[data-profile-column]").Count;
        reading.SetResult();
        cut.WaitForAssertion(() => Assert.That(cut.Find("[data-save-profile]").HasAttribute("disabled"), Is.False));
        await OpenHomePageTabAsync(cut);

        Assert.Multiple(() =>
        {
            Assert.That(tabWhileReading, Is.EqualTo(1), "the tab is not replaced by the skeleton while the profile is read again");
            Assert.That(columnWhileReading, Is.EqualTo(1));
            Assert.That(cut.Find("[data-home-page-tab] input[role='switch']").GetAttribute("aria-checked"), Is.EqualTo("true"));
            Assert.That(cut.Find("[data-home-page-tab] textarea").TextContent, Is.EqualTo("Rozepsaný text"));
            Assert.That(_apiClient.HomePageGETCalls, Is.EqualTo(1), "it is not loaded again over the draft");
        });
    }

    [Test]
    public async Task HomePageTab_Save_SendsTheSettings_ThroughItsOwnEndpoint_AndLeavesTheProfileAlone()
    {
        SetupDefaultProfile();
        var cut = Render();
        await OpenHomePageTabAsync(cut);

        cut.Find("[data-home-page-tab] input[role='switch']").Change(true);
        cut.Find("[data-home-page-tab] textarea").Input("Sledujte web.");
        cut.Find("[data-save-home-page]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(_apiClient.LastHomePagePUTOrganizerId, Is.EqualTo(TestOrganizerId));
            Assert.That(_apiClient.LastHomePagePUTRequest!.SingleEventMode, Is.True);
            Assert.That(_apiClient.LastHomePagePUTRequest.NoEventText, Is.EqualTo("Sledujte web."));
            Assert.That(_apiClient.LastOrganizersPUTRequest, Is.Null, "the profile is saved by its own button and its own request");
            Assert.That(_notificationService.LastSuccessMessage, Is.EqualTo("Nastavení úvodní stránky bylo uloženo."));
        });
    }

    // ============================================================
    // FAKE IMPLEMENTATIONS
    // ============================================================

    private class FakeApiClient : FakeTabormatApiClientBase
    {
        // Numbering of invoices (D-054): the card in the billing tab loads it on its own.
        public override Task<InvoiceNumberingResponse> GetInvoiceNumberingAsync(Guid organizerId, CancellationToken cancellationToken = default) =>
            Task.FromResult(new InvoiceNumberingResponse { Template = "{RRRR}{NNNN}", NextNumber = 1, Year = 2026 });

        // OrganizersGET
        public OrganizerProfileResponse OrganizersGETResult { get; set; } = new();
        public Exception? OrganizersGETException { get; set; }
        /// <summary>When set, the call completes only together with this task (the page keeps loading).</summary>
        public TaskCompletionSource? OrganizersGETGate { get; set; }
        public Guid? LastOrganizersGETOrganizerId { get; private set; }

        // OrganizersPUT
        public UpdateOrganizerResponse OrganizersPUTResult { get; set; } = new();
        public Exception? OrganizersPUTException { get; set; }
        /// <summary>When set, the call completes only together with this task (the page keeps loading).</summary>
        public TaskCompletionSource? OrganizersPUTGate { get; set; }
        public Guid? LastOrganizersPUTOrganizerId { get; private set; }
        public UpdateOrganizerRequest? LastOrganizersPUTRequest { get; private set; }

        // Billing
        public BillingInfoResponse BillingResult { get; set; } = new();
        public Exception? BillingException { get; set; }
        /// <summary>When set, the call completes only together with this task (the page keeps loading).</summary>
        public TaskCompletionSource? BillingGate { get; set; }
        public Guid? LastBillingOrganizerId { get; private set; }
        public UpdateBillingInfoRequest? LastBillingRequest { get; private set; }

        // The home page tab
        public HomePageSettingsResponse HomePageResult { get; set; } = new();
        public int HomePageGETCalls { get; private set; }
        public Guid? LastHomePageGETOrganizerId { get; private set; }
        public Guid? LastHomePagePUTOrganizerId { get; private set; }
        public HomePageSettingsRequest? LastHomePagePUTRequest { get; private set; }

        public override Task<HomePageSettingsResponse> GetOrganizerHomePageAsync(Guid organizerId, CancellationToken ct = default)
        {
            HomePageGETCalls++;
            LastHomePageGETOrganizerId = organizerId;
            return Task.FromResult(HomePageResult);
        }

        public override Task<HomePageSettingsResponse> UpdateOrganizerHomePageAsync(Guid organizerId, HomePageSettingsRequest body, CancellationToken ct = default)
        {
            LastHomePagePUTOrganizerId = organizerId;
            LastHomePagePUTRequest = body;
            return Task.FromResult(new HomePageSettingsResponse { SingleEventMode = body.SingleEventMode, NoEventText = body.NoEventText });
        }

        public override async Task<OrganizerProfileResponse> GetOrganizerProfileAsync(Guid organizerId, CancellationToken ct = default)
        {
            LastOrganizersGETOrganizerId = organizerId;
            if (OrganizersGETGate != null) await OrganizersGETGate.Task.WaitAsync(ct);
            if (OrganizersGETException != null) throw OrganizersGETException;
            return OrganizersGETResult;
        }

        public override async Task<UpdateOrganizerResponse> UpdateOrganizerProfileAsync(Guid organizerId, UpdateOrganizerRequest body, CancellationToken ct = default)
        {
            LastOrganizersPUTOrganizerId = organizerId;
            LastOrganizersPUTRequest = body;
            if (OrganizersPUTGate != null) await OrganizersPUTGate.Task.WaitAsync(ct);
            if (OrganizersPUTException != null) throw OrganizersPUTException;
            return OrganizersPUTResult;
        }

        public override async Task<BillingInfoResponse> UpdateBillingInfoAsync(Guid organizerId, UpdateBillingInfoRequest body, CancellationToken ct = default)
        {
            LastBillingOrganizerId = organizerId;
            LastBillingRequest = body;
            if (BillingGate != null) await BillingGate.Task.WaitAsync(ct);
            if (BillingException != null) throw BillingException;
            return BillingResult;
        }
    }

    // The admin who opens this page is sent to the administration by AdminReadOnlyGuard in AppShell (D-068):
    // AppShellTests.Admin_OnAnOrganizerProfilePage_GetsNoPage_AndIsSentToTheAdminOverview.
}
