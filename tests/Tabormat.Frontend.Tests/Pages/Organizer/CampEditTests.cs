using Bunit;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Components.Layout;
using Tabormat.Frontend.Pages.Organizer;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Store.Auth;
using Tabormat.Frontend.Store.CampEdit;
using Tabormat.Frontend.Store.CampForm;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;
using Fluxor;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Tabormat.Frontend.Tests.TestDoubles;

namespace Tabormat.Frontend.Tests.Pages.Organizer;

/// <summary>
/// The edit page around the camp form: loading (skeleton, error, retry), the wizard frame, what "Další", "Zpět", the
/// step list and "Uložit změny" do (validation, photo upload, saving with every step checked), deleting, and what the
/// page passes to the form (exemption, the current photo). The steps themselves:
/// Components/Organizer/CampForm/CampFormStepsTests.
/// </summary>
[TestFixture]
public class CampEditTests
{
    private BunitContext _ctx = null!;
    private FakeState<CampFormState> _campEditState = null!;
    private RecordingDispatcher _dispatcher = null!;
    private FakeNotificationService _notificationService = null!;
    private NoCustomFieldsApi _api = null!;
    private static readonly Guid TestCampId = Guid.NewGuid();
    private static readonly Guid ExistingPhotoId = Guid.NewGuid();
    private static readonly Guid TestOrganizerId = Guid.NewGuid();

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _campEditState = new FakeState<CampFormState>(new());
        _dispatcher = new RecordingDispatcher();
        _notificationService = new FakeNotificationService();
        _api = new NoCustomFieldsApi();

        // The page makes no API request of its own (no HttpClient registered): the exemption comes with AuthState. Only the
        // saved questions on the step „Přihláška“ load themselves.
        _ctx.Services.AddSingleton<ITabormatApiClient>(_api);
        _ctx.Services.AddSingleton<IApiErrorHandler>(new ApiErrorHandler(_notificationService));
        _ctx.Services.AddSingleton<IState<CampFormState>>(_campEditState);
        _ctx.Services.AddSingleton<IDispatcher>(_dispatcher);
        _ctx.Services.AddSingleton<INotificationService>(_notificationService);
        _ctx.Services.AddSingleton<IActionSubscriber>(new FakeActionSubscriber());
        _ctx.Services.AddSingleton(new ApiUrlProvider("http://localhost:5269"));
        _ctx.Services.AddSingleton<IInstanceFeatures>(new FakeInstanceFeatures());
        // The registration schedule is checked against now (B-014).
        _ctx.Services.AddSingleton<TimeProvider>(TestClock.InPrague());

