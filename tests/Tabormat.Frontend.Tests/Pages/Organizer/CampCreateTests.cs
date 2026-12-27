using Bunit;
using Microsoft.Extensions.Time.Testing;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Pages.Organizer;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Store.Auth;
using Tabormat.Frontend.Store.CampCreate;
using Tabormat.Frontend.Store.CampForm;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;
using Fluxor;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Tabormat.Frontend.Tests.TestDoubles;

namespace Tabormat.Frontend.Tests.Pages.Organizer;

/// <summary>
/// The create page around the camp form: the wizard frame, what "Další", "Zpět" and the step list do (validation of the
/// current step, a start after today, creating the camp) and what the page passes to the form (exemption, minimum
/// start date). The steps themselves: Components/Organizer/CampForm/CampFormStepsTests.
/// </summary>
[TestFixture]
public class CampCreateTests
{
    private BunitContext _ctx = null!;
    private FakeTimeProvider _clock = null!;
    private FakeState<CampFormState> _campCreateState = null!;
    private RecordingDispatcher _dispatcher = null!;
    private FakeNotificationService _notificationService = null!;
    private static readonly Guid TestOrganizerId = Guid.NewGuid();

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _clock = TestClock.InPrague();
        _ctx.Services.AddSingleton<TimeProvider>(_clock);
        _ctx.Services.AddSingleton(new ApiUrlProvider("http://localhost:5269"));
        _ctx.Services.AddSingleton<IInstanceFeatures>(new FakeInstanceFeatures());
        _ctx.Services.AddSingleton<ITabormatApiClient>(new FakeCampConsentsApi());
        _campCreateState = new FakeState<CampFormState>(new());
        _dispatcher = new RecordingDispatcher();
        _notificationService = new FakeNotificationService();

        // The page makes no API request of its own (no HttpClient registered): the organizer comes with AuthState and the
        // readiness of the last step is an action for the store.
        _ctx.Services.AddSingleton<IState<CampFormState>>(_campCreateState);
        _ctx.Services.AddSingleton<IDispatcher>(_dispatcher);
        _ctx.Services.AddSingleton<INotificationService>(_notificationService);
        _ctx.Services.AddSingleton<IActionSubscriber>(new FakeActionSubscriber());