        var authState = new FakeState<AuthState>(new());
        authState.SetState(new AuthState { OrganizerId = TestOrganizerId });
        _ctx.Services.AddSingleton<IState<AuthState>>(authState);
        // A refused "Uložit změny" from an earlier step moves the focus to the first invalid field (B-090).
        _ctx.JSInterop.SetupVoid("Tabormat.focusFirstInvalid", _ => true).SetVoidResult();
        // The guard of unsaved changes (NavigationLock) talks to JS; its calls are not under test here.
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
    }

    [TearDown]
    public void TearDown()
    {
        _ctx.Dispose();
    }

    private IRenderedComponent<CampEdit> Render()
    {
        return _ctx.Render<CampEdit>(p =>
            p.Add(x => x.CampId, TestCampId));
    }

    private CampFormState LoadedState(Action<CampFormState>? customize = null)
    {
        var state = new CampFormState
        {
            CampId = TestCampId,
            IsLoading = false,
            Name = "Letní tábor 2024",
            Description = "Popis tábora",
            WebsiteUrl = "https://tabor.cz",
            PhotoUrl = "https://tabor.cz/photo.jpg",
            Media = new CampMediaResponse { Photos = [new CampPhotoResponse { Id = ExistingPhotoId, Url = "https://tabor.cz/photo.jpg", IsCover = true }] },
            StartDate = new DateOnly(2025, 7, 1),
            EndDate = new DateOnly(2025, 7, 14),
            Location = "Sázava",
            Capacity = 30,
            MinAge = 6,
            MaxAge = 15,
            Price = 5000m,
            Currency = "CZK"
        };
        return state;
    }

    // ============================================================
    // INITIALIZATION
    // ============================================================

    [Test]
    public void OnInit_DispatchesResetCampEditAction()
    {
        Render();

        Assert.That(_dispatcher.DispatchedActions, Has.Some.TypeOf<ResetCampFormAction>());
    }

    [Test]
    public void OnInit_DispatchesLoadCampEditAction()
    {
        Render();

        var loadAction = _dispatcher.DispatchedActions.OfType<LoadCampEditAction>().FirstOrDefault();
        Assert.That(loadAction, Is.Not.Null);
        Assert.That(loadAction!.CampId, Is.EqualTo(TestCampId));
    }

    // ============================================================
    // LOADING STATE
    // ============================================================

    [Test]
    public void ShowsLoadingSkeleton_WhenLoading()
    {
        _campEditState.SetState(new CampFormState { IsLoading = true });
        var cut = Render();

        Assert.That(cut.FindAll("[role='status'][aria-label='Načítání']"), Is.Not.Empty);
    }

    [Test]
    public void HidesLoadingSkeleton_WhenNotLoading()
    {
        _campEditState.SetState(LoadedState());
        var cut = Render();

        Assert.That(cut.FindAll("[role='status'][aria-label='Načítání']"), Is.Empty);
    }

    // The state the store really reaches when the GET fails: LoadCampEditAction (which already records the CampId)
    // followed by LoadCampEditFailureAction.
    private static CampFormState FailedLoadState() =>
        CampEditReducers.ReduceLoadCampEditFailureAction(
            CampEditReducers.ReduceLoadCampEditAction(new CampFormState(), new LoadCampEditAction(TestCampId)),
            new LoadCampEditFailureAction("Nepodařilo se načíst tábor."));

    [Test]
    public void LoadFailure_ShowsErrorStateInsteadOfAnEmptyForm()
    {
        _campEditState.SetState(FailedLoadState());
        var cut = Render();

        Assert.That(cut.Find("[data-error-state]").TextContent, Does.Contain("Nepodařilo se načíst tábor."));
        Assert.That(cut.FindComponents<WizardLayout>(), Is.Empty);
        Assert.That(cut.Markup, Does.Not.Contain("Smazat tábor"));
    }

    [Test]
    public void SaveFailure_KeepsTheFormWithItsInlineError()
    {
        var loaded = CampEditReducers.ReduceLoadCampEditSuccessAction(
            CampEditReducers.ReduceLoadCampEditAction(new CampFormState(), new LoadCampEditAction(TestCampId)),
            new LoadCampEditSuccessAction(new CampDetailResponse
            {
                Id = TestCampId,
                Name = "Letní tábor 2027",
                StartDate = new DateTime(2027, 7, 1),
                EndDate = new DateTime(2027, 7, 14),
                Capacity = 30
            }));
        _campEditState.SetState(CampEditReducers.ReduceUpdateCampFailureAction(
            CampEditReducers.ReduceUpdateCampAction(loaded), new UpdateCampFailureAction(TestCampId, "Uložení se nezdařilo.")));
        var cut = Render();

        Assert.That(cut.FindComponents<WizardLayout>(), Has.Count.EqualTo(1));
        Assert.That(cut.FindAll("[data-error-state]"), Is.Empty);
        Assert.That(cut.Find("[role='alert']").TextContent, Does.Contain("Uložení se nezdařilo."));
    }

    [Test]
    public void LoadFailure_RetryDispatchesTheLoadAgain()
    {
        _campEditState.SetState(FailedLoadState());
        var cut = Render();
        var loadsBefore = _dispatcher.DispatchedActions.OfType<LoadCampEditAction>().Count();

        cut.Find("[data-error-state] [data-retry-button]").Click();

        Assert.That(_dispatcher.DispatchedActions.OfType<LoadCampEditAction>().Count(), Is.EqualTo(loadsBefore + 1));
    }

    // ============================================================
    // RENDERING & STRUCTURE (Step 0)
    // ============================================================

    [Test]
    public void RendersPageTitle()
    {
        _campEditState.SetState(LoadedState());
        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("Upravit: Letní tábor 2024"));
    }

    [Test]
    public void RendersWizardSteps_InSidebar()
    {
        _campEditState.SetState(LoadedState());
        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("Základní info"));
        Assert.That(cut.Markup, Does.Contain("Termíny a logistika"));
        Assert.That(cut.Markup, Does.Contain("Publikum a kapacita"));
        Assert.That(cut.Markup, Does.Contain("Přihláška"));
        Assert.That(cut.Markup, Does.Contain("Cena"));
    }

    [Test]
    public void FirstStep_IsActiveByDefault()
    {
        _campEditState.SetState(LoadedState());
        var cut = Render();

        var activeStep = cut.Find("[aria-current='step']");
        Assert.That(activeStep.TextContent, Does.Contain("Základní info"));
    }

    // ============================================================
    // PHOTO (the page passes the loaded photo to the form)
    // ============================================================

    [Test]
    public async Task Gallery_UsesLoadedPhotosEvenWhenTheResetFormRenderedFirst()
    {
        _campEditState.SetState(new CampFormState());
        var cut = Render();
        await cut.InvokeAsync(() => _campEditState.SetState(new CampFormState { CampId = TestCampId, IsLoading = true }));
        await cut.InvokeAsync(() => _campEditState.SetState(LoadedState()));
        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[data-gallery-photo]"), Has.Count.EqualTo(1)));
    }

    [Test]
    public void Step1_PhotoUpload_ShowsExistingPhoto()
    {
        _campEditState.SetState(LoadedState());
        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("Fotky tábora"));
        Assert.That(cut.Markup, Does.Contain("https://tabor.cz/photo.jpg"));
    }

    [Test]
    public void Step1_PhotoUpload_NoExistingPhoto_WhenPhotoUrlNull()
    {
        _campEditState.SetState(LoadedState() with { PhotoUrl = null, Media = null });
        var cut = Render();

        Assert.That(cut.Markup, Does.Not.Contain("data-gallery-photo"));
    }

    // ============================================================
    // NAME VALIDATION (Step 0)
    // ============================================================

    [Test]
    public void Step1_NameEmpty_ValidationError()
    {
        _campEditState.SetState(LoadedState() with { Name = "" });
        var cut = Render();

        var nextBtn = cut.FindAll("button").First(b => b.TextContent.Trim() == "Další");
        nextBtn.Click();

        var errorAction = _dispatcher.DispatchedActions.OfType<SetValidationErrorsAction>().FirstOrDefault();
        Assert.That(errorAction, Is.Not.Null);
        Assert.That(errorAction!.Errors, Does.ContainKey("Name"));
        Assert.That(errorAction.Errors["Name"], Does.Contain("povinný"));
    }

    [Test]
    public void Step1_NameTooShort_ValidationError()
    {
        _campEditState.SetState(LoadedState() with { Name = "A" });
        var cut = Render();

        var nextBtn = cut.FindAll("button").First(b => b.TextContent.Trim() == "Další");
        nextBtn.Click();

        var errorAction = _dispatcher.DispatchedActions.OfType<SetValidationErrorsAction>().FirstOrDefault();
        Assert.That(errorAction, Is.Not.Null);
        Assert.That(errorAction!.Errors["Name"], Does.Contain("alespoň 2"));
    }

    [Test]
    public void Step1_NameTooLong_ValidationError()
    {
        _campEditState.SetState(LoadedState() with { Name = new string('A', 121) });
        var cut = Render();

        var nextBtn = cut.FindAll("button").First(b => b.TextContent.Trim() == "Další");
        nextBtn.Click();

        var errorAction = _dispatcher.DispatchedActions.OfType<SetValidationErrorsAction>().FirstOrDefault();
        Assert.That(errorAction, Is.Not.Null);
        Assert.That(errorAction!.Errors["Name"], Does.Contain("120"));
    }

    [Test]
    public void Step1_NameValid_NoError()
    {
        _campEditState.SetState(LoadedState());
        var cut = Render();

        var nextBtn = cut.FindAll("button").First(b => b.TextContent.Trim() == "Další");
        nextBtn.Click();

        var errorAction = _dispatcher.DispatchedActions.OfType<SetValidationErrorsAction>().FirstOrDefault();
        Assert.That(errorAction, Is.Null);
    }

    // ============================================================
    // URL VALIDATION (Step 0)
    // ============================================================

    [Test]
    public void Step1_InvalidUrl_ValidationError()
    {
        _campEditState.SetState(LoadedState() with { WebsiteUrl = "not-a-url" });
        var cut = Render();

        var nextBtn = cut.FindAll("button").First(b => b.TextContent.Trim() == "Další");
        nextBtn.Click();

        var errorAction = _dispatcher.DispatchedActions.OfType<SetValidationErrorsAction>().FirstOrDefault();
        Assert.That(errorAction, Is.Not.Null);
        Assert.That(errorAction!.Errors, Does.ContainKey("WebsiteUrl"));
    }

    [Test]
    public void Step1_EmptyUrl_NoError()
    {
        _campEditState.SetState(LoadedState() with { WebsiteUrl = null });
        var cut = Render();

        var nextBtn = cut.FindAll("button").First(b => b.TextContent.Trim() == "Další");
        nextBtn.Click();

        var errorAction = _dispatcher.DispatchedActions.OfType<SetValidationErrorsAction>().FirstOrDefault();
        Assert.That(errorAction, Is.Null);
    }

    // ============================================================
    // NAVIGATION (Step 0)
    // ============================================================

    [Test]
    public void Step1_NextValid_DispatchesNextStepAction()
    {
        _campEditState.SetState(LoadedState());
        var cut = Render();

        var nextBtn = cut.FindAll("button").First(b => b.TextContent.Trim() == "Další");
        nextBtn.Click();

        Assert.That(_dispatcher.DispatchedActions, Has.Some.TypeOf<CampFormNextStepAction>());
    }

    [Test]
    public void Step1_NextWithNewPhoto_RefreshesOnlyPhotoUrl_NotTheWholeForm()
    {
        // The organizer renamed the camp (unsaved) and picked a new photo: reloading the whole camp after the
        // upload would silently put the old name back into the form.
        _campEditState.SetState(LoadedState() with { Name = "Letní tábor 2026 – nový název" });
        var cut = Render();
        BrowserFiles.SelectInto(cut, "input[type='file']", new FakeBrowserFile("foto.jpg", "image/jpeg", 3));
        _dispatcher.DispatchedActions.Clear();

        cut.FindAll("button").First(b => b.TextContent.Trim() == "Další").Click();

        cut.WaitForAssertion(() => Assert.That(_dispatcher.DispatchedActions, Has.Some.TypeOf<CampFormNextStepAction>()));
        Assert.That(_dispatcher.DispatchedActions.OfType<RefreshCampEditPhotoAction>().Single().CampId, Is.EqualTo(TestCampId));
        Assert.That(_dispatcher.DispatchedActions, Has.None.TypeOf<LoadCampEditAction>());
    }

    // A refused photo (D-057, D-072: not decodable, a giant canvas) is the photo field's error, so the wizard focuses the field.
    // It is dropped: the next "Další" goes on with the current photo; before, every "Další" sent the same file again and
    // the organizer could not leave the step without picking another photo.
    [Test]
    public void Step1_RefusedPhoto_IsTheFieldsError_AndTheNextNextGoesOnWithoutSendingItAgain()
    {
        const string refusal = "Obrázek je příliš velký (16320 × 12240 px). Nahrajte obrázek nejvýš 12 000 px na delší straně a nejvýš 50 Mpx.";
        _api.Refusal = refusal;
        _campEditState.SetState(LoadedState());
        var cut = Render();
        BrowserFiles.SelectInto(cut, "input[type='file']", new FakeBrowserFile("IMG_0001.jpg", "image/jpeg", 3));

        cut.FindAll("button").First(b => b.TextContent.Trim() == "Další").Click();

        cut.WaitForAssertion(() => Assert.That(cut.Find("[data-upload-error]").TextContent.Trim(), Is.EqualTo(refusal)));
        Assert.Multiple(() =>
        {
            Assert.That(cut.Find("input[type='file']").GetAttribute("aria-invalid"), Is.EqualTo("true"));
            Assert.That(_dispatcher.DispatchedActions, Has.None.TypeOf<CampFormNextStepAction>());
        });

        cut.FindAll("button").First(b => b.TextContent.Trim() == "Další").Click();

        cut.WaitForAssertion(() => Assert.That(_dispatcher.DispatchedActions, Has.Some.TypeOf<CampFormNextStepAction>()));
        Assert.Multiple(() =>
        {
            Assert.That(_api.Uploads, Is.EqualTo(1), "the refused photo is not sent again");
            Assert.That(cut.FindAll("[data-upload-error]"), Is.Empty, "the step was left: its error is gone");
        });
    }

    [Test]
    public void Step1_ExplicitRetryAfterARefusal_UploadsOnlyTheFailedPhoto()
    {
        _api.Refusal = "Obrázek se nepodařilo načíst.";
        _campEditState.SetState(LoadedState());
        var cut = Render();
        BrowserFiles.SelectInto(cut, "input[type='file']", new FakeBrowserFile("rozbita.jpg", "image/jpeg", 3));
        cut.FindAll("button").First(b => b.TextContent.Trim() == "Další").Click();
        cut.WaitForElement("[data-upload-error]");

        _api.Refusal = null;
        cut.FindAll("button").Single(b => b.TextContent.Trim() == "Zkusit znovu").Click();
        Assert.That(_api.Uploads, Is.EqualTo(2));

        Assert.That(cut.FindAll("[data-upload-error]"), Is.Empty);
    }

    [Test]
    public void Step4_WhileSubmitting_NextIsDisabled_AndClickDoesNotSaveAgain()
    {
        _campEditState.SetState(LoadedState() with { CurrentStep = CampFormStep.Pricing, IsSubmitting = true });
        var cut = Render();
        _dispatcher.DispatchedActions.Clear();

        var submit = cut.FindAll("button").First(b => b.TextContent.Contains("Uložit změny"));
        Assert.That(submit.HasAttribute("disabled"), Is.True);
        submit.Click();

        Assert.That(_dispatcher.DispatchedActions, Has.None.TypeOf<UpdateCampAction>());
    }

    [Test]
    public void Step1_NextInvalid_BlocksNavigation()
    {
        _campEditState.SetState(LoadedState() with { Name = "" });
        var cut = Render();

        var nextBtn = cut.FindAll("button").First(b => b.TextContent.Trim() == "Další");
        nextBtn.Click();

        Assert.That(_dispatcher.DispatchedActions, Has.None.TypeOf<CampFormNextStepAction>());
    }

    [Test]
    public void Step1_BackNotShown_OnFirstStep()
    {
        _campEditState.SetState(LoadedState());
        var cut = Render();

        var backBtns = cut.FindAll("button").Where(b => b.TextContent.Trim() == "Zpět").ToList();
        Assert.That(backBtns, Is.Empty);
    }

    [Test]
    public void Step1_NextButtonText_IsDalsi()
    {
        _campEditState.SetState(LoadedState());
        var cut = Render();

        var nextBtn = cut.FindAll("button").FirstOrDefault(b => b.TextContent.Trim() == "Další");
        Assert.That(nextBtn, Is.Not.Null);
    }

    // ============================================================
    // STEP CLICK NAVIGATION
    // ============================================================

    // Regression: in the edit the steps after the current one could not be opened, changing the price took three
    // "Další" clicks.
    [Test]
    public void StepClick_FutureStep_ValidCurrentStep_OpensIt()
    {
        _campEditState.SetState(LoadedState());
        var cut = Render();

        cut.FindAll("aside [data-wizard-step-forward]").Single(b => b.TextContent.Contains("Cena")).Click();

        var setStep = _dispatcher.DispatchedActions.OfType<SetCampFormStepAction>().Single();
        Assert.That(setStep.Step, Is.EqualTo(CampFormStep.Pricing));
    }

    [Test]
    public void StepClick_FutureStep_InvalidCurrentStep_StaysAndShowsErrors()
    {
        _campEditState.SetState(LoadedState() with { Name = "" });
        var cut = Render();

        cut.FindAll("aside [data-wizard-step-forward]").Single(b => b.TextContent.Contains("Cena")).Click();

        Assert.That(_dispatcher.DispatchedActions, Has.None.TypeOf<SetCampFormStepAction>());
        var errors = _dispatcher.DispatchedActions.OfType<SetValidationErrorsAction>().Single();
        Assert.That(errors.Errors.Keys, Does.Contain("Name"));
    }

    [Test]
    public void Save_WithAnInvalidSkippedStep_OpensThatStepInsteadOfSaving()
    {
        _campEditState.SetState(LoadedState() with { CurrentStep = CampFormStep.Pricing, Location = "" });
        var cut = Render();

        cut.FindAll("button").First(b => b.TextContent.Contains("Uložit změny")).Click();

        Assert.That(_dispatcher.DispatchedActions, Has.None.TypeOf<UpdateCampAction>());
        Assert.That(_dispatcher.DispatchedActions.OfType<SetCampFormStepAction>().Single().Step, Is.EqualTo(1));
        Assert.That(_dispatcher.DispatchedActions.OfType<SetValidationErrorsAction>().Last().Errors.Keys, Does.Contain("Location"));
    }

    [Test]
    public void Edit_NamesTheCamp_AndHidesTheCompletionPercentage()
    {
        _campEditState.SetState(LoadedState() with { CurrentStep = 2 });
        var cut = Render();

        Assert.That(cut.Find("aside h2").TextContent, Is.EqualTo("Upravit: Letní tábor 2024"));
        Assert.That(cut.Find("[data-edit-camp-name]").TextContent.Trim(), Is.EqualTo("Upravit: Letní tábor 2024"));
        Assert.That(cut.FindAll("[data-wizard-progress]"), Is.Empty);
    }

    [Test]
    public void StepClick_PreviousStep_DispatchesSetStepAction()
    {
        _campEditState.SetState(LoadedState() with { CurrentStep = 2 });
        var cut = Render();

        _dispatcher.DispatchedActions.Clear();

        cut.FindAll("button").First(b => b.TextContent.Contains("Základní info")).Click();

        Assert.That(_dispatcher.DispatchedActions.OfType<SetCampFormStepAction>().Single(), Is.EqualTo(new SetCampFormStepAction(0)));
    }

    // ============================================================
    // STEP 2: Navigation
    // ============================================================

    [Test]
    public void Step2_BackButton_Shown()
    {
        _campEditState.SetState(LoadedState() with { CurrentStep = 1 });
        var cut = Render();

        var backBtns = cut.FindAll("button").Where(b => b.TextContent.Trim() == "Zpět").ToList();
        Assert.That(backBtns, Is.Not.Empty);
    }

    [Test]
    public void Step2_BackButton_DispatchesPreviousStepAction()
    {
        _campEditState.SetState(LoadedState() with { CurrentStep = 1 });
        var cut = Render();

        var backBtn = cut.FindAll("button").First(b => b.TextContent.Trim() == "Zpět");
        backBtn.Click();

        Assert.That(_dispatcher.DispatchedActions, Has.Some.TypeOf<CampFormPreviousStepAction>());
    }

    // ============================================================
    // STEP 2: Date Validation
    // ============================================================

    [Test]
    public void Step2_StartDateEmpty_ValidationError()
    {
        _campEditState.SetState(LoadedState() with { CurrentStep = 1, StartDate = null });
        var cut = Render();

        var nextBtn = cut.FindAll("button").First(b => b.TextContent.Trim() == "Další");
        nextBtn.Click();

        var errorAction = _dispatcher.DispatchedActions.OfType<SetValidationErrorsAction>().FirstOrDefault();
        Assert.That(errorAction, Is.Not.Null);
        Assert.That(errorAction!.Errors, Does.ContainKey("StartDate"));
    }

    [Test]
    public void Step2_EndDateEmpty_ValidationError()
    {
        _campEditState.SetState(LoadedState() with { CurrentStep = 1, EndDate = null });
        var cut = Render();

        var nextBtn = cut.FindAll("button").First(b => b.TextContent.Trim() == "Další");
        nextBtn.Click();

        var errorAction = _dispatcher.DispatchedActions.OfType<SetValidationErrorsAction>().FirstOrDefault();
        Assert.That(errorAction, Is.Not.Null);
        Assert.That(errorAction!.Errors, Does.ContainKey("EndDate"));
    }

    [Test]
    public void Step2_EndDateBeforeStart_ValidationError()
    {
        _campEditState.SetState(LoadedState() with
        {
            CurrentStep = 1,
            StartDate = new DateOnly(2025, 7, 14),
            EndDate = new DateOnly(2025, 7, 1)
        });
        var cut = Render();

        var nextBtn = cut.FindAll("button").First(b => b.TextContent.Trim() == "Další");
        nextBtn.Click();

        var errorAction = _dispatcher.DispatchedActions.OfType<SetValidationErrorsAction>().FirstOrDefault();
        Assert.That(errorAction, Is.Not.Null);
        Assert.That(errorAction!.Errors, Does.ContainKey("EndDate"));
        Assert.That(errorAction.Errors["EndDate"], Is.EqualTo("Datum ukončení nesmí být před datem zahájení"));
    }

    // D-051: an event can be changed to a one-day event (end = start).
    [Test]
    public void Step2_EndDateEqualsStart_Advances()
    {
        _campEditState.SetState(LoadedState() with
        {
            CurrentStep = 1,
            StartDate = new DateOnly(2025, 7, 14),
            EndDate = new DateOnly(2025, 7, 14)
        });
        var cut = Render();

        var nextBtn = cut.FindAll("button").First(b => b.TextContent.Trim() == "Další");
        nextBtn.Click();

        Assert.That(_dispatcher.DispatchedActions.OfType<SetValidationErrorsAction>(), Is.Empty);
        Assert.That(_dispatcher.DispatchedActions, Has.Some.TypeOf<CampFormNextStepAction>());
    }

    [Test]
    public void Step2_LocationEmpty_ValidationError()
    {
        _campEditState.SetState(LoadedState() with { CurrentStep = 1, Location = null });
        var cut = Render();

        var nextBtn = cut.FindAll("button").First(b => b.TextContent.Trim() == "Další");
        nextBtn.Click();

        var errorAction = _dispatcher.DispatchedActions.OfType<SetValidationErrorsAction>().FirstOrDefault();
        Assert.That(errorAction, Is.Not.Null);
        Assert.That(errorAction!.Errors, Does.ContainKey("Location"));
    }

    // ============================================================
    // STEP 3: Capacity Validation
    // ============================================================

    [Test]
    public void Step3_CapacityNull_ValidationError()
    {
        _campEditState.SetState(LoadedState() with { CurrentStep = 2, Capacity = null });
        var cut = Render();

        var nextBtn = cut.FindAll("button").First(b => b.TextContent.Trim() == "Další");
        nextBtn.Click();

        var errorAction = _dispatcher.DispatchedActions.OfType<SetValidationErrorsAction>().FirstOrDefault();
        Assert.That(errorAction, Is.Not.Null);
        Assert.That(errorAction!.Errors, Does.ContainKey("Capacity"));
    }

    [Test]
    public void Step3_CapacityZero_ValidationError()
    {
        _campEditState.SetState(LoadedState() with { CurrentStep = 2, Capacity = 0 });
        var cut = Render();

        var nextBtn = cut.FindAll("button").First(b => b.TextContent.Trim() == "Další");
        nextBtn.Click();

        var errorAction = _dispatcher.DispatchedActions.OfType<SetValidationErrorsAction>().FirstOrDefault();
        Assert.That(errorAction, Is.Not.Null);
        Assert.That(errorAction!.Errors, Does.ContainKey("Capacity"));
    }

    [Test]
    public void Step3_MinAgeGreaterThanMaxAge_ValidationError()
    {
        _campEditState.SetState(LoadedState() with { CurrentStep = 2, MinAge = 15, MaxAge = 6 });
        var cut = Render();

        var nextBtn = cut.FindAll("button").First(b => b.TextContent.Trim() == "Další");
        nextBtn.Click();

        var errorAction = _dispatcher.DispatchedActions.OfType<SetValidationErrorsAction>().FirstOrDefault();
        Assert.That(errorAction, Is.Not.Null);
        Assert.That(errorAction!.Errors, Does.ContainKey("MinAge"));
    }

    [Test]
    public void Step3_MinAgeEqualsMaxAge_NoError()
    {
        _campEditState.SetState(LoadedState() with { CurrentStep = 2, MinAge = 10, MaxAge = 10 });
        var cut = Render();

        var nextBtn = cut.FindAll("button").First(b => b.TextContent.Trim() == "Další");
        nextBtn.Click();

        var errorAction = _dispatcher.DispatchedActions.OfType<SetValidationErrorsAction>().FirstOrDefault();
        Assert.That(errorAction, Is.Null);
    }

    // ============================================================
    // STEP 4: Currency and exemption
    // ============================================================

    // B-014: the schedule of this camp already ran (both times passed). Saving sends it back unchanged and must not stop
    // on it; moving the opening to another past time is refused at its field on the dates step.
    [Test]
    public void Save_WithThePassedScheduleKeptAsLoaded_Saves()
    {
        var from = new DateTime(2025, 5, 1, 6, 0, 0, DateTimeKind.Utc);
        var to = new DateTime(2025, 6, 30, 20, 0, 0, DateTimeKind.Utc);
        _campEditState.SetState(LoadedState() with
        {
            CurrentStep = CampFormStep.Pricing,
            RegistrationOpenFrom = from, RegistrationOpenTo = to,
            LoadedRegistrationOpenFrom = from, LoadedRegistrationOpenTo = to
        });
        var cut = Render();
        _dispatcher.DispatchedActions.Clear();

        cut.FindAll("button").First(b => b.TextContent.Contains("Uložit změny")).Click();

        Assert.That(_dispatcher.DispatchedActions.OfType<SetValidationErrorsAction>(), Is.Empty);
        Assert.That(_dispatcher.DispatchedActions.OfType<UpdateCampAction>().Single(), Is.EqualTo(new UpdateCampAction(TestCampId)));
    }

    [Test]
    public void Save_WithAnOpeningMovedIntoThePast_OpensTheDatesStepWithTheError()
    {
        var from = new DateTime(2025, 5, 1, 6, 0, 0, DateTimeKind.Utc);
        _campEditState.SetState(LoadedState() with
        {
            CurrentStep = CampFormStep.Pricing,
            RegistrationOpenFrom = from.AddDays(1),
            LoadedRegistrationOpenFrom = from
        });
        var cut = Render();
        _dispatcher.DispatchedActions.Clear();

        cut.FindAll("button").First(b => b.TextContent.Contains("Uložit změny")).Click();

        Assert.That(_dispatcher.DispatchedActions.OfType<SetCampFormStepAction>().Single().Step, Is.EqualTo(1));
        Assert.That(_dispatcher.DispatchedActions.OfType<SetValidationErrorsAction>().Single().Errors,
            Is.EqualTo(new Dictionary<string, string> { ["RegistrationOpenFrom"] = "Otevření registrace nesmí být v minulosti." }));
        Assert.That(_dispatcher.DispatchedActions.OfType<UpdateCampAction>(), Is.Empty);
    }

    // Only CZK is supported: there is no currency choice and an empty currency in the state is not validated.
    [Test]
    public void Step4_HasNoCurrencyChoice_AndSavesWithoutCurrencyValidation()
    {
        _campEditState.SetState(LoadedState() with { CurrentStep = CampFormStep.Pricing, Currency = "" });
        var cut = Render();
        _dispatcher.DispatchedActions.Clear();

        Assert.That(cut.FindAll("select"), Is.Empty);
        Assert.That(cut.Markup, Does.Not.Contain("Měna"));

        cut.FindAll("button").First(b => b.TextContent.Contains("Uložit změny")).Click();

        Assert.That(_dispatcher.DispatchedActions.OfType<SetValidationErrorsAction>(), Is.Empty);
        Assert.That(_dispatcher.DispatchedActions.OfType<UpdateCampAction>().Single(), Is.EqualTo(new UpdateCampAction(TestCampId)));
    }

    // B-027: the edit used to show a subscription notice to every non-exempt organizer, also with the camp's registration
    // open or its subscription paid (the form had neither state). It asks the server for the camp's readiness.
    [Test]
    public void Opening_LoadsTheReadinessOfTheEditedCamp()
    {
        Render();

        var load = _dispatcher.DispatchedActions.OfType<LoadCampFormReadinessAction>().Single();
        Assert.That(load, Is.EqualTo(new LoadCampFormReadinessAction(TestCampId, null)));
        Assert.That(_dispatcher.DispatchedActions.IndexOf(load),
            Is.GreaterThan(_dispatcher.DispatchedActions.FindIndex(a => a is LoadCampEditAction)), "after the load sets the camp");
    }

    [Test]
    public void Step4_RegistrationOpen_ShowsNoNotice()
    {
        _campEditState.SetState(LoadedState() with
        {
            CurrentStep = CampFormStep.Pricing,
            Readiness = new RegistrationReadinessResponse
            {
                IsRegistrationOpen = true,
                Conditions = [new() { Condition = RegistrationCondition.PrivacyPolicy, IsMet = false, Message = "Vyplňte zásady ochrany osobních údajů." }]
            }
        });
        var cut = Render();

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-before-opening]"), Is.Empty);
            Assert.That(cut.Markup, Does.Contain("Upravte cenu tábora"));
        });
    }

    // ============================================================
    // STEP 4: Price Validation
    // ============================================================

    [Test]
    public void Step4_PriceNull_ValidationError()
    {
        _campEditState.SetState(LoadedState() with { CurrentStep = CampFormStep.Pricing, Price = null });
        var cut = Render();

        var submitBtn = cut.FindAll("button").First(b => b.TextContent.Contains("Uložit změny"));
        submitBtn.Click();

        var errorAction = _dispatcher.DispatchedActions.OfType<SetValidationErrorsAction>().FirstOrDefault();
        Assert.That(errorAction, Is.Not.Null);
        Assert.That(errorAction!.Errors, Does.ContainKey("Price"));
    }

    // O24 / D-045: a camp can be changed to free (0 Kč) – the API accepts price 0, only the form refused it.
    [Test]
    public void Step4_PriceZero_IsAFreeEvent_AndSaves()
    {
        _campEditState.SetState(LoadedState() with { CurrentStep = CampFormStep.Pricing, Price = 0 });
        var cut = Render();

        var submitBtn = cut.FindAll("button").First(b => b.TextContent.Contains("Uložit změny"));
        submitBtn.Click();

        Assert.That(_dispatcher.DispatchedActions.OfType<SetValidationErrorsAction>(), Is.Empty);
        Assert.That(_dispatcher.DispatchedActions, Has.Some.TypeOf<UpdateCampAction>());
    }

    [Test]
    public void Step4_PriceNegative_ValidationError()
    {
        _campEditState.SetState(LoadedState() with { CurrentStep = CampFormStep.Pricing, Price = -1 });
        var cut = Render();

        var submitBtn = cut.FindAll("button").First(b => b.TextContent.Contains("Uložit změny"));
        submitBtn.Click();

        var errorAction = _dispatcher.DispatchedActions.OfType<SetValidationErrorsAction>().FirstOrDefault();
        Assert.That(errorAction!.Errors["Price"], Is.EqualTo("Cena nesmí být záporná"));
    }

    // ============================================================
    // SUBMIT (Step 4)
    // ============================================================

    // B-090: fixing the name meant clicking through to the last step to save. Every earlier step has its own
    // "Uložit změny" (a secondary button next to Další) with the same check of every step as the last one.
    [TestCase(0)]
    [TestCase(1)]
    [TestCase(2)]
    public void EarlierStep_SavesWithoutGoingToTheLastStep(int step)
    {
        _campEditState.SetState(LoadedState() with { CurrentStep = step });
        var cut = Render();
        _dispatcher.DispatchedActions.Clear();

        var save = cut.Find("[data-save-any-step]");
        Assert.That(save.TextContent.Trim(), Is.EqualTo("Uložit změny"));
        save.Click();

        Assert.That(_dispatcher.DispatchedActions.OfType<UpdateCampAction>().Single(), Is.EqualTo(new UpdateCampAction(TestCampId)));
        Assert.That(_dispatcher.DispatchedActions.OfType<SetValidationErrorsAction>(), Is.Empty);
    }

    // The last step's primary button is "Uložit změny" already: no second one there (e2e finds it by its exact name).
    [Test]
    public void LastStep_HasOnlyThePrimarySave()
    {
        _campEditState.SetState(LoadedState() with { CurrentStep = CampFormStep.Pricing });
        var cut = Render();

        Assert.That(cut.FindAll("[data-save-any-step]"), Is.Empty);
        Assert.That(cut.FindAll("button").Count(b => b.TextContent.Trim() == "Uložit změny"), Is.EqualTo(1));
    }

    // An invalid other step is opened with its errors and its first invalid field takes the focus, as with the last step.
    [Test]
    public void EarlierStep_SaveWithAnInvalidOtherStep_OpensThatStepAndFocusesTheField()
    {
        _campEditState.SetState(LoadedState() with { CurrentStep = 0, Location = "" });
        var cut = Render();
        _dispatcher.DispatchedActions.Clear();

        cut.Find("[data-save-any-step]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(_dispatcher.DispatchedActions, Has.None.TypeOf<UpdateCampAction>());
            Assert.That(_dispatcher.DispatchedActions.OfType<SetCampFormStepAction>().Single().Step, Is.EqualTo(1));
            Assert.That(_dispatcher.DispatchedActions.OfType<SetValidationErrorsAction>().Last().Errors.Keys, Does.Contain("Location"));
            var focus = _ctx.JSInterop.Invocations.Single(i => i.Identifier == "Tabormat.focusFirstInvalid");
            Assert.That(focus.Arguments[0], Is.InstanceOf<ElementReference>());
        });
    }

    // The current step is checked first (with the photo upload of the first step, as "Další" does).
    [Test]
    public void EarlierStep_SaveWithAnInvalidCurrentStep_StaysOnIt()
    {
        _campEditState.SetState(LoadedState() with { CurrentStep = 0, Name = "" });
        var cut = Render();
        _dispatcher.DispatchedActions.Clear();

        cut.Find("[data-save-any-step]").Click();

        Assert.Multiple(() =>
        {
            Assert.That(_dispatcher.DispatchedActions, Has.None.TypeOf<UpdateCampAction>());
            Assert.That(_dispatcher.DispatchedActions, Has.None.TypeOf<SetCampFormStepAction>());
            Assert.That(_dispatcher.DispatchedActions.OfType<SetValidationErrorsAction>().Single().Errors.Keys, Does.Contain("Name"));
            Assert.That(_ctx.JSInterop.Invocations.Count(i => i.Identifier == "Tabormat.focusFirstInvalid"), Is.EqualTo(1));
        });
    }

    [Test]
    public void EarlierStep_WhileSubmitting_TheSaveIsDisabled()
    {
        _campEditState.SetState(LoadedState() with { CurrentStep = 1, IsSubmitting = true });
        var cut = Render();
        _dispatcher.DispatchedActions.Clear();

        var save = cut.Find("[data-save-any-step]");
        Assert.That(save.HasAttribute("disabled"), Is.True);
        save.Click();

        Assert.That(_dispatcher.DispatchedActions, Has.None.TypeOf<UpdateCampAction>());
    }

    [Test]
    public void Step4_SubmitButton_TextIsUlozitZmeny()
    {
        _campEditState.SetState(LoadedState() with { CurrentStep = CampFormStep.Pricing });
        var cut = Render();

        var submitBtn = cut.FindAll("button").FirstOrDefault(b => b.TextContent.Contains("Uložit změny"));
        Assert.That(submitBtn, Is.Not.Null);
    }

    [Test]
    public void Step4_SubmitValid_DispatchesUpdateCampAction()
    {
        _campEditState.SetState(LoadedState() with { CurrentStep = CampFormStep.Pricing });
        var cut = Render();

        var submitBtn = cut.FindAll("button").First(b => b.TextContent.Contains("Uložit změny"));
        submitBtn.Click();

        var updateAction = _dispatcher.DispatchedActions.OfType<UpdateCampAction>().FirstOrDefault();
        Assert.That(updateAction, Is.Not.Null);
        Assert.That(updateAction!.CampId, Is.EqualTo(TestCampId));
    }

    [Test]
    public void Step4_SubmitInvalid_BlocksSubmit()
    {
        _campEditState.SetState(LoadedState() with { CurrentStep = CampFormStep.Pricing, Price = null });
        var cut = Render();

        var submitBtn = cut.FindAll("button").First(b => b.TextContent.Contains("Uložit změny"));
        submitBtn.Click();

        Assert.That(_dispatcher.DispatchedActions, Has.None.TypeOf<UpdateCampAction>());
    }

    [Test]
    public void Step4_SubmitValid_NoNextStepAction()
    {
        _campEditState.SetState(LoadedState() with { CurrentStep = CampFormStep.Pricing });
        var cut = Render();

        var submitBtn = cut.FindAll("button").First(b => b.TextContent.Contains("Uložit změny"));
        submitBtn.Click();

        Assert.That(_dispatcher.DispatchedActions, Has.None.TypeOf<CampFormNextStepAction>());
    }

    // ============================================================
    // DELETE FUNCTIONALITY
    // ============================================================

    [Test]
    public void DeleteButton_Rendered()
    {
        _campEditState.SetState(LoadedState());
        var cut = Render();

        var deleteBtn = cut.FindAll("button").FirstOrDefault(b => b.TextContent.Contains("Smazat tábor"));
        Assert.That(deleteBtn, Is.Not.Null);
    }

    [Test]
    public void DeleteButton_ShowsConfirmDialog()
    {
        _campEditState.SetState(LoadedState());
        var cut = Render();

        var deleteBtn = cut.FindAll("button").First(b => b.TextContent.Contains("Smazat tábor"));
        deleteBtn.Click();

        Assert.That(cut.Markup, Does.Contain("Opravdu chcete smazat tábor"));
    }

    // Regression: the delete button lived only in the wizard sidebar, which is hidden below lg, so a camp could not be
    // deleted on a phone; and it was a solid red fill (raw red-600), stronger than the primary action.
    [Test]
    public void DeleteButton_DesktopSidebarAndPhoneDangerZone_OutlinedWithErrorTokens()
    {
        _campEditState.SetState(LoadedState());
        var cut = Render();

        var buttons = cut.FindAll("[data-delete-camp]");
        Assert.That(buttons, Has.Count.EqualTo(2));
        Assert.That(buttons[0].Closest("aside"), Is.Not.Null, "desktop: in the wizard sidebar");
        Assert.That(buttons[1].Closest("[data-danger-zone]")!.ClassList, Does.Contain("lg:hidden"), "phones: below the form");
        foreach (var button in buttons)
        {
            Assert.That(button.TextContent, Does.Contain("Smazat tábor"));
            Assert.That(button.ClassList, Does.Contain("border-status-error-text").And.Contain("text-status-error-text"));
            Assert.That(button.ClassList, Does.Not.Contain("bg-red-600"));
        }
    }

    [Test]
    public void DeleteConfirmDialog_NamesTheCamp()
    {
        _campEditState.SetState(LoadedState());
        var cut = Render();

        cut.Find("[data-delete-camp]").Click();

        Assert.That(cut.Markup, Does.Contain("Opravdu chcete smazat tábor „Letní tábor 2024“?"));
    }

    // UX review B-233: "Tuto akci nelze vrátit zpět" next to "smazat akci" read as the event; the dialog says "Smazání".
    [TestCase(EventType.Camp, "Opravdu chcete smazat tábor „Jarní výlet“? Smazání nelze vrátit zpět.")]
    [TestCase(EventType.Other, "Opravdu chcete smazat akci „Jarní výlet“? Smazání nelze vrátit zpět.")]
    public void DeleteConfirmDialog_DoesNotCallTheDeletionAnAkce(EventType type, string expected)
    {
        _campEditState.SetState(LoadedState() with { EventType = type, Name = "Jarní výlet" });
        var cut = Render();

        cut.Find("[data-delete-camp]").Click();

        Assert.That(cut.Markup, Does.Contain(expected));
        Assert.That(cut.Markup, Does.Not.Contain("Tuto akci"));
    }

    [Test]
    public void DeleteConfirmDialog_Title()
    {
        _campEditState.SetState(LoadedState());
        var cut = Render();

        var deleteBtn = cut.FindAll("button").First(b => b.TextContent.Contains("Smazat tábor"));
        deleteBtn.Click();

        Assert.That(cut.Markup, Does.Contain("Smazat tábor"));
    }

    [Test]
    public void DeleteConfirmDialog_ConfirmText()
    {
        _campEditState.SetState(LoadedState());
        var cut = Render();

        var deleteBtn = cut.FindAll("button").First(b => b.TextContent.Contains("Smazat tábor"));
        deleteBtn.Click();

        var confirmBtns = cut.FindAll("button").Where(b => b.TextContent.Trim() == "Smazat").ToList();
        Assert.That(confirmBtns, Is.Not.Empty);
    }

    [Test]
    public void DeleteConfirmDialog_CancelText()
    {
        _campEditState.SetState(LoadedState());
        var cut = Render();

        var deleteBtn = cut.FindAll("button").First(b => b.TextContent.Contains("Smazat tábor"));
        deleteBtn.Click();

        var cancelBtns = cut.FindAll("button").Where(b => b.TextContent.Trim() == "Zrušit").ToList();
        Assert.That(cancelBtns, Is.Not.Empty);
    }

    [Test]
    public void DeleteConfirm_DispatchesDeleteCampAction()
    {
        _campEditState.SetState(LoadedState());
        var cut = Render();

        // Open dialog
        var deleteBtn = cut.FindAll("button").First(b => b.TextContent.Contains("Smazat tábor"));
        deleteBtn.Click();

        // Confirm delete
        var confirmBtn = cut.FindAll("button").First(b => b.TextContent.Trim() == "Smazat");
        confirmBtn.Click();

        var deleteAction = _dispatcher.DispatchedActions.OfType<DeleteCampAction>().FirstOrDefault();
        Assert.That(deleteAction, Is.Not.Null);
        Assert.That(deleteAction!.CampId, Is.EqualTo(TestCampId));
    }

    [Test]
    public void DeleteCancel_DoesNotDispatchDeleteAction()
    {
        _campEditState.SetState(LoadedState());
        var cut = Render();

        // Open dialog
        var deleteBtn = cut.FindAll("button").First(b => b.TextContent.Contains("Smazat tábor"));
        deleteBtn.Click();

        // Cancel
        var cancelBtn = cut.FindAll("button").First(b => b.TextContent.Trim() == "Zrušit");
        cancelBtn.Click();

        Assert.That(_dispatcher.DispatchedActions, Has.None.TypeOf<DeleteCampAction>());
    }

    // ============================================================
    // CROSS-STEP TESTS
    // ============================================================

    [TestCase(0, "Základní informace")]
    [TestCase(1, "Termíny a logistika")]
    [TestCase(2, "Publikum a kapacita")]
    [TestCase(CampFormStep.Application, "Přihláška")]
    [TestCase(CampFormStep.Pricing, "Cena")]
    public void EachStep_HasSingleLevelOneHeading(int step, string title)
    {
        _campEditState.SetState(LoadedState() with { CurrentStep = step });
        var cut = Render();

        var h1 = cut.FindAll("h1");
        Assert.That(h1.Select(h => h.TextContent.Trim()), Is.EqualTo(new[] { title }));
    }

    // ============================================================
    // LEAVING THE FORM
    // ============================================================

    // What was changed lives only in the store: the menu or the browser's back would throw it away.
    [Test]
    public void LeavingWithUnsavedChanges_AsksFirst_StayKeepsThePage_LeaveNavigates()
    {
        _campEditState.SetState(LoadedState() with { Saved = LoadedState().Input() });
        var navigation = _ctx.Services.GetRequiredService<NavigationManager>();
        var cut = Render();
        var start = navigation.Uri;
        _campEditState.SetState(_campEditState.Value with { Name = "Přejmenovaný tábor" });

        cut.InvokeAsync(() => navigation.NavigateTo("/organizer/camps"));
        cut.WaitForAssertion(() => Assert.That(cut.Find("[role='dialog']").TextContent, Does.Contain("Odejít bez uložení?")));
        Assert.That(navigation.Uri, Is.EqualTo(start));

        cut.Find("[role='dialog'] [data-cancel]").Click();
        Assert.That(cut.FindAll("[role='dialog']"), Is.Empty);

        cut.InvokeAsync(() => navigation.NavigateTo("/organizer/camps"));
        cut.WaitForAssertion(() => cut.Find("[role='dialog']"));
        cut.Find("[role='dialog'] [data-confirm]").Click();
        cut.WaitForAssertion(() => Assert.That(navigation.Uri, Does.EndWith("/organizer/camps")));
    }

    [Test]
    public void LeavingAnUnchangedCamp_DoesNotAsk()
    {
        _campEditState.SetState(LoadedState() with { Saved = LoadedState().Input(), CurrentStep = CampFormStep.Pricing });
        var navigation = _ctx.Services.GetRequiredService<NavigationManager>();
        var cut = Render();

        cut.InvokeAsync(() => navigation.NavigateTo("/organizer/camps"));

        cut.WaitForAssertion(() => Assert.That(navigation.Uri, Does.EndWith("/organizer/camps")));
        Assert.That(cut.FindAll("[role='dialog']"), Is.Empty);
    }

    private sealed class NoCustomFieldsApi : FakeTabormatApiClientBase
    {
        public int Uploads { get; private set; }
        public string? Refusal { get; set; }
        public override Task<CampMediaResponse> AddGalleryPhotoAsync(Guid campId, FileParameter file = null!, CancellationToken cancellationToken = default)
        {
            Uploads++;
            if (Refusal is not null) throw ApiErrorResponses.ServiceError(400, Refusal);
            return Task.FromResult(new CampMediaResponse
            {
                Photos = [new CampPhotoResponse { Id = ExistingPhotoId, IsCover = true }, new CampPhotoResponse { Id = Guid.NewGuid(), Url = "/new" }]
            });
        }

        public override Task<ICollection<CustomFieldResponse>> GetCustomFieldsAsync(Guid campId, CancellationToken ct = default) =>
            Task.FromResult<ICollection<CustomFieldResponse>>([]);
    }
}