        var authState = new FakeState<AuthState>(new());
        authState.SetState(new AuthState { OrganizerId = TestOrganizerId });
        _ctx.Services.AddSingleton<IState<AuthState>>(authState);
        // The guard of unsaved input (NavigationLock) talks to JS; its calls are not under test here.
        _ctx.JSInterop.Mode = JSRuntimeMode.Loose;
    }

    [TearDown]
    public void TearDown()
    {
        _ctx.Dispose();
    }

    private IRenderedComponent<CampCreate> Render()
    {
        return _ctx.Render<CampCreate>();
    }

    // ============================================================
    // RENDERING & STRUCTURE
    // ============================================================

    [Test]
    public void RendersWizardLayout()
    {
        var cut = Render();

        // WizardLayout renders sidebar with steps
        Assert.That(cut.Markup, Does.Contain("Vytvořit tábor"));
    }

    // UX review B-233: "Vytvořit nové soustředění" (D-092) must not open a wizard that creates a camp. The form starts with
    // the organizer's one type; no events, camps only or a mix of types keep the camp (D-051).
    [TestCase(new[] { EventType.Training }, EventType.Training)]
    [TestCase(new[] { EventType.Other, EventType.Other }, EventType.Other)]
    [TestCase(new[] { EventType.Camp }, null)]
    [TestCase(new[] { EventType.Camp, EventType.Training }, null)]
    [TestCase(new EventType[0], null)]
    [TestCase(null, null)]
    public void OnInit_FormStartsWithTheOrganizersOnlyEventType(EventType[]? types, EventType? expected)
    {
        var authState = new FakeState<AuthState>(new());
        authState.SetState(new AuthState { OrganizerId = TestOrganizerId, EventTypes = types });
        _ctx.Services.AddSingleton<IState<AuthState>>(authState);

        Render();

        var setType = _dispatcher.OfType<SetCampEventTypeAction>().ToList();
        if (expected is null)
        {
            Assert.That(setType, Is.Empty);
        }
        else
        {
            Assert.That(setType.Select(a => a.EventType), Is.EqualTo(new[] { expected.Value }));
            var actions = _dispatcher.Actions;
            Assert.That(actions.FindIndex(a => a is SetCampEventTypeAction), Is.GreaterThan(actions.FindIndex(a => a is ResetCampFormAction)),
                "the type is set after the form is reset");
        }
    }

    [Test]
    public void RendersWizardSteps_InSidebar()
    {
        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("Základní info"));
        Assert.That(cut.Markup, Does.Contain("Termíny a logistika"));
        Assert.That(cut.Markup, Does.Contain("Publikum a kapacita"));
        Assert.That(cut.Markup, Does.Contain("Přihláška"));
        Assert.That(cut.Markup, Does.Contain("Cena"));
    }

    [Test]
    public void RendersOneActiveWizardStep()
    {
        var cut = Render();

        // Active step has aria-current="step"
        var activeStep = cut.FindAll("[aria-current='step']");
        Assert.That(activeStep.Count, Is.EqualTo(1));
    }

    [Test]
    public void FirstStep_IsActiveByDefault()
    {
        var cut = Render();

        var activeStep = cut.Find("[aria-current='step']");
        Assert.That(activeStep.TextContent, Does.Contain("Základní info"));
    }

    [Test]
    public void ActiveStep_HasStepDescription()
    {
        var cut = Render();

        var activeStep = cut.Find("[aria-current='step']");
        Assert.That(activeStep.TextContent, Does.Contain("Název, popis, fotky"));
    }

    // ============================================================
    // VALIDATION - NAME REQUIRED
    // ============================================================

    [Test]
    public void NextButton_ShowsValidationError_WhenNameEmpty()
    {
        _campCreateState.SetState(new CampFormState());
        var cut = Render();
        _dispatcher.DispatchedActions.Clear();

        var nextButton = cut.Find("button.bg-primary");
        nextButton.Click();

        var validationAction = _dispatcher.DispatchedActions.OfType<SetValidationErrorsAction>().FirstOrDefault();
        Assert.That(validationAction, Is.Not.Null);
        Assert.That(validationAction!.Errors.ContainsKey("Name"), Is.True);
        Assert.That(validationAction.Errors["Name"], Is.EqualTo("Název tábora je povinný"));
    }

    [Test]
    public void NextButton_ShowsValidationError_WhenNameTooShort()
    {
        _campCreateState.SetState(new CampFormState { Name = "A" });
        var cut = Render();
        _dispatcher.DispatchedActions.Clear();

        var nextButton = cut.Find("button.bg-primary");
        nextButton.Click();

        var validationAction = _dispatcher.DispatchedActions.OfType<SetValidationErrorsAction>().FirstOrDefault();
        Assert.That(validationAction, Is.Not.Null);
        Assert.That(validationAction!.Errors["Name"], Is.EqualTo("Název tábora musí mít alespoň 2 znaky"));
    }

    [Test]
    public void NextButton_ShowsValidationError_WhenNameTooLong()
    {
        _campCreateState.SetState(new CampFormState { Name = new string('A', 121) });
        var cut = Render();
        _dispatcher.DispatchedActions.Clear();

        var nextButton = cut.Find("button.bg-primary");
        nextButton.Click();

        var validationAction = _dispatcher.DispatchedActions.OfType<SetValidationErrorsAction>().FirstOrDefault();
        Assert.That(validationAction, Is.Not.Null);
        Assert.That(validationAction!.Errors["Name"], Does.Contain("120"));
    }

    // ============================================================
    // VALIDATION - URL
    // ============================================================

    [Test]
    public void NextButton_ShowsValidationError_WhenInvalidUrl()
    {
        _campCreateState.SetState(new CampFormState
        {
            Name = "Tábor",
            WebsiteUrl = "not-a-url"
        });
        var cut = Render();
        _dispatcher.DispatchedActions.Clear();

        var nextButton = cut.Find("button.bg-primary");
        nextButton.Click();

        var validationAction = _dispatcher.DispatchedActions.OfType<SetValidationErrorsAction>().FirstOrDefault();
        Assert.That(validationAction, Is.Not.Null);
        Assert.That(validationAction!.Errors.ContainsKey("WebsiteUrl"), Is.True);
        Assert.That(validationAction.Errors["WebsiteUrl"], Does.Contain("platná URL"));
    }

    [Test]
    public void NextButton_NoUrlError_WhenUrlEmpty()
    {
        _campCreateState.SetState(new CampFormState
        {
            Name = "Tábor",
            WebsiteUrl = ""
        });
        var cut = Render();
        _dispatcher.DispatchedActions.Clear();

        var nextButton = cut.Find("button.bg-primary");
        nextButton.Click();

        // Should dispatch CampFormNextStepAction (or ClearValidation + Next)
        Assert.That(_dispatcher.DispatchedActions.OfType<SetValidationErrorsAction>().Any(), Is.False);
    }

    [Test]
    public void NextButton_NoUrlError_WhenUrlValid()
    {
        _campCreateState.SetState(new CampFormState
        {
            Name = "Tábor",
            WebsiteUrl = "https://tabor.cz"
        });
        var cut = Render();
        _dispatcher.DispatchedActions.Clear();

        var nextButton = cut.Find("button.bg-primary");
        nextButton.Click();

        Assert.That(_dispatcher.DispatchedActions.OfType<SetValidationErrorsAction>().Any(), Is.False);
    }

    // ============================================================
    // NAVIGATION - NEXT / BACK
    // ============================================================

    [Test]
    public void NextButton_DispatchesNextStepAction_WhenValid()
    {
        _campCreateState.SetState(new CampFormState { Name = "Letní tábor" });
        var cut = Render();
        _dispatcher.DispatchedActions.Clear();

        var nextButton = cut.Find("button.bg-primary");
        nextButton.Click();

        Assert.That(_dispatcher.DispatchedActions, Has.Some.TypeOf<ClearValidationErrorsAction>());
        Assert.That(_dispatcher.DispatchedActions, Has.Some.TypeOf<CampFormNextStepAction>());
    }

    [Test]
    public void NextButton_DoesNotDispatchNextStep_WhenInvalid()
    {
        _campCreateState.SetState(new CampFormState { Name = "" });
        var cut = Render();
        _dispatcher.DispatchedActions.Clear();

        var nextButton = cut.Find("button.bg-primary");
        nextButton.Click();

        Assert.That(_dispatcher.DispatchedActions.OfType<CampFormNextStepAction>().Any(), Is.False);
    }

    [Test]
    public void BackButton_NotShownOnFirstStep()
    {
        var cut = Render();

        // WizardLayout hides Back button when CurrentStep == 0
        var buttons = cut.FindAll("button");
        var backButton = buttons.FirstOrDefault(b => b.TextContent.Trim() == "Zpět");
        Assert.That(backButton, Is.Null);
    }

    [Test]
    public void NextButton_ShowsNextText()
    {
        var cut = Render();

        var nextButton = cut.Find("button.bg-primary");
        Assert.That(nextButton.TextContent.Trim(), Is.EqualTo("Další"));
    }

    // ============================================================
    // INITIALIZATION
    // ============================================================

    [Test]
    public void DispatchesResetAction_OnInitialization()
    {
        var cut = Render();

        Assert.That(_dispatcher.DispatchedActions, Has.Some.TypeOf<ResetCampFormAction>());
    }

    // ============================================================
    // COMPLETION PERCENTAGE
    // ============================================================

    [Test]
    public void ShowsStepPosition_FirstAtStart()
    {
        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("Krok 1 z 5"));
    }

    // ============================================================
    // STEP CLICK NAVIGATION
    // ============================================================

    // A new camp is created step by step: on the first step the later steps are not buttons in the step list.
    [Test]
    public void StepList_FutureStepsAreNotClickable()
    {
        _campCreateState.SetState(new CampFormState { CurrentStep = 0 });
        var cut = Render();

        var stepList = cut.Find("nav[aria-label='Průvodce kroky']");
        Assert.That(stepList.QuerySelector("[aria-current='step']")!.TextContent, Does.Contain("Základní info"));
        Assert.That(stepList.QuerySelectorAll("button"), Is.Empty);
        Assert.That(stepList.TextContent, Does.Contain("Cena"), "the future step is listed");
    }

    [Test]
    public void StepList_CompletedStep_IsAButtonThatGoesBack()
    {
        _campCreateState.SetState(new CampFormState { CurrentStep = 2 });
        var cut = Render();
        _dispatcher.DispatchedActions.Clear();

        var stepButtons = cut.FindAll("nav[aria-label='Průvodce kroky'] button");
        Assert.That(stepButtons.Select(b => b.QuerySelector("p")!.TextContent.Trim()),
            Is.EqualTo(new[] { "Základní info", "Termíny a logistika" }));
        stepButtons[0].Click();

        Assert.That(_dispatcher.DispatchedActions.OfType<SetCampFormStepAction>().Single(), Is.EqualTo(new SetCampFormStepAction(0)));
    }

    // ============================================================
    // STEP 4 - TERMS & CONDITIONS
    // ============================================================

    [Test]
    public void NextButton_ShowsValidationError_WhenTermsEnabledButTextEmpty()
    {
        _campCreateState.SetState(new CampFormState
        {
            CurrentStep = CampFormStep.Application,
            TermsMode = ApplicationFieldMode.Optional,
            TermsText = null
        });
        var cut = Render();
        _dispatcher.DispatchedActions.Clear();

        var nextButton = cut.Find("[data-wizard-next]");
        nextButton.Click();

        var validationAction = _dispatcher.DispatchedActions.OfType<SetValidationErrorsAction>().FirstOrDefault();
        Assert.That(validationAction, Is.Not.Null);
        Assert.That(validationAction!.Errors.ContainsKey("TermsText"), Is.True);
        Assert.That(validationAction.Errors["TermsText"], Does.Contain("povinný"));
    }

    [Test]
    public void NextButton_NoTermsError_WhenTermsDisabled()
    {
        _campCreateState.SetState(new CampFormState
        {
            CurrentStep = CampFormStep.Application,
            TermsMode = ApplicationFieldMode.Hidden,
            TermsText = null
        });
        var cut = Render();
        _dispatcher.DispatchedActions.Clear();

        var nextButton = cut.Find("[data-wizard-next]");
        nextButton.Click();

        var validationAction = _dispatcher.DispatchedActions.OfType<SetValidationErrorsAction>().FirstOrDefault();
        var hasTermsError = validationAction?.Errors.ContainsKey("TermsText") ?? false;
        Assert.That(hasTermsError, Is.False);
    }

    [Test]
    public void NextButton_NoTermsError_WhenTermsEnabledAndTextFilled()
    {
        _campCreateState.SetState(new CampFormState
        {
            CurrentStep = CampFormStep.Application,
            TermsMode = ApplicationFieldMode.Optional,
            TermsText = "Podmínky tábora"
        });
        var cut = Render();
        _dispatcher.DispatchedActions.Clear();

        var nextButton = cut.Find("[data-wizard-next]");
        nextButton.Click();

        var validationAction = _dispatcher.DispatchedActions.OfType<SetValidationErrorsAction>().FirstOrDefault();
        var hasTermsError = validationAction?.Errors.ContainsKey("TermsText") ?? false;
        Assert.That(hasTermsError, Is.False);
    }

    // ============================================================
    // STEP 2 - RENDERING & STRUCTURE
    // ============================================================

    [TestCase(0, "Základní informace")]
    [TestCase(1, "Termíny a logistika")]
    [TestCase(2, "Publikum a kapacita")]
    [TestCase(CampFormStep.Application, "Přihláška")]
    [TestCase(CampFormStep.Pricing, "Cena")]
    public void EachStep_HasSingleLevelOneHeading(int step, string title)
    {
        _campCreateState.SetState(new CampFormState { CurrentStep = step });
        var cut = _ctx.Render<CampCreate>();

        // The wizard title in the sidebar is hidden on mobile; every step needs a visible page heading (h1).
        var h1 = cut.FindAll("h1");
        Assert.That(h1.Select(h => h.TextContent.Trim()), Is.EqualTo(new[] { title }));
    }

    private IRenderedComponent<CampCreate> RenderStep2(CampFormState? state = null)
    {
        _campCreateState.SetState(state ?? new CampFormState { CurrentStep = 1 });
        return _ctx.Render<CampCreate>();
    }

    [Test]
    public void Step2_IsActiveInSidebar()
    {
        var cut = RenderStep2();

        var activeStep = cut.Find("[aria-current='step']");
        Assert.That(activeStep.TextContent, Does.Contain("Termíny a logistika"));
    }

    [Test]
    public void Step2_ShowsStepPosition()
    {
        var cut = RenderStep2();

        Assert.That(cut.Markup, Does.Contain("Krok 2 z 5"));
    }

    // ============================================================
    // STEP 2 - VALIDATION: REGISTRATION SCHEDULE (B-014)
    // ============================================================

    // The page checks the schedule against its clock (TestClock: 14. 7. 2026 22:30 UTC): an opening half an hour ago is
    // refused on "Další", the step stays.
    [Test]
    public void Step2_Next_RefusesAnOpeningInThePast()
    {
        var cut = RenderStep2(new CampFormState
        {
            CurrentStep = 1,
            StartDate = TestClock.Today.AddDays(10),
            EndDate = TestClock.Today.AddDays(15),
            Location = "Sázava",
            RegistrationOpenFrom = new DateTime(2026, 7, 14, 22, 0, 0, DateTimeKind.Utc)
        });
        _dispatcher.DispatchedActions.Clear();

        cut.Find("button.bg-primary").Click();

        var errors = _dispatcher.DispatchedActions.OfType<SetValidationErrorsAction>().Single().Errors;
        Assert.That(errors, Is.EqualTo(new Dictionary<string, string> { ["RegistrationOpenFrom"] = "Otevření registrace nesmí být v minulosti." }));
        Assert.That(_dispatcher.DispatchedActions.OfType<CampFormNextStepAction>(), Is.Empty);
    }

    [Test]
    public void Step2_Next_WithAFutureSchedule_GoesOn()
    {
        var cut = RenderStep2(new CampFormState
        {
            CurrentStep = 1,
            StartDate = TestClock.Today.AddDays(10),
            EndDate = TestClock.Today.AddDays(15),
            Location = "Sázava",
            RegistrationOpenFrom = new DateTime(2026, 7, 15, 6, 0, 0, DateTimeKind.Utc),
            RegistrationOpenTo = new DateTime(2026, 7, 22, 20, 0, 0, DateTimeKind.Utc)
        });
        _dispatcher.DispatchedActions.Clear();

        cut.Find("button.bg-primary").Click();

        Assert.That(_dispatcher.DispatchedActions.OfType<SetValidationErrorsAction>(), Is.Empty);
        Assert.That(_dispatcher.DispatchedActions.OfType<CampFormNextStepAction>().ToList(), Has.Count.EqualTo(1));
    }

    // ============================================================
    // STEP 2 - VALIDATION: START DATE
    // ============================================================

    [Test]
    public void Step2_Next_ShowsError_WhenStartDateEmpty()
    {
        var cut = RenderStep2(new CampFormState
        {
            CurrentStep = 1,
            EndDate = TestClock.Today.AddDays(15),
            Location = "Sázava"
        });
        _dispatcher.DispatchedActions.Clear();

        var nextButton = cut.Find("button.bg-primary");
        nextButton.Click();

        var validationAction = _dispatcher.DispatchedActions.OfType<SetValidationErrorsAction>().FirstOrDefault();
        Assert.That(validationAction, Is.Not.Null);
        Assert.That(validationAction!.Errors.ContainsKey("StartDate"), Is.True);
        Assert.That(validationAction.Errors["StartDate"], Is.EqualTo("Datum zahájení je povinné"));
    }

    [Test]
    public void Step2_Next_ShowsError_WhenStartDateInPast()
    {
        var cut = RenderStep2(new CampFormState
        {
            CurrentStep = 1,
            StartDate = TestClock.Today.AddDays(-1),
            EndDate = TestClock.Today.AddDays(15),
            Location = "Sázava"
        });
        _dispatcher.DispatchedActions.Clear();

        var nextButton = cut.Find("button.bg-primary");
        nextButton.Click();

        var validationAction = _dispatcher.DispatchedActions.OfType<SetValidationErrorsAction>().FirstOrDefault();
        Assert.That(validationAction, Is.Not.Null);
        Assert.That(validationAction!.Errors.ContainsKey("StartDate"), Is.True);
        Assert.That(validationAction.Errors["StartDate"], Does.Contain("budoucnosti"));
    }

    [Test]
    public void Step2_Next_ShowsError_WhenStartDateIsToday()
    {
        var cut = RenderStep2(new CampFormState
        {
            CurrentStep = 1,
            StartDate = TestClock.Today,
            EndDate = TestClock.Today.AddDays(15),
            Location = "Sázava"
        });
        _dispatcher.DispatchedActions.Clear();

        var nextButton = cut.Find("button.bg-primary");
        nextButton.Click();

        var validationAction = _dispatcher.DispatchedActions.OfType<SetValidationErrorsAction>().FirstOrDefault();
        Assert.That(validationAction, Is.Not.Null);
        Assert.That(validationAction!.Errors.ContainsKey("StartDate"), Is.True);
    }

    // ============================================================
    // STEP 2 - VALIDATION: END DATE
    // ============================================================

    [Test]
    public void Step2_Next_ShowsError_WhenEndDateEmpty()
    {
        var cut = RenderStep2(new CampFormState
        {
            CurrentStep = 1,
            StartDate = TestClock.Today.AddDays(10),
            Location = "Sázava"
        });
        _dispatcher.DispatchedActions.Clear();

        var nextButton = cut.Find("button.bg-primary");
        nextButton.Click();

        var validationAction = _dispatcher.DispatchedActions.OfType<SetValidationErrorsAction>().FirstOrDefault();
        Assert.That(validationAction, Is.Not.Null);
        Assert.That(validationAction!.Errors.ContainsKey("EndDate"), Is.True);
        Assert.That(validationAction.Errors["EndDate"], Is.EqualTo("Datum ukončení je povinné"));
    }

    [Test]
    public void Step2_Next_ShowsError_WhenEndDateBeforeStartDate()
    {
        var cut = RenderStep2(new CampFormState
        {
            CurrentStep = 1,
            StartDate = TestClock.Today.AddDays(10),
            EndDate = TestClock.Today.AddDays(5),
            Location = "Sázava"
        });
        _dispatcher.DispatchedActions.Clear();

        var nextButton = cut.Find("button.bg-primary");
        nextButton.Click();

        var validationAction = _dispatcher.DispatchedActions.OfType<SetValidationErrorsAction>().FirstOrDefault();
        Assert.That(validationAction, Is.Not.Null);
        Assert.That(validationAction!.Errors.ContainsKey("EndDate"), Is.True);
        Assert.That(validationAction.Errors["EndDate"], Is.EqualTo("Datum ukončení nesmí být před datem zahájení"));
    }

    // D-051: a one-day event (end = start) passes the step for every event type.
    [Test]
    public void Step2_Next_AcceptsEndDateEqualToStartDate_OneDayEvent()
    {
        var futureDate = TestClock.Today.AddDays(10);
        var cut = RenderStep2(new CampFormState
        {
            CurrentStep = 1,
            StartDate = futureDate,
            EndDate = futureDate,
            Location = "Sázava"
        });
        _dispatcher.DispatchedActions.Clear();

        var nextButton = cut.Find("button.bg-primary");
        nextButton.Click();

        Assert.That(_dispatcher.DispatchedActions.OfType<SetValidationErrorsAction>(), Is.Empty);
        Assert.That(_dispatcher.DispatchedActions.OfType<CampFormNextStepAction>().Count(), Is.EqualTo(1));
    }

    // ============================================================
    // STEP 2 - VALIDATION: LOCATION
    // ============================================================

    [Test]
    public void Step2_Next_ShowsError_WhenLocationEmpty()
    {
        var cut = RenderStep2(new CampFormState
        {
            CurrentStep = 1,
            StartDate = TestClock.Today.AddDays(10),
            EndDate = TestClock.Today.AddDays(20)
        });
        _dispatcher.DispatchedActions.Clear();

        var nextButton = cut.Find("button.bg-primary");
        nextButton.Click();

        var validationAction = _dispatcher.DispatchedActions.OfType<SetValidationErrorsAction>().FirstOrDefault();
        Assert.That(validationAction, Is.Not.Null);
        Assert.That(validationAction!.Errors.ContainsKey("Location"), Is.True);
        Assert.That(validationAction.Errors["Location"], Is.EqualTo("Místo konání je povinné"));
    }

    [Test]
    public void Step2_Next_ShowsError_WhenLocationTooLong()
    {
        var cut = RenderStep2(new CampFormState
        {
            CurrentStep = 1,
            StartDate = TestClock.Today.AddDays(10),
            EndDate = TestClock.Today.AddDays(20),
            Location = new string('A', 121)
        });
        _dispatcher.DispatchedActions.Clear();

        var nextButton = cut.Find("button.bg-primary");
        nextButton.Click();

        var validationAction = _dispatcher.DispatchedActions.OfType<SetValidationErrorsAction>().FirstOrDefault();
        Assert.That(validationAction, Is.Not.Null);
        Assert.That(validationAction!.Errors.ContainsKey("Location"), Is.True);
        Assert.That(validationAction.Errors["Location"], Does.Contain("120"));
    }

    // ============================================================
    // STEP 2 - NAVIGATION
    // ============================================================

    [Test]
    public void Step2_Next_DispatchesNextStep_WhenAllValid()
    {
        var cut = RenderStep2(new CampFormState
        {
            CurrentStep = 1,
            StartDate = TestClock.Today.AddDays(10),
            EndDate = TestClock.Today.AddDays(20),
            Location = "Sázava"
        });
        _dispatcher.DispatchedActions.Clear();

        var nextButton = cut.Find("button.bg-primary");
        nextButton.Click();

        Assert.That(_dispatcher.DispatchedActions, Has.Some.TypeOf<ClearValidationErrorsAction>());
        Assert.That(_dispatcher.DispatchedActions, Has.Some.TypeOf<CampFormNextStepAction>());
    }

    [Test]
    public void Step2_Next_DoesNotAdvance_WhenInvalid()
    {
        var cut = RenderStep2(new CampFormState { CurrentStep = 1 });
        _dispatcher.DispatchedActions.Clear();

        var nextButton = cut.Find("button.bg-primary");
        nextButton.Click();

        Assert.That(_dispatcher.DispatchedActions.OfType<CampFormNextStepAction>().Any(), Is.False);
    }

    [Test]
    public void Step2_BackButton_DispatchesPreviousStep()
    {
        var cut = RenderStep2();
        _dispatcher.DispatchedActions.Clear();

        var buttons = cut.FindAll("button");
        var backButton = buttons.First(b => b.TextContent.Trim() == "Zpět");
        backButton.Click();

        Assert.That(_dispatcher.DispatchedActions, Has.Some.TypeOf<CampFormPreviousStepAction>());
    }

    [Test]
    public void Step2_BackButton_PreservesData()
    {
        var state = new CampFormState
        {
            CurrentStep = 1,
            StartDate = TestClock.Today.AddDays(10),
            EndDate = TestClock.Today.AddDays(20),
            Location = "Sázava"
        };
        var cut = RenderStep2(state);
        _dispatcher.DispatchedActions.Clear();

        var buttons = cut.FindAll("button");
        var backButton = buttons.First(b => b.TextContent.Trim() == "Zpět");
        backButton.Click();

        // CampFormPreviousStepAction dispatched (reducer keeps data, only changes step)
        Assert.That(_dispatcher.DispatchedActions, Has.Some.TypeOf<CampFormPreviousStepAction>());
        // No reset action dispatched
        Assert.That(_dispatcher.DispatchedActions.OfType<ResetCampFormAction>().Any(a => true), Is.False);
    }

    [Test]
    public void Step2_Step1_IsClickableAsCompleted()
    {
        var cut = RenderStep2();

        // Step 0 should be completed (before current) and rendered as button
        var stepButtons = cut.FindAll("button[aria-label*='dokončeno']");
        Assert.That(stepButtons.Count, Is.GreaterThanOrEqualTo(1));
    }

    // ============================================================
    // STEP 2 - CROSS-FIELD VALIDATION
    // ============================================================

    [Test]
    public void Step2_Next_MultipleErrors_WhenAllFieldsEmpty()
    {
        var cut = RenderStep2(new CampFormState { CurrentStep = 1 });
        _dispatcher.DispatchedActions.Clear();

        var nextButton = cut.Find("button.bg-primary");
        nextButton.Click();

        var validationAction = _dispatcher.DispatchedActions.OfType<SetValidationErrorsAction>().FirstOrDefault();
        Assert.That(validationAction, Is.Not.Null);
        Assert.That(validationAction!.Errors.ContainsKey("StartDate"), Is.True);
        Assert.That(validationAction.Errors.ContainsKey("EndDate"), Is.True);
        Assert.That(validationAction.Errors.ContainsKey("Location"), Is.True);
    }

    [Test]
    public void Step2_StartDate_MinIsTomorrowInPrague()
    {
        var cut = RenderStep2();

        // TestClock: 15 July 00:30 in Prague (14 July in UTC) → the earliest start is 16 July.
        var startDateInput = cut.FindAll("input[type='date']")[0];
        Assert.That(startDateInput.GetAttribute("min"), Is.EqualTo("2026-07-16"));
    }

    // Regression: the minimum start date was a static readonly field computed once per browser session, so after
    // midnight the wizard still offered (and accepted) today as a start date.
    [Test]
    public void Step2_StartDate_MinAndValidationFollowTheClockAfterMidnight()
    {
        var cut = RenderStep2(new CampFormState
        {
            CurrentStep = 1,
            StartDate = new DateOnly(2026, 7, 16),
            EndDate = new DateOnly(2026, 7, 30),
            Location = "Sázava"
        });

        _clock.Advance(TimeSpan.FromDays(1));
        cut.Render();
        _dispatcher.DispatchedActions.Clear();
        cut.Find("button.bg-primary").Click();

        Assert.That(cut.FindAll("input[type='date']")[0].GetAttribute("min"), Is.EqualTo("2026-07-17"));
        var validation = _dispatcher.DispatchedActions.OfType<SetValidationErrorsAction>().Single();
        Assert.That(validation.Errors["StartDate"], Is.EqualTo("Datum zahájení musí být v budoucnosti"));
    }

    // ============================================================
    // STEP 3 - RENDERING & STRUCTURE
    // ============================================================

    private IRenderedComponent<CampCreate> RenderStep3(CampFormState? state = null)
    {
        _campCreateState.SetState(state ?? new CampFormState { CurrentStep = 2 });
        return _ctx.Render<CampCreate>();
    }

    [Test]
    public void Step3_IsActiveInSidebar()
    {
        var cut = RenderStep3();

        var activeStep = cut.Find("[aria-current='step']");
        Assert.That(activeStep.TextContent, Does.Contain("Publikum a kapacita"));
    }

    [Test]
    public void Step3_ShowsStepPosition()
    {
        var cut = RenderStep3();

        Assert.That(cut.Markup, Does.Contain("Krok 3 z 5"));
    }

    // ============================================================
    // STEP 3 - VALIDATION: CAPACITY
    // ============================================================

    [Test]
    public void Step3_Next_ShowsError_WhenCapacityIsNull()
    {
        var cut = RenderStep3(new CampFormState { CurrentStep = 2, Capacity = null });
        _dispatcher.DispatchedActions.Clear();

        var nextButton = cut.Find("button.bg-primary");
        nextButton.Click();

        var validationAction = _dispatcher.DispatchedActions.OfType<SetValidationErrorsAction>().FirstOrDefault();
        Assert.That(validationAction, Is.Not.Null);
        Assert.That(validationAction!.Errors.ContainsKey("Capacity"), Is.True);
        Assert.That(validationAction.Errors["Capacity"], Does.Contain("Kapacita"));
    }

    [Test]
    public void Step3_Next_ShowsError_WhenCapacityIsZero()
    {
        var cut = RenderStep3(new CampFormState { CurrentStep = 2, Capacity = 0 });
        _dispatcher.DispatchedActions.Clear();

        var nextButton = cut.Find("button.bg-primary");
        nextButton.Click();

        var validationAction = _dispatcher.DispatchedActions.OfType<SetValidationErrorsAction>().FirstOrDefault();
        Assert.That(validationAction, Is.Not.Null);
        Assert.That(validationAction!.Errors.ContainsKey("Capacity"), Is.True);
        Assert.That(validationAction.Errors["Capacity"], Does.Contain("alespoň 1"));
    }

    [Test]
    public void Step3_Next_NoCapacityError_WhenCapacityIsValid()
    {
        var cut = RenderStep3(new CampFormState { CurrentStep = 2, Capacity = 20 });
        _dispatcher.DispatchedActions.Clear();

        var nextButton = cut.Find("button.bg-primary");
        nextButton.Click();

        Assert.That(_dispatcher.DispatchedActions, Has.Some.TypeOf<ClearValidationErrorsAction>());
        Assert.That(_dispatcher.DispatchedActions, Has.Some.TypeOf<CampFormNextStepAction>());
    }

    // ============================================================
    // STEP 3 - VALIDATION: AGE RANGE
    // ============================================================

    [Test]
    public void Step3_Next_ShowsError_WhenMinAgeGreaterThanMaxAge()
    {
        var cut = RenderStep3(new CampFormState
        {
            CurrentStep = 2,
            Capacity = 20,
            MinAge = 15,
            MaxAge = 10
        });
        _dispatcher.DispatchedActions.Clear();

        var nextButton = cut.Find("button.bg-primary");
        nextButton.Click();

        var validationAction = _dispatcher.DispatchedActions.OfType<SetValidationErrorsAction>().FirstOrDefault();
        Assert.That(validationAction, Is.Not.Null);
        Assert.That(validationAction!.Errors.ContainsKey("MinAge"), Is.True);
        Assert.That(validationAction.Errors["MinAge"], Does.Contain("nesmí být vyšší"));
    }

    [Test]
    public void Step3_Next_NoAgeError_WhenMinAgeEqualsMaxAge()
    {
        var cut = RenderStep3(new CampFormState
        {
            CurrentStep = 2,
            Capacity = 20,
            MinAge = 10,
            MaxAge = 10
        });
        _dispatcher.DispatchedActions.Clear();

        var nextButton = cut.Find("button.bg-primary");
        nextButton.Click();

        Assert.That(_dispatcher.DispatchedActions, Has.Some.TypeOf<ClearValidationErrorsAction>());
        Assert.That(_dispatcher.DispatchedActions, Has.Some.TypeOf<CampFormNextStepAction>());
    }

    [Test]
    public void Step3_Next_NoAgeError_WhenOnlyMinAgeSet()
    {
        var cut = RenderStep3(new CampFormState
        {
            CurrentStep = 2,
            Capacity = 20,
            MinAge = 6,
            MaxAge = null
        });
        _dispatcher.DispatchedActions.Clear();

        var nextButton = cut.Find("button.bg-primary");
        nextButton.Click();

        Assert.That(_dispatcher.DispatchedActions, Has.Some.TypeOf<ClearValidationErrorsAction>());
        Assert.That(_dispatcher.DispatchedActions, Has.Some.TypeOf<CampFormNextStepAction>());
    }

    [Test]
    public void Step3_Next_NoAgeError_WhenOnlyMaxAgeSet()
    {
        var cut = RenderStep3(new CampFormState
        {
            CurrentStep = 2,
            Capacity = 20,
            MinAge = null,
            MaxAge = 15
        });
        _dispatcher.DispatchedActions.Clear();

        var nextButton = cut.Find("button.bg-primary");
        nextButton.Click();

        Assert.That(_dispatcher.DispatchedActions, Has.Some.TypeOf<ClearValidationErrorsAction>());
        Assert.That(_dispatcher.DispatchedActions, Has.Some.TypeOf<CampFormNextStepAction>());
    }

    [Test]
    public void Step3_Next_NoAgeError_WhenNeitherAgeSet()
    {
        var cut = RenderStep3(new CampFormState
        {
            CurrentStep = 2,
            Capacity = 20,
            MinAge = null,
            MaxAge = null
        });
        _dispatcher.DispatchedActions.Clear();

        var nextButton = cut.Find("button.bg-primary");
        nextButton.Click();

        Assert.That(_dispatcher.DispatchedActions, Has.Some.TypeOf<ClearValidationErrorsAction>());
        Assert.That(_dispatcher.DispatchedActions, Has.Some.TypeOf<CampFormNextStepAction>());
    }

    // ============================================================
    // STEP 3 - NAVIGATION
    // ============================================================

    [Test]
    public void Step3_Next_DispatchesNextStep_WhenAllValid()
    {
        var cut = RenderStep3(new CampFormState
        {
            CurrentStep = 2,
            Capacity = 30,
            MinAge = 6,
            MaxAge = 15
        });
        _dispatcher.DispatchedActions.Clear();

        var nextButton = cut.Find("button.bg-primary");
        nextButton.Click();

        Assert.That(_dispatcher.DispatchedActions, Has.Some.TypeOf<ClearValidationErrorsAction>());
        Assert.That(_dispatcher.DispatchedActions, Has.Some.TypeOf<CampFormNextStepAction>());
    }

    [Test]
    public void Step3_Next_DoesNotAdvance_WhenInvalid()
    {
        var cut = RenderStep3(new CampFormState { CurrentStep = 2, Capacity = null });
        _dispatcher.DispatchedActions.Clear();

        var nextButton = cut.Find("button.bg-primary");
        nextButton.Click();

        Assert.That(_dispatcher.DispatchedActions.OfType<CampFormNextStepAction>().Any(), Is.False);
    }

    [Test]
    public void Step3_BackButton_DispatchesPreviousStep()
    {
        var cut = RenderStep3();
        _dispatcher.DispatchedActions.Clear();

        var buttons = cut.FindAll("button");
        var backButton = buttons.First(b => b.TextContent.Trim() == "Zpět");
        backButton.Click();

        Assert.That(_dispatcher.DispatchedActions, Has.Some.TypeOf<CampFormPreviousStepAction>());
    }

    [Test]
    public void Step3_BackButton_PreservesData()
    {
        var state = new CampFormState
        {
            CurrentStep = 2,
            Capacity = 30,
            MinAge = 6,
            MaxAge = 15
        };
        var cut = RenderStep3(state);
        _dispatcher.DispatchedActions.Clear();

        var buttons = cut.FindAll("button");
        var backButton = buttons.First(b => b.TextContent.Trim() == "Zpět");
        backButton.Click();

        Assert.That(_dispatcher.DispatchedActions, Has.Some.TypeOf<CampFormPreviousStepAction>());
        Assert.That(_dispatcher.DispatchedActions.OfType<ResetCampFormAction>().Any(a => true), Is.False);
    }

    [Test]
    public void Step3_PreviousSteps_AreClickableAsCompleted()
    {
        var cut = RenderStep3();

        var stepButtons = cut.FindAll("button[aria-label*='dokončeno']");
        Assert.That(stepButtons.Count, Is.GreaterThanOrEqualTo(2));
    }

    // ============================================================
    // STEP 3 - STATE BINDING
    // ============================================================

    // Regression: the field showed 1 but the state held null, so "Další" failed with "Kapacita je povinná".
    [Test]
    public void Step3_Next_WithTheDefaultCapacity_HasNoCapacityError()
    {
        var cut = RenderStep3(new CampFormState { CurrentStep = 2 });
        _dispatcher.DispatchedActions.Clear();

        cut.Find("button.bg-primary").Click();

        Assert.That(_dispatcher.DispatchedActions.OfType<SetValidationErrorsAction>(), Is.Empty);
        Assert.That(_dispatcher.DispatchedActions.OfType<CampFormNextStepAction>().Any(), Is.True);
    }

    // ============================================================
    // STEP 3 - CROSS-FIELD VALIDATION
    // ============================================================

    [Test]
    public void Step3_Next_CapacityAndAgeErrors_WhenCapacityMissingAndAgeInvalid()
    {
        var cut = RenderStep3(new CampFormState
        {
            CurrentStep = 2,
            Capacity = null,
            MinAge = 15,
            MaxAge = 10
        });
        _dispatcher.DispatchedActions.Clear();

        var nextButton = cut.Find("button.bg-primary");
        nextButton.Click();

        var validationAction = _dispatcher.DispatchedActions.OfType<SetValidationErrorsAction>().FirstOrDefault();
        Assert.That(validationAction, Is.Not.Null);
        Assert.That(validationAction!.Errors.ContainsKey("Capacity"), Is.True);
        Assert.That(validationAction.Errors.ContainsKey("MinAge"), Is.True);
    }

    // ============================================================
    // STEP 4 - RENDERING & STRUCTURE
    // ============================================================

    private IRenderedComponent<CampCreate> RenderStep4(CampFormState? state = null)
    {
        _campCreateState.SetState(state ?? new CampFormState { CurrentStep = CampFormStep.Pricing });
        return _ctx.Render<CampCreate>();
    }

    [Test]
    public void Step4_IsActiveInSidebar()
    {
        var cut = RenderStep4();

        var activeStep = cut.Find("[aria-current='step']");
        Assert.That(activeStep.TextContent, Does.Contain("Cena"));
    }

    [Test]
    public void Step4_ShowsStepPosition()
    {
        var cut = RenderStep4();

        Assert.That(cut.Markup, Does.Contain("Krok 5 z 5"));
    }

    // ============================================================
    // STEP 4 - FORM FIELDS
    // ============================================================

    // Only CZK is supported: there is no currency choice and the currency in the state is never validated.
    [Test]
    public void Step4_HasNoCurrencyChoice_AndSubmitsWhateverCurrencyIsInTheState()
    {
        var cut = RenderStep4(new CampFormState { CurrentStep = CampFormStep.Pricing, Price = 200, Currency = "" });
        _dispatcher.DispatchedActions.Clear();

        Assert.That(cut.FindAll("select"), Is.Empty);
        Assert.That(cut.Markup, Does.Not.Contain("Měna"));

        cut.Find("button.bg-primary").Click();

        Assert.That(_dispatcher.DispatchedActions.OfType<SetValidationErrorsAction>(), Is.Empty);
        Assert.That(_dispatcher.DispatchedActions, Has.Some.TypeOf<SubmitCampAction>());
    }

    // ============================================================
    // STEP 4 - WHAT OPENING THE REGISTRATION NEEDS
    // ============================================================

    // B-027: the page asks the server what opening the registration of the new camp will need (no camp yet: the
    // organizer's readiness) and the last step lists only what is missing. It used to list the privacy policy and, for a
    // non-exempt organizer, the subscription whatever their state.
    [Test]
    public void Opening_LoadsTheReadinessOfANewCampForTheOrganizer()
    {
        _ctx.Render<CampCreate>();

        var load = _dispatcher.DispatchedActions.OfType<LoadCampFormReadinessAction>().Single();
        Assert.That(load, Is.EqualTo(new LoadCampFormReadinessAction(null, TestOrganizerId)));
        Assert.That(_dispatcher.DispatchedActions.IndexOf(load),
            Is.GreaterThan(_dispatcher.DispatchedActions.FindIndex(a => a is ResetCampFormAction)), "after the reset, which clears it");
    }

    [Test]
    public void Step4_ShowsTheUnmetConditionsOfTheReadiness()
    {
        var cut = RenderStep4(new CampFormState
        {
            CurrentStep = CampFormStep.Pricing,
            Readiness = new RegistrationReadinessResponse
            {
                Conditions =
                [
                    new() { Condition = RegistrationCondition.PrivacyPolicy, IsMet = false, Message = "Vyplňte zásady ochrany osobních údajů." }
                ]
            }
        });

        Assert.Multiple(() =>
        {
            var note = cut.Find("[data-before-opening]");
            Assert.That(note.QuerySelectorAll("a").Select(a => a.GetAttribute("href")), Is.EqualTo(new[] { "/organizer/privacy-policy" }));
            Assert.That(note.TextContent, Does.Contain("Vyplňte zásady ochrany osobních údajů."));
            Assert.That(cut.Markup, Does.Contain("Nastavte cenu tábora."));
        });
    }

    // ============================================================
    // STEP 4 - VALIDATION: PRICE
    // ============================================================

    [Test]
    public void Step4_Submit_ShowsError_WhenPriceIsNull()
    {
        var cut = RenderStep4(new CampFormState { CurrentStep = CampFormStep.Pricing });
        _dispatcher.DispatchedActions.Clear();

        var submitButton = cut.Find("button.bg-primary");
        submitButton.Click();

        var validationAction = _dispatcher.DispatchedActions.OfType<SetValidationErrorsAction>().FirstOrDefault();
        Assert.That(validationAction, Is.Not.Null);
        Assert.That(validationAction!.Errors.ContainsKey("Price"), Is.True);
        Assert.That(validationAction.Errors["Price"], Does.Contain("Cena"));
    }

    // O24 / D-045: a free event (0 Kč) can be created – the API accepts price 0, only the wizard refused it.
    [Test]
    public void Step4_Submit_Allows_AFreeEvent()
    {
        var cut = RenderStep4(new CampFormState { CurrentStep = CampFormStep.Pricing, Price = 0 });
        _dispatcher.DispatchedActions.Clear();

        cut.Find("button.bg-primary").Click();

        Assert.That(_dispatcher.DispatchedActions.OfType<SetValidationErrorsAction>(), Is.Empty);
        Assert.That(_dispatcher.DispatchedActions, Has.Some.TypeOf<SubmitCampAction>());
    }

    [Test]
    public void Step4_Submit_ShowsError_WhenPriceIsNegative()
    {
        var cut = RenderStep4(new CampFormState { CurrentStep = CampFormStep.Pricing, Price = -100 });
        _dispatcher.DispatchedActions.Clear();

        var submitButton = cut.Find("button.bg-primary");
        submitButton.Click();

        var validationAction = _dispatcher.DispatchedActions.OfType<SetValidationErrorsAction>().FirstOrDefault();
        Assert.That(validationAction, Is.Not.Null);
        Assert.That(validationAction!.Errors.ContainsKey("Price"), Is.True);
    }

    [Test]
    public void Step4_Submit_NoPriceError_WhenPriceIsValid()
    {
        var cut = RenderStep4(new CampFormState { CurrentStep = CampFormStep.Pricing, Price = 5000 });
        _dispatcher.DispatchedActions.Clear();

        var submitButton = cut.Find("button.bg-primary");
        submitButton.Click();

        Assert.That(_dispatcher.DispatchedActions, Has.Some.TypeOf<ClearValidationErrorsAction>());
        Assert.That(_dispatcher.DispatchedActions, Has.Some.TypeOf<SubmitCampAction>());
    }

    // ============================================================
    // STEP 4 - NAVIGATION & SUBMIT
    // ============================================================

    [Test]
    public void Step4_SubmitButton_ShowsCreateCampText()
    {
        var cut = RenderStep4();

        var submitButton = cut.Find("button.bg-primary");
        Assert.That(submitButton.TextContent.Trim(), Is.EqualTo("Vytvořit tábor"));
    }

    [Test]
    public void Step4_Submit_DispatchesSubmitCampAction_WhenValid()
    {
        var cut = RenderStep4(new CampFormState { CurrentStep = CampFormStep.Pricing, Price = 5000, Currency = "CZK" });
        _dispatcher.DispatchedActions.Clear();

        var submitButton = cut.Find("button.bg-primary");
        submitButton.Click();

        Assert.That(_dispatcher.DispatchedActions, Has.Some.TypeOf<ClearValidationErrorsAction>());
        Assert.That(_dispatcher.DispatchedActions, Has.Some.TypeOf<SubmitCampAction>());
    }

    [Test]
    public void Step4_WhileSubmitting_SubmitIsDisabled_AndSecondClickDoesNotCreateAnotherCamp()
    {
        var cut = RenderStep4(new CampFormState { CurrentStep = CampFormStep.Pricing, Price = 5000, Currency = "CZK", IsSubmitting = true });
        _dispatcher.DispatchedActions.Clear();

        var submitButton = cut.Find("button.bg-primary");
        Assert.That(submitButton.HasAttribute("disabled"), Is.True);
        submitButton.Click();

        Assert.That(_dispatcher.DispatchedActions.OfType<SubmitCampAction>(), Is.Empty);
    }

    [Test]
    public void Step4_Submit_DoesNotSubmit_WhenInvalid()
    {
        var cut = RenderStep4(new CampFormState { CurrentStep = CampFormStep.Pricing });
        _dispatcher.DispatchedActions.Clear();

        var submitButton = cut.Find("button.bg-primary");
        submitButton.Click();

        Assert.That(_dispatcher.DispatchedActions.OfType<SubmitCampAction>().Any(), Is.False);
    }

    [Test]
    public void Step4_Submit_DoesNotDispatchNextStep()
    {
        var cut = RenderStep4(new CampFormState { CurrentStep = CampFormStep.Pricing, Price = 5000, Currency = "CZK" });
        _dispatcher.DispatchedActions.Clear();

        var submitButton = cut.Find("button.bg-primary");
        submitButton.Click();

        Assert.That(_dispatcher.DispatchedActions.OfType<CampFormNextStepAction>().Any(), Is.False);
    }

    [Test]
    public void Step4_BackButton_DispatchesPreviousStep()
    {
        var cut = RenderStep4();
        _dispatcher.DispatchedActions.Clear();

        var buttons = cut.FindAll("button");
        var backButton = buttons.First(b => b.TextContent.Trim() == "Zpět");
        backButton.Click();

        Assert.That(_dispatcher.DispatchedActions, Has.Some.TypeOf<CampFormPreviousStepAction>());
    }

    [Test]
    public void Step4_BackButton_PreservesData()
    {
        var state = new CampFormState
        {
            CurrentStep = CampFormStep.Pricing,
            Price = 5000,
            Currency = "EUR"
        };
        var cut = RenderStep4(state);
        _dispatcher.DispatchedActions.Clear();

        var buttons = cut.FindAll("button");
        var backButton = buttons.First(b => b.TextContent.Trim() == "Zpět");
        backButton.Click();

        Assert.That(_dispatcher.DispatchedActions, Has.Some.TypeOf<CampFormPreviousStepAction>());
        Assert.That(_dispatcher.DispatchedActions.OfType<ResetCampFormAction>().Any(a => true), Is.False);
    }

    [Test]
    public void Step4_PreviousSteps_AreClickableAsCompleted()
    {
        var cut = RenderStep4();

        var stepButtons = cut.FindAll("button[aria-label*='dokončeno']");
        Assert.That(stepButtons.Count, Is.GreaterThanOrEqualTo(3));
    }

    // ============================================================
    // LEAVING THE FORM
    // ============================================================

    // A filled in form lives only in the store: the menu or the browser's back would throw it away, questions included.
    [Test]
    public void LeavingAFilledInForm_AsksFirst_AndLeaveNavigates()
    {
        var navigation = _ctx.Services.GetRequiredService<NavigationManager>();
        var cut = Render();
        var start = navigation.Uri;
        _campCreateState.SetState(new CampFormState
        {
            CurrentStep = CampFormStep.Application,
            CustomFields = [new CreateCustomFieldRequest { FieldType = CustomFieldType.ShortText, Label = "Velikost trička" }]
        });

        cut.InvokeAsync(() => navigation.NavigateTo("/organizer/camps"));
        cut.WaitForAssertion(() => Assert.That(cut.Find("[role='dialog']").TextContent, Does.Contain("Odejít bez vytvoření?")));
        Assert.That(navigation.Uri, Is.EqualTo(start));

        cut.Find("[role='dialog'] [data-confirm]").Click();
        cut.WaitForAssertion(() => Assert.That(navigation.Uri, Does.EndWith("/organizer/camps")));
    }

    [Test]
    public void LeavingAnEmptyForm_DoesNotAsk()
    {
        var navigation = _ctx.Services.GetRequiredService<NavigationManager>();
        var cut = Render();

        cut.InvokeAsync(() => navigation.NavigateTo("/organizer/camps"));

        cut.WaitForAssertion(() => Assert.That(navigation.Uri, Does.EndWith("/organizer/camps")));
        Assert.That(cut.FindAll("[role='dialog']"), Is.Empty);
    }
}
