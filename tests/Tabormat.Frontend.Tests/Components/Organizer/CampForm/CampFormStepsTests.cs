using Bunit;
using Fluxor;
using Microsoft.Extensions.DependencyInjection;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Components.Organizer.CampForm;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Store.CampForm;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;

namespace Tabormat.Frontend.Tests.Components.Organizer.CampForm;

/// <summary>
/// The steps of the camp form, rendered on their own: what each step shows for the form state and the parameters
/// the page passes, and which action its fields dispatch. Cases taken from both pages run in both modes
/// (<see cref="CampFormMode.Create"/> starts from an empty form, <see cref="CampFormMode.Edit"/> from a loaded camp);
/// a case pinned to one mode is a behaviour only that page has. The wizard frame, the step navigation (validation,
/// saving) and how a page feeds the form are in Pages/Organizer/CampCreateTests and CampEditTests.
/// </summary>
[TestFixture]
public class CampFormStepsTests
{
    private const CampFormMode Create = CampFormMode.Create;
    private const CampFormMode Edit = CampFormMode.Edit;

    private static readonly Guid TestCampId = Guid.NewGuid();

    // What CampCreate passes as MinStartDate: tomorrow in the Prague calendar of TestClock.
    private static readonly DateOnly CreateMinStartDate = TestClock.Today.AddDays(1);

    private BunitContext _ctx = null!;
    private RecordingDispatcher _dispatcher = null!;

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _dispatcher = new RecordingDispatcher();
        _ctx.Services.AddSingleton<IDispatcher>(_dispatcher);
        _ctx.Services.AddSingleton(new ApiUrlProvider("http://localhost:5269"));
        _ctx.Services.AddSingleton<IInstanceFeatures>(new FakeInstanceFeatures());
    }

    [TearDown]
    public void TearDown()
    {
        _ctx.Dispose();
    }

    /// <summary>The camp CampEdit has loaded.</summary>
    private static CampFormState Loaded() => new()
    {
        CampId = TestCampId,
        IsLoading = false,
        Name = "Letní tábor 2024",
        Description = "Popis tábora",
        WebsiteUrl = "https://tabor.cz",
        PhotoUrl = "https://tabor.cz/photo.jpg",
        StartDate = new DateOnly(2025, 7, 1),
        EndDate = new DateOnly(2025, 7, 14),
        Location = "Sázava",
        Capacity = 30,
        MinAge = 6,
        MaxAge = 15,
        Price = 5000m,
        Currency = "CZK"
    };

    /// <summary>The form each page starts from: an empty one on create, the loaded camp on edit.</summary>
    private static CampFormState StateFor(CampFormMode mode, int step = 0) =>
        (mode == Create ? new CampFormState() : Loaded()) with { CurrentStep = step };

    /// <summary>Renders the steps with the parameters the page of <paramref name="mode"/> passes.</summary>
    private IRenderedComponent<CampFormSteps> Render(CampFormMode mode, CampFormState? form = null)
    {
        var state = form ?? StateFor(mode);
        return _ctx.Render<CampFormSteps>(p => p
            .Add(x => x.Form, state)
            .Add(x => x.Mode, mode)
            .Add(x => x.MinStartDate, mode == Create ? CreateMinStartDate : null));
    }

    private IRenderedComponent<CampFormSteps> RenderStep(CampFormMode mode, int step) => Render(mode, StateFor(mode, step));

    // ============================================================
    // STEP 1 - BASIC INFO: RENDERING
    // ============================================================

    [TestCase(Create)]
    [TestCase(Edit)]
    public void Step1_RendersHeading(CampFormMode mode)
    {
        var cut = Render(mode);

        Assert.That(cut.Markup, Does.Contain("Základní informace"));
    }

    [TestCase(Create, "Začněme základními údaji")]
    [TestCase(Edit, "Upravte základní údaje")]
    public void Step1_RendersSubheading(CampFormMode mode, string subheading)
    {
        var cut = Render(mode);

        Assert.That(cut.Markup, Does.Contain(subheading));
    }

    [Test]
    public void RendersNameField()
    {
        var cut = Render(Create);

        Assert.That(cut.Markup, Does.Contain("Název tábora"));
    }

    [Test]
    public void NameField_HasPlaceholder()
    {
        var cut = Render(Create);

        Assert.That(cut.Markup, Does.Contain("placeholder=\"např. Letní přírodovědný tábor\""));
    }

    // UX review B-233: the adjective of the example agrees with the type (not "přírodovědný soustředění / akce").
    [TestCase(EventType.Camp, "např. Letní přírodovědný tábor")]
    [TestCase(EventType.Training, "např. Letní přírodovědné soustředění")]
    [TestCase(EventType.Other, "např. Letní přírodovědná akce")]
    public void NamePlaceholder_AgreesWithTheEventType(EventType type, string expected)
    {
        var cut = Render(Create, new CampFormState { EventType = type });

        Assert.That(cut.Find("input[placeholder^='např.']").GetAttribute("placeholder"), Is.EqualTo(expected));
    }

    [Test]
    public void NamePlaceholder_HasNoYear()
    {
        var cut = Render(Edit);

        Assert.That(cut.Find("input[placeholder^='např.']").GetAttribute("placeholder"), Is.EqualTo("např. Letní přírodovědný tábor"));
    }

    [Test]
    public void NameField_IsRequired()
    {
        var cut = Render(Create);

        // Required fields show asterisk
        var labels = cut.FindAll("label");
        var nameLabel = labels.FirstOrDefault(l => l.TextContent.Contains("Název tábora"));
        Assert.That(nameLabel, Is.Not.Null);
        Assert.That(nameLabel!.InnerHtml, Does.Contain("text-status-error-text"));
    }

    [Test]
    public void RendersDescriptionField()
    {
        var cut = Render(Create);

        Assert.That(cut.Markup, Does.Contain("Popis"));
    }

    [Test]
    public void DescriptionField_HasPlaceholder()
    {
        var cut = Render(Create);

        Assert.That(cut.Markup, Does.Contain("Popište aktivity tábora"));
    }

    [Test]
    public void DescriptionField_HasCharacterCounter()
    {
        var cut = Render(Create);

        Assert.That(cut.Markup, Does.Contain("0/2000"));
    }

    [Test]
    public void RendersPhotoUpload()
    {
        var cut = Render(Create);

        Assert.That(cut.Markup, Does.Contain("Fotky tábora"));
    }

    [Test]
    public void PhotoUpload_ShowsDragDropText()
    {
        var cut = Render(Create);

        Assert.That(cut.Markup, Does.Contain("Klikněte pro nahrání nebo přetáhněte soubor"));
    }

    [Test]
    public void PhotoUpload_ShowsAcceptedTypes()
    {
        var cut = Render(Create);

        Assert.That(cut.Markup, Does.Contain("max. 5 MB"));
    }

    [TestCase(Create)]
    [TestCase(Edit)]
    public void PhotoUpload_AcceptsOnlyJpgPng(CampFormMode mode)
    {
        var cut = Render(mode);

        Assert.That(cut.Markup, Does.Contain(".jpg"));
        Assert.That(cut.Markup, Does.Contain(".jpeg"));
        Assert.That(cut.Markup, Does.Contain(".png"));
        Assert.That(cut.Markup, Does.Not.Contain(".svg"));
        Assert.That(cut.Markup, Does.Not.Contain(".gif"));
    }

    [TestCase(Create)]
    [TestCase(Edit)]
    public void PhotoUpload_AcceptsMultiplePhotosButOnlyOnePoster(CampFormMode mode)
    {
        var cut = Render(mode);
        var inputs = cut.FindAll("input[type='file']");
        Assert.That(inputs[0].HasAttribute("multiple"), Is.True);
        Assert.That(inputs[0].GetAttribute("accept"), Does.Not.Contain(".pdf"));
        Assert.That(inputs[1].HasAttribute("multiple"), Is.False);
        Assert.That(inputs[1].GetAttribute("accept"), Does.Contain(".pdf"));
    }

    [Test]
    public void PhotoUpload_ShowsBothSelectedPhotos_AndReplacesOnlyTheChosenPreview()
    {
        var cut = Render(Create);
        BrowserFiles.SelectInto(cut, "input[type='file']",
            new FakeBrowserFile("first.png", "image/png", 1, [1]),
            new FakeBrowserFile("second.png", "image/png", 1, [2]));
        var previews = cut.FindAll("[data-gallery-photo] img");
        Assert.That(previews.Count, Is.EqualTo(2));
        var before = previews.Select(p => p.GetAttribute("src")).ToArray();
        BrowserFiles.Select(cut, "[data-gallery-photo]", new FakeBrowserFile("third.png", "image/png", 1, [3]));
        var after = cut.FindAll("[data-gallery-photo] img").Select(p => p.GetAttribute("src")).ToArray();
        Assert.That(after, Has.Length.EqualTo(2));
        Assert.That(after[0], Is.Not.EqualTo(before[0]));
        Assert.That(after[1], Is.EqualTo(before[1]));
    }

    [Test]
    public void PhotoUpload_OnDemo_RejectsOversizeButKeepsOtherSelectedFiles()
    {
        _ctx.Services.AddSingleton<IInstanceFeatures>(new FakeInstanceFeatures { Demo = new DemoInfoResponse() });
        var cut = Render(Create);
        BrowserFiles.SelectInto(cut, "#camp-photos", new FakeBrowserFile("large.png", "image/png", 2 * 1024 * 1024 + 1),
            new FakeBrowserFile("ok.png", "image/png", 1, [1]));
        Assert.That(cut.Find("[role=alert]").TextContent, Does.Contain("large.png").And.Contain("2 MB"));
        Assert.That(cut.FindAll("[data-gallery-photo] img"), Has.Count.EqualTo(1));
    }

    [Test]
    public void PhotoUpload_CapsAtTenAndRemovingTheLastAllowsANewSelection()
    {
        var cut = Render(Create);
        BrowserFiles.SelectInto(cut, "#camp-photos", Enumerable.Range(1, 11).Select(i => new FakeBrowserFile($"{i}.png", "image/png", 1, [1])).ToArray());
        Assert.That(cut.FindAll("[data-gallery-photo]"), Has.Count.EqualTo(10));
        Assert.That(cut.FindAll("#camp-photos"), Is.Empty);
        for (var i = 0; i < 10; i++) cut.FindAll("button").First(b => b.TextContent.Trim() == "Odebrat").Click();
        Assert.That(cut.FindAll("[data-gallery-photo]"), Is.Empty);
        Assert.That(cut.FindAll("#camp-photos"), Has.Count.EqualTo(1));
    }

    [TestCase(Create)]
    [TestCase(Edit)]
    public void PhotoUpload_DistinguishesPublicMediaFromInstructions(CampFormMode mode)
    {
        var cut = Render(mode);

        Assert.That(cut.Markup, Does.Contain("Fotky tábora"));
        Assert.That(cut.Markup, Does.Contain("Pokyny jen pro přihlášené sem nepatří"));
    }

    [Test]
    public void RendersWebsiteUrlField()
    {
        var cut = Render(Create);

        Assert.That(cut.Markup, Does.Contain("URL webu"));
    }

    [Test]
    public void WebsiteUrlField_HasPlaceholder()
    {
        var cut = Render(Create);

        Assert.That(cut.Markup, Does.Contain("https://www.vas-tabor.cz"));
    }

    [Test]
    public void WebsiteUrlField_HasHelperText()
    {
        var cut = Render(Create);

        Assert.That(cut.Markup, Does.Contain("Volitelné – odkaz na web tábora"));
    }

    // ============================================================
    // STEP 1 - BASIC INFO: STATE BINDING AND FIELD INTERACTION
    // ============================================================

    [TestCase(Create)]
    [TestCase(Edit)]
    public void NameField_ShowsValueFromState(CampFormMode mode)
    {
        var cut = Render(mode, StateFor(mode) with { Name = "Letní tábor 2024" });

        Assert.That(cut.Markup, Does.Contain("Název tábora"));
        Assert.That(cut.Find("input[type='text']").GetAttribute("value"), Is.EqualTo("Letní tábor 2024"));
        var nameInput = cut.FindAll("input[type='text']").First();
        Assert.That(nameInput.GetAttribute("value"), Is.EqualTo("Letní tábor 2024"));
    }

    [TestCase(Create, "Můj popis")]
    [TestCase(Edit, "Popis tábora")]
    public void DescriptionField_ShowsValueFromState(CampFormMode mode, string description)
    {
        var cut = Render(mode, StateFor(mode) with { Description = description });

        Assert.That(cut.Markup, Does.Contain("Popis"));
        var textarea = cut.Find("textarea");
        Assert.That(textarea.TextContent, Does.Contain(description));
    }

    [TestCase(Create)]
    [TestCase(Edit)]
    public void WebsiteUrlField_ShowsValueFromState(CampFormMode mode)
    {
        var cut = Render(mode, StateFor(mode) with { WebsiteUrl = "https://tabor.cz" });

        Assert.That(cut.Markup, Does.Contain("URL webu"));
        var inputs = cut.FindAll("input[type='url']");
        Assert.That(inputs.Count, Is.GreaterThanOrEqualTo(1));
        Assert.That(inputs[0].GetAttribute("value"), Is.EqualTo("https://tabor.cz"));
        var urlInput = cut.Find("input[type='url']");
        Assert.That(urlInput.GetAttribute("value"), Is.EqualTo("https://tabor.cz"));
    }

    [TestCase(Create, "Nový tábor")]
    [TestCase(Edit, "Nový název")]
    public void NameInput_DispatchesSetCampNameAction(CampFormMode mode, string typed)
    {
        var cut = Render(mode);
        _dispatcher.DispatchedActions.Clear();

        var nameInput = cut.FindAll("input[type='text']").First();
        nameInput.Input(typed);

        Assert.That(_dispatcher.DispatchedActions, Has.Some.TypeOf<SetCampNameAction>());
        var action = _dispatcher.DispatchedActions.OfType<SetCampNameAction>().Last();
        Assert.That(action.Name, Is.EqualTo(typed));
    }

    [TestCase(Create, "Popis tábora")]
    [TestCase(Edit, "Nový popis")]
    public void DescriptionInput_DispatchesSetCampDescriptionAction(CampFormMode mode, string typed)
    {
        var cut = Render(mode);
        _dispatcher.DispatchedActions.Clear();

        var textarea = cut.Find("textarea");
        textarea.Input(typed);

        Assert.That(_dispatcher.DispatchedActions, Has.Some.TypeOf<SetCampDescriptionAction>());
        var action = _dispatcher.DispatchedActions.OfType<SetCampDescriptionAction>().Last();
        Assert.That(action.Description, Is.EqualTo(typed));
    }

    [TestCase(Create, "https://tabor.cz")]
    [TestCase(Edit, "https://novy.cz")]
    public void WebsiteUrlInput_DispatchesSetCampWebsiteUrlAction(CampFormMode mode, string typed)
    {
        var cut = Render(mode);
        _dispatcher.DispatchedActions.Clear();

        var urlInput = cut.Find("input[type='url']");
        urlInput.Input(typed);

        Assert.That(_dispatcher.DispatchedActions, Has.Some.TypeOf<SetCampWebsiteUrlAction>());
        var action = _dispatcher.DispatchedActions.OfType<SetCampWebsiteUrlAction>().Last();
        Assert.That(action.WebsiteUrl, Is.EqualTo(typed));
    }

    [Test]
    public void DescriptionCounter_ShowsCurrentLength()
    {
        var cut = Render(Create, new CampFormState { Description = "Test" });

        Assert.That(cut.Markup, Does.Contain("4/2000"));
    }

    [Test]
    public void DescriptionCounter_ShowsZeroWhenEmpty()
    {
        var cut = Render(Create, new CampFormState { Description = null });

        Assert.That(cut.Markup, Does.Contain("0/2000"));
    }

    // ============================================================
    // STEP 1 - EVENT TYPE
    // ============================================================

    [TestCase(Create)]
    [TestCase(Edit)]
    public void Step1_RendersEventTypeSelect(CampFormMode mode)
    {
        var cut = Render(mode);

        Assert.That(cut.Markup, Does.Contain("Typ akce"));
    }

    [TestCase(Create)]
    [TestCase(Edit)]
    public void Step1_EventTypeSelect_HasThreeOptions(CampFormMode mode)
    {
        var cut = Render(mode);

        var container = cut.Find("[data-event-type]");
        var options = container.QuerySelectorAll("option");
        Assert.That(options.Count, Is.EqualTo(3));
    }

    [TestCase(Create)]
    [TestCase(Edit)]
    public void Step1_EventTypeSelect_HasCorrectLabels(CampFormMode mode)
    {
        var cut = Render(mode);

        var container = cut.Find("[data-event-type]");
        var html = container.InnerHtml;
        Assert.That(html, Does.Contain("Tábor"));
        Assert.That(html, Does.Contain("Soustředění"));
        Assert.That(html, Does.Contain("Jiná akce"));
    }

    [Test]
    public void Step1_EventTypeSelect_DefaultIsCamp()
    {
        var cut = Render(Create);

        var container = cut.Find("[data-event-type]");
        var select = container.QuerySelector("select");
        Assert.That(select!.GetAttribute("value"), Is.EqualTo("Camp"));
    }

    [TestCase(Create, "Training", EventType.Training)]
    [TestCase(Edit, "Other", EventType.Other)]
    public void Step1_EventTypeSelect_DispatchesAction(CampFormMode mode, string chosen, EventType expected)
    {
        var cut = Render(mode);
        _dispatcher.DispatchedActions.Clear();

        var container = cut.Find("[data-event-type]");
        var select = container.QuerySelector("select");
        select!.Change(chosen);

        Assert.That(_dispatcher.DispatchedActions, Has.Some.TypeOf<SetCampEventTypeAction>());
        var action = _dispatcher.DispatchedActions.OfType<SetCampEventTypeAction>().Last();
        Assert.That(action.EventType, Is.EqualTo(expected));
    }

    // Create: the selected value (Other, Training); edit: the type of the loaded camp.
    [TestCase(Create, EventType.Other, "Other")]
    [TestCase(Create, EventType.Training, "Training")]
    [TestCase(Edit, EventType.Training, "Training")]
    public void Step1_EventTypeSelect_ShowsTheTypeFromState(CampFormMode mode, EventType eventType, string expected)
    {
        var cut = Render(mode, StateFor(mode) with { EventType = eventType });

        var container = cut.Find("[data-event-type]");
        var select = container.QuerySelector("select");
        Assert.That(select!.GetAttribute("value"), Is.EqualTo(expected));
    }

    // ============================================================
    // STEP 1 - TERMS & CONDITIONS
    // ============================================================

    [TestCase(Create)]
    [TestCase(Edit)]
    public void Step1_RendersTermsEnabledCheckbox(CampFormMode mode)
    {
        var cut = Render(mode);

        Assert.That(cut.Markup, Does.Contain("Vyžadovat souhlas s podmínkami tábora"));
    }

    // Create: unchecked by default; edit: as the loaded camp has it.
    [TestCase(Create, false)]
    [TestCase(Edit, false)]
    [TestCase(Edit, true)]
    public void Step1_TermsEnabledCheckbox_ShowsTheStateValue(CampFormMode mode, bool termsEnabled)
    {
        var form = mode == Create ? new CampFormState() : Loaded() with { TermsEnabled = termsEnabled };
        var cut = Render(mode, form);

        var container = cut.Find("[data-terms-enabled]");
        var checkbox = container.QuerySelector("input[type='checkbox']");
        Assert.That(checkbox, Is.Not.Null);
        Assert.That(checkbox!.HasAttribute("checked"), Is.EqualTo(termsEnabled));
    }

    [TestCase(Create)]
    [TestCase(Edit)]
    public void Step1_TermsEnabledCheckbox_DispatchesAction(CampFormMode mode)
    {
        var cut = Render(mode);
        _dispatcher.DispatchedActions.Clear();

        var container = cut.Find("[data-terms-enabled]");
        var checkbox = container.QuerySelector("input[type='checkbox']");
        checkbox!.Change(true);

        Assert.That(_dispatcher.DispatchedActions, Has.Some.TypeOf<SetCampTermsEnabledAction>());
        var action = _dispatcher.DispatchedActions.OfType<SetCampTermsEnabledAction>().Last();
        Assert.That(action.TermsEnabled, Is.True);
    }

    [TestCase(Create)]
    [TestCase(Edit)]
    public void Step1_TermsTextarea_HiddenWhenTermsDisabled(CampFormMode mode)
    {
        var cut = Render(mode, StateFor(mode) with { TermsEnabled = false });

        var termsText = cut.FindAll("[data-terms-text]");
        Assert.That(termsText, Is.Empty);
    }

    [TestCase(Create)]
    [TestCase(Edit)]
    public void Step1_TermsTextarea_VisibleWhenTermsEnabled(CampFormMode mode)
    {
        var cut = Render(mode, StateFor(mode) with { TermsEnabled = true });

        var termsText = cut.Find("[data-terms-text]");
        Assert.That(termsText, Is.Not.Null);
        Assert.That(cut.Markup, Does.Contain("Text podmínek"));
    }

    [TestCase(Create)]
    [TestCase(Edit)]
    public void Step1_TermsTextarea_DispatchesAction(CampFormMode mode)
    {
        var cut = Render(mode, StateFor(mode) with { TermsEnabled = true });
        _dispatcher.DispatchedActions.Clear();

        var container = cut.Find("[data-terms-text]");
        var textarea = container.QuerySelector("textarea");
        textarea!.Input("Test podmínky tábora");

        Assert.That(_dispatcher.DispatchedActions, Has.Some.TypeOf<SetCampTermsTextAction>());
        var action = _dispatcher.DispatchedActions.OfType<SetCampTermsTextAction>().Last();
        Assert.That(action.TermsText, Is.EqualTo("Test podmínky tábora"));
    }

    [Test]
    public void Step1_TermsTextarea_PrefilledWithExistingText()
    {
        var cut = Render(Edit, Loaded() with { TermsEnabled = true, TermsText = "Existující podmínky" });

        var container = cut.Find("[data-terms-text]");
        var textarea = container.QuerySelector("textarea");
        Assert.That(textarea, Is.Not.Null);
        Assert.That(textarea!.GetAttribute("value") ?? textarea.TextContent, Does.Contain("Existující podmínky"));
    }

    [TestCase(Create)]
    [TestCase(Edit)]
    public void Step1_TermsSection_HasSectionHeader(CampFormMode mode)
    {
        var cut = Render(mode);

        Assert.That(cut.Markup, Does.Contain("Podmínky tábora"));
    }

    [Test]
    public void Step1_TermsSection_HasHelperText()
    {
        var cut = Render(Create);

        Assert.That(cut.Markup, Does.Contain("Při přihlášce bude nutné odsouhlasit podmínky tábora"));
    }

    // ============================================================
    // VALIDATION ERRORS AND THE ERROR ALERT
    // ============================================================

    // A validation error is tied to its own field (aria-invalid + aria-describedby), on every step.
    [TestCase(Create, 0, "Name", "Název tábora je povinný", "Název tábora")]
    [TestCase(Create, 1, "StartDate", "Datum zahájení je povinné", "Datum zahájení")]
    [TestCase(Create, 1, "EndDate", "Datum ukončení je povinné", "Datum ukončení")]
    [TestCase(Create, 1, "Location", "Místo konání je povinné", "Místo konání")]
    [TestCase(Create, 2, "Capacity", "Kapacita je povinná a musí být alespoň 1", "Kapacita")]
    [TestCase(Create, 2, "MinAge", "Minimální věk nesmí být vyšší než maximální věk", "Minimální věk")]
    [TestCase(Create, CampFormStep.Pricing, "Price", "Cena je povinná a musí být větší než 0", "Cena (Kč)")]
    [TestCase(Edit, 0, "Name", "Název tábora je povinný", "Název tábora")]
    public void ValidationError_IsTiedToItsField(CampFormMode mode, int step, string key, string message, string fieldLabel)
    {
        var form = mode == Create
            ? new CampFormState { CurrentStep = step }
            : Loaded() with { CurrentStep = step, Name = "" };
        var cut = Render(mode, form with { ValidationErrors = new Dictionary<string, string> { { key, message } } });

        Assert.That(FieldError.OfLabel(cut, fieldLabel), Is.EqualTo(message));
        Assert.That(cut.FindAll("[aria-invalid='true']"), Has.Count.EqualTo(1), "only that field is invalid");
    }

    [TestCase(Create, 0)]
    [TestCase(Create, 1)]
    [TestCase(Create, 2)]
    [TestCase(Create, CampFormStep.Application)]
    [TestCase(Create, CampFormStep.Pricing)]
    [TestCase(Edit, 0)]
    public void DoesNotShowErrorAlert_WhenNoError(CampFormMode mode, int step)
    {
        var cut = Render(mode, StateFor(mode, step) with { ErrorMessage = null });

        var alerts = cut.FindAll("[role='alert']");
        Assert.That(alerts.Count, Is.EqualTo(0));
    }

    [TestCase(Create, 0, "Nepodařilo se vytvořit tábor.")]
    [TestCase(Create, 1, "Nastala neočekávaná chyba. Zkuste to prosím znovu.")]
    [TestCase(Create, 2, "Nastala neočekávaná chyba. Zkuste to prosím znovu.")]
    [TestCase(Create, CampFormStep.Pricing, "Nepodařilo se vytvořit tábor.")]
    [TestCase(Edit, 0, "Něco se pokazilo")]
    public void ShowsErrorAlert_WhenErrorMessageSet(CampFormMode mode, int step, string message)
    {
        var cut = Render(mode, StateFor(mode, step) with { ErrorMessage = message });

        Assert.That(cut.Markup, Does.Contain(message));
        Assert.That(cut.Markup, Does.Contain("role=\"alert\""));
        var alert = cut.Find("[role='alert']");
        Assert.That(alert.TextContent, Does.Contain(message));
    }

    // ============================================================
    // STEP 2 - DATES & LOGISTICS
    // ============================================================

    [TestCase(Create)]
    [TestCase(Edit)]
    public void Step2_RendersHeading(CampFormMode mode)
    {
        var cut = RenderStep(mode, 1);

        Assert.That(cut.Markup, Does.Contain("Termíny a logistika"));
        var headings = cut.FindAll("h1");
        var heading = headings.First(h => h.TextContent.Contains("Termíny a logistika"));
        Assert.That(heading, Is.Not.Null);
    }

    [TestCase(Create, "Nastavte datum a místo konání")]
    [TestCase(Edit, "Upravte datum a místo")]
    public void Step2_RendersSubheading(CampFormMode mode, string subheading)
    {
        var cut = RenderStep(mode, 1);

        Assert.That(cut.Markup, Does.Contain(subheading));
    }

    // ===== Step 2: the registration schedule (B-014) =====

    // "Otevřít registraci od / do" is on the dates step (with the end date the closing must fit in), both optional.
    [TestCase(Create)]
    [TestCase(Edit)]
    public void Step2_HasTheRegistrationSchedule_AsTwoOptionalPragueTimes(CampFormMode mode)
    {
        var cut = RenderStep(mode, 1);

        var section = cut.Find("[data-registration-schedule-fields]");
        Assert.Multiple(() =>
        {
            Assert.That(section.QuerySelector("h3")!.TextContent.Trim(), Is.EqualTo("Plán registrace"));
            Assert.That(section.QuerySelectorAll("label").Select(l => l.TextContent.Trim()),
                Is.EqualTo(new[] { "Otevřít registraci od", "Otevřít registraci do" }));
            Assert.That(section.QuerySelectorAll("input[type='datetime-local']"), Has.Length.EqualTo(2));
            Assert.That(section.QuerySelectorAll("[aria-required]"), Is.Empty, "optional");
            Assert.That(section.TextContent, Does.Contain("český čas"));
        });
    }

    [Test]
    public void Step2_ShowsTheLoadedScheduleInPragueTime()
    {
        var cut = Render(Edit, StateFor(Edit, 1) with
        {
            RegistrationOpenFrom = new DateTime(2027, 3, 1, 7, 0, 0, DateTimeKind.Utc),
            RegistrationOpenTo = new DateTime(2027, 6, 30, 21, 59, 0, DateTimeKind.Utc)
        });

        Assert.That(cut.FindAll("input[type='datetime-local']").Select(i => i.GetAttribute("value")),
            Is.EqualTo(new[] { "2027-03-01T08:00", "2027-06-30T23:59" }));
    }

    [Test]
    public void Step2_PickingTheTimes_DispatchesThemAsUtc()
    {
        var cut = RenderStep(Create, 1);

        var inputs = cut.FindAll("input[type='datetime-local']");
        inputs[0].Change("2027-03-01T08:00");
        inputs[1].Change("2027-06-30T23:59");

        Assert.That(_dispatcher.DispatchedActions.OfType<SetCampRegistrationOpenFromAction>().Single().RegistrationOpenFrom,
            Is.EqualTo(new DateTime(2027, 3, 1, 7, 0, 0, DateTimeKind.Utc)));
        Assert.That(_dispatcher.DispatchedActions.OfType<SetCampRegistrationOpenToAction>().Single().RegistrationOpenTo,
            Is.EqualTo(new DateTime(2027, 6, 30, 21, 59, 0, DateTimeKind.Utc)));
    }

    [Test]
    public void Step2_ClearingTheClosing_DispatchesNoClosing()
    {
        var cut = Render(Edit, StateFor(Edit, 1) with { RegistrationOpenTo = new DateTime(2027, 6, 30, 21, 59, 0, DateTimeKind.Utc) });

        cut.Find("[data-datetime-clear]").Click();

        Assert.That(_dispatcher.DispatchedActions.OfType<SetCampRegistrationOpenToAction>().Single().RegistrationOpenTo, Is.Null);
    }

    [Test]
    public void Step2_ScheduleErrors_AreShownAtTheirFields()
    {
        var cut = Render(Create, StateFor(Create, 1) with
        {
            ValidationErrors = new()
            {
                ["RegistrationOpenFrom"] = "Otevření registrace nesmí být v minulosti.",
                ["RegistrationOpenTo"] = "Registrace se musí uzavřít nejpozději v poslední den akce."
            }
        });

        var inputs = cut.FindAll("[data-registration-schedule-fields] input");
        Assert.Multiple(() =>
        {
            Assert.That(inputs.Select(i => i.GetAttribute("aria-invalid")), Is.EqualTo(new[] { "true", "true" }));
            Assert.That(cut.Find($"#{inputs[0].GetAttribute("aria-describedby")}").TextContent.Trim(), Is.EqualTo("Otevření registrace nesmí být v minulosti."));
            Assert.That(cut.Find($"#{inputs[1].GetAttribute("aria-describedby")}").TextContent.Trim(), Is.EqualTo("Registrace se musí uzavřít nejpozději v poslední den akce."));
        });
    }

    [TestCase(Create)]
    [TestCase(Edit)]
    public void Step2_DoesNotRenderStep1Fields(CampFormMode mode)
    {
        var cut = RenderStep(mode, 1);

        Assert.That(cut.Markup, Does.Not.Contain("Základní informace"));
        Assert.That(cut.Markup, Does.Not.Contain("Fotky tábora"));
        Assert.That(cut.Markup, Does.Not.Contain("URL webu"));
    }

    [Test]
    public void Step2_DoesNotShowStep1FormFields()
    {
        var cut = RenderStep(Edit, 1);

        // Step 1 section heading should NOT appear
        Assert.That(cut.Markup, Does.Not.Contain("Základní informace"));
        // But step 2 heading should
        Assert.That(cut.Markup, Does.Contain("Termíny a logistika"));
    }

    [Test]
    public void Step2_RendersStartDateField()
    {
        var cut = RenderStep(Create, 1);

        Assert.That(cut.Markup, Does.Contain("Datum zahájení"));
    }

    [Test]
    public void Step2_StartDate_IsRequired()
    {
        var cut = RenderStep(Create, 1);

        var labels = cut.FindAll("label");
        var startLabel = labels.FirstOrDefault(l => l.TextContent.Contains("Datum zahájení"));
        Assert.That(startLabel, Is.Not.Null);
        Assert.That(startLabel!.InnerHtml, Does.Contain("text-status-error-text"));
    }

    [Test]
    public void Step2_DateFields_HaveOnlyTheNativeCalendarButton()
    {
        var cut = RenderStep(Create, 1);

        // DatePicker no longer draws a decorative calendar icon next to the browser's own picker button.
        Assert.That(cut.FindAll("input[type='date']"), Is.Not.Empty);
        Assert.That(cut.Markup, Does.Not.Contain("calendar_today"));
    }

    [Test]
    public void Step2_StartDate_IsDateInput()
    {
        var cut = RenderStep(Create, 1);

        var dateInputs = cut.FindAll("input[type='date']");
        Assert.That(dateInputs.Count, Is.GreaterThanOrEqualTo(2));
    }

    [Test]
    public void Step2_RendersEndDateField()
    {
        var cut = RenderStep(Create, 1);

        Assert.That(cut.Markup, Does.Contain("Datum ukončení"));
    }

    [Test]
    public void Step2_EndDate_IsRequired()
    {
        var cut = RenderStep(Create, 1);

        var labels = cut.FindAll("label");
        var endLabel = labels.FirstOrDefault(l => l.TextContent.Contains("Datum ukončení"));
        Assert.That(endLabel, Is.Not.Null);
        Assert.That(endLabel!.InnerHtml, Does.Contain("text-status-error-text"));
    }

    [Test]
    public void Step2_RendersLocationField()
    {
        var cut = RenderStep(Create, 1);

        Assert.That(cut.Markup, Does.Contain("Místo konání"));
    }

    [Test]
    public void Step2_LocationField_IsRequired()
    {
        var cut = RenderStep(Create, 1);

        var labels = cut.FindAll("label");
        var locationLabel = labels.FirstOrDefault(l => l.TextContent.Contains("Místo konání"));
        Assert.That(locationLabel, Is.Not.Null);
        Assert.That(locationLabel!.InnerHtml, Does.Contain("text-status-error-text"));
    }

    [Test]
    public void Step2_LocationField_HasPlaceholder()
    {
        var cut = RenderStep(Create, 1);

        Assert.That(cut.Markup, Does.Contain("např. Sázava, Středočeský kraj"));
    }

    [TestCase(Create, "2026-07-25")]
    [TestCase(Edit, "2025-07-01")]
    public void Step2_StartDate_ShowsValueFromState(CampFormMode mode, string isoDate)
    {
        var cut = Render(mode, StateFor(mode, 1) with { StartDate = DateOnly.Parse(isoDate) });

        Assert.That(cut.Markup, Does.Contain("Datum zahájení"));
        var dateInputs = cut.FindAll("input[type='date']");
        Assert.That(dateInputs.Count, Is.GreaterThanOrEqualTo(1));
        Assert.That(dateInputs[0].GetAttribute("value"), Is.EqualTo(isoDate));
    }

    [TestCase(Create, "2026-08-04")]
    [TestCase(Edit, "2025-07-14")]
    public void Step2_EndDate_ShowsValueFromState(CampFormMode mode, string isoDate)
    {
        var cut = Render(mode, StateFor(mode, 1) with { EndDate = DateOnly.Parse(isoDate) });

        var dateInputs = cut.FindAll("input[type='date']");
        Assert.That(dateInputs.Count, Is.GreaterThanOrEqualTo(2));
        Assert.That(dateInputs[1].GetAttribute("value"), Is.EqualTo(isoDate));
    }

    [TestCase(Create)]
    [TestCase(Edit)]
    public void Step2_Location_ShowsValueFromState(CampFormMode mode)
    {
        var cut = Render(mode, StateFor(mode, 1) with { Location = "Sázava" });

        Assert.That(cut.Markup, Does.Contain("Místo konání"));
        var textInputs = cut.FindAll("input[type='text']");
        Assert.That(textInputs.First().GetAttribute("value"), Is.EqualTo("Sázava"));
        var locationInput = textInputs.FirstOrDefault(i => i.GetAttribute("value") == "Sázava");
        Assert.That(locationInput, Is.Not.Null);
    }

    // Create: two months after TestClock's today; edit: a later start of the loaded camp.
    [TestCase(Create, "2026-09-15")]
    [TestCase(Edit, "2025-08-01")]
    public void Step2_StartDateInput_DispatchesSetCampStartDateAction(CampFormMode mode, string typed)
    {
        var cut = RenderStep(mode, 1);
        _dispatcher.DispatchedActions.Clear();

        var dateInputs = cut.FindAll("input[type='date']");
        var startDate = DateOnly.Parse(typed);
        dateInputs[0].Change(typed);

        Assert.That(_dispatcher.DispatchedActions, Has.Some.TypeOf<SetCampStartDateAction>());
        var action = _dispatcher.DispatchedActions.OfType<SetCampStartDateAction>().Last();
        Assert.That(action.StartDate, Is.EqualTo(startDate));
    }

    // Create: two months and two weeks after TestClock's today; edit: a later end of the loaded camp.
    [TestCase(Create, "2026-09-29")]
    [TestCase(Edit, "2025-08-14")]
    public void Step2_EndDateInput_DispatchesSetCampEndDateAction(CampFormMode mode, string typed)
    {
        var cut = RenderStep(mode, 1);
        _dispatcher.DispatchedActions.Clear();

        var dateInputs = cut.FindAll("input[type='date']");
        var endDate = DateOnly.Parse(typed);
        dateInputs[1].Change(typed);

        Assert.That(_dispatcher.DispatchedActions, Has.Some.TypeOf<SetCampEndDateAction>());
        var action = _dispatcher.DispatchedActions.OfType<SetCampEndDateAction>().Last();
        Assert.That(action.EndDate, Is.EqualTo(endDate));
    }

    // O4: typing the year from the keyboard gives change events 0002-…, 0020-…, 0202-…, 2027-…; both fields have a Min
    // (start: tomorrow, end: the start date) that used to replace each intermediate value, so the typed date was lost.
    [Test]
    public void Step2_TypedYear_ReachesTheStoreAsTyped_InBothDateFields()
    {
        var cut = Render(Create, new CampFormState { CurrentStep = 1, StartDate = TestClock.Today.AddMonths(1) });
        _dispatcher.DispatchedActions.Clear();

        foreach (var typed in new[] { "0002-07-15", "0020-07-15", "0202-07-15", "2027-07-15" })
        {
            cut.FindAll("input[type='date']")[0].Change(typed);
            cut.FindAll("input[type='date']")[1].Change(typed);
        }

        Assert.Multiple(() =>
        {
            Assert.That(_dispatcher.DispatchedActions.OfType<SetCampStartDateAction>().Select(a => a.StartDate),
                Is.EqualTo(new DateOnly?[] { new(2, 7, 15), new(20, 7, 15), new(202, 7, 15), new(2027, 7, 15) }));
            Assert.That(_dispatcher.DispatchedActions.OfType<SetCampEndDateAction>().Select(a => a.EndDate),
                Is.EqualTo(new DateOnly?[] { new(2, 7, 15), new(20, 7, 15), new(202, 7, 15), new(2027, 7, 15) }));
        });
    }

    // O4: the end date has Min = the start date; typing its year digit by digit must not be replaced by that minimum.
    [Test]
    public void Step2_TypedEndYear_ReachesTheStoreAsTyped()
    {
        var cut = Render(Edit, Loaded() with { CurrentStep = 1, StartDate = new DateOnly(2027, 7, 1) });
        _dispatcher.DispatchedActions.Clear();

        foreach (var typed in new[] { "0002-07-15", "0020-07-15", "0202-07-15", "2027-07-15" })
        {
            cut.FindAll("input[type='date']")[1].Change(typed);
        }

        Assert.That(_dispatcher.DispatchedActions.OfType<SetCampEndDateAction>().Select(a => a.EndDate),
            Is.EqualTo(new DateOnly?[] { new(2, 7, 15), new(20, 7, 15), new(202, 7, 15), new(2027, 7, 15) }));
    }

    [TestCase(Create, "Sázava")]
    [TestCase(Edit, "Praha")]
    public void Step2_LocationInput_DispatchesSetCampLocationAction(CampFormMode mode, string typed)
    {
        var cut = RenderStep(mode, 1);
        _dispatcher.DispatchedActions.Clear();

        var textInputs = cut.FindAll("input[type='text']");
        textInputs[0].Input(typed);

        Assert.That(_dispatcher.DispatchedActions, Has.Some.TypeOf<SetCampLocationAction>());
        var action = _dispatcher.DispatchedActions.OfType<SetCampLocationAction>().Last();
        Assert.That(action.Location, Is.EqualTo(typed));
    }

    [Test]
    public void Step2_EndDate_MinBoundToStartDate()
    {
        var startDate = TestClock.Today.AddDays(10);
        var cut = Render(Create, new CampFormState { CurrentStep = 1, StartDate = startDate });

        var dateInputs = cut.FindAll("input[type='date']");
        var endDateInput = dateInputs[1];
        Assert.That(endDateInput.GetAttribute("min"), Is.EqualTo(startDate.ToString("yyyy-MM-dd")));
    }

    // ============================================================
    // STEP 3 - AUDIENCE & CAPACITY
    // ============================================================

    [TestCase(Create)]
    [TestCase(Edit)]
    public void Step3_RendersHeading(CampFormMode mode)
    {
        var cut = RenderStep(mode, 2);

        Assert.That(cut.Markup, Does.Contain("Publikum a kapacita"));
        var headings = cut.FindAll("h1");
        var heading = headings.First(h => h.TextContent.Contains("Publikum a kapacita"));
        Assert.That(heading, Is.Not.Null);
    }

    [TestCase(Create, "Nastavte maximální kapacitu a věkové omezení")]
    [TestCase(Edit, "Upravte maximální kapacitu")]
    public void Step3_RendersSubheading(CampFormMode mode, string subheading)
    {
        var cut = RenderStep(mode, 2);

        Assert.That(cut.Markup, Does.Contain(subheading));
    }

    [Test]
    public void Step3_DoesNotRenderStep1Fields()
    {
        var cut = RenderStep(Create, 2);

        Assert.That(cut.Markup, Does.Not.Contain("Základní informace"));
        Assert.That(cut.Markup, Does.Not.Contain("Fotky tábora"));
        Assert.That(cut.Markup, Does.Not.Contain("URL webu"));
    }

    [Test]
    public void Step3_DoesNotRenderStep2Fields()
    {
        var cut = RenderStep(Create, 2);

        // Step 2 form fields should not be rendered
        Assert.That(cut.Markup, Does.Not.Contain("Datum zahájení"));
        Assert.That(cut.Markup, Does.Not.Contain("Datum ukončení"));
        Assert.That(cut.Markup, Does.Not.Contain("Místo konání"));
    }

    [Test]
    public void Step3_DoesNotShowStep2Heading()
    {
        var cut = RenderStep(Edit, 2);

        var headings = cut.FindAll("h1");
        Assert.That(headings.Any(h => h.TextContent.Contains("Termíny a logistika")), Is.False);
        Assert.That(headings.Any(h => h.TextContent.Contains("Publikum a kapacita")), Is.True);
    }

    [Test]
    public void Step3_RendersCapacityField()
    {
        var cut = RenderStep(Create, 2);

        Assert.That(cut.Markup, Does.Contain("Kapacita"));
    }

    [Test]
    public void Step3_CapacityField_IsRequired()
    {
        var cut = RenderStep(Create, 2);

        var labels = cut.FindAll("label");
        var capacityLabel = labels.FirstOrDefault(l => l.TextContent.Contains("Kapacita"));
        Assert.That(capacityLabel, Is.Not.Null);
        Assert.That(capacityLabel!.InnerHtml, Does.Contain("text-status-error-text"));
    }

    [Test]
    public void Step3_CapacityField_HasNumberInput()
    {
        var cut = RenderStep(Create, 2);

        var numberInputs = cut.FindAll("input[type='number']");
        Assert.That(numberInputs.Count, Is.GreaterThanOrEqualTo(1));
    }

    [Test]
    public void Step3_CapacityField_HasMinValue1()
    {
        var cut = RenderStep(Create, 2);

        var numberInputs = cut.FindAll("input[type='number']");
        var capacityInput = numberInputs[0];
        Assert.That(capacityInput.GetAttribute("min"), Is.EqualTo("1"));
    }

    [Test]
    public void Step3_CapacityField_HasSpinnerButtons()
    {
        var cut = RenderStep(Create, 2);

        // NumberSpinner has decrement (remove) and increment (add) buttons
        Assert.That(cut.Markup, Does.Contain("Snížit hodnotu"));
        Assert.That(cut.Markup, Does.Contain("Zvýšit hodnotu"));
    }

    [Test]
    public void Step3_RendersMinAgeField()
    {
        var cut = RenderStep(Create, 2);

        Assert.That(cut.Markup, Does.Contain("Minimální věk"));
    }

    [Test]
    public void Step3_MinAgeField_IsNotRequired()
    {
        var cut = RenderStep(Create, 2);

        var labels = cut.FindAll("label");
        var minAgeLabel = labels.FirstOrDefault(l => l.TextContent.Contains("Minimální věk"));
        Assert.That(minAgeLabel, Is.Not.Null);
        // No asterisk for optional field
        Assert.That(minAgeLabel!.InnerHtml, Does.Not.Contain("text-status-error-text"));
    }

    [Test]
    public void Step3_RendersMaxAgeField()
    {
        var cut = RenderStep(Create, 2);

        Assert.That(cut.Markup, Does.Contain("Maximální věk"));
    }

    [Test]
    public void Step3_MaxAgeField_IsNotRequired()
    {
        var cut = RenderStep(Create, 2);

        var labels = cut.FindAll("label");
        var maxAgeLabel = labels.FirstOrDefault(l => l.TextContent.Contains("Maximální věk"));
        Assert.That(maxAgeLabel, Is.Not.Null);
        // No asterisk for optional field
        Assert.That(maxAgeLabel!.InnerHtml, Does.Not.Contain("text-status-error-text"));
    }

    // Capacity and the two ages; the fourth spinner (the offer days) belongs to the waitlist and is tested below.
    [Test]
    public void Step3_ThreeNumberSpinnerFields()
    {
        var cut = Render(Create, StateFor(Create, 2) with { AllowWaitlist = false });

        var numberInputs = cut.FindAll("input[type='number']");
        Assert.That(numberInputs.Count, Is.EqualTo(3));
    }

    // D-128, D-129: the waitlist is on by default and brings the number of days an offered place is held.
    [TestCase(Create)]
    [TestCase(Edit)]
    public void Step3_WaitlistCheckbox_IsCheckedByDefault_WithTheOfferDays(CampFormMode mode)
    {
        var cut = Render(mode, StateFor(mode, 2) with { WaitlistOfferDays = 5 });

        var checkbox = cut.Find("[data-allow-waitlist] input[type='checkbox']");
        Assert.That(checkbox.HasAttribute("checked"), Is.True);
        Assert.That(cut.Markup, Does.Contain("Čekací listina").And.Contain("jako náhradníci").And.Contain("Uvolněné místo nabídnete vy"));
        var days = cut.Find("[data-waitlist-offer-days] input[type='number']");
        Assert.That(days.GetAttribute("value"), Is.EqualTo("5"));
        Assert.That(days.GetAttribute("min"), Is.EqualTo("1"));
        Assert.That(days.GetAttribute("max"), Is.EqualTo("14"));
    }

    [TestCase(Create)]
    [TestCase(Edit)]
    public void Step3_WithoutAWaitlist_TheOfferDaysAreNotAsked(CampFormMode mode)
    {
        var cut = Render(mode, StateFor(mode, 2) with { AllowWaitlist = false });

        Assert.That(cut.Find("[data-allow-waitlist] input[type='checkbox']").HasAttribute("checked"), Is.False);
        Assert.That(cut.FindAll("[data-waitlist-offer-days]"), Is.Empty);
    }

    [TestCase(Create)]
    [TestCase(Edit)]
    public void Step3_WaitlistCheckbox_DispatchesAction(CampFormMode mode)
    {
        var cut = RenderStep(mode, 2);
        _dispatcher.DispatchedActions.Clear();

        cut.Find("[data-allow-waitlist] input[type='checkbox']").Change(false);

        Assert.That(_dispatcher.DispatchedActions.OfType<SetCampAllowWaitlistAction>().Last().AllowWaitlist, Is.False);
    }

    [Test]
    public void Step3_OfferDays_DispatchesAction_AndShowsItsError()
    {
        var cut = Render(Create, StateFor(Create, 2) with { ValidationErrors = new() { ["WaitlistOfferDays"] = "Platnost nabídky místa musí být 1 až 14 dní" } });
        _dispatcher.DispatchedActions.Clear();

        Assert.That(cut.Find("[data-waitlist-offer-days]").TextContent, Does.Contain("Platnost nabídky místa musí být 1 až 14 dní"));
        cut.Find("[data-waitlist-offer-days] input[type='number']").Change("7");

        Assert.That(_dispatcher.DispatchedActions.OfType<SetCampWaitlistOfferDaysAction>().Last().WaitlistOfferDays, Is.EqualTo(7));
    }

    [TestCase(Create, 42)]
    [TestCase(Edit, 30)]
    public void Step3_Capacity_ShowsValueFromState(CampFormMode mode, int capacity)
    {
        var cut = Render(mode, StateFor(mode, 2) with { Capacity = capacity });

        Assert.That(cut.Markup, Does.Contain("Kapacita"));
        var numberInputs = cut.FindAll("input[type='number']");
        Assert.That(numberInputs.Count, Is.GreaterThanOrEqualTo(1));
        Assert.That(numberInputs[0].GetAttribute("value"), Is.EqualTo(capacity.ToString()));
    }

    [TestCase(Create, 8)]
    [TestCase(Edit, 6)]
    public void Step3_MinAge_ShowsValueFromState(CampFormMode mode, int minAge)
    {
        var cut = Render(mode, StateFor(mode, 2) with { MinAge = minAge });

        Assert.That(cut.Markup, Does.Contain("Minimální věk"));
        var numberInputs = cut.FindAll("input[type='number']");
        Assert.That(numberInputs.Count, Is.GreaterThanOrEqualTo(2));
        Assert.That(numberInputs[1].GetAttribute("value"), Is.EqualTo(minAge.ToString()));
    }

    [TestCase(Create, 16)]
    [TestCase(Edit, 15)]
    public void Step3_MaxAge_ShowsValueFromState(CampFormMode mode, int maxAge)
    {
        var cut = Render(mode, StateFor(mode, 2) with { MaxAge = maxAge });

        Assert.That(cut.Markup, Does.Contain("Maximální věk"));
        var numberInputs = cut.FindAll("input[type='number']");
        Assert.That(numberInputs.Count, Is.GreaterThanOrEqualTo(3));
        Assert.That(numberInputs[2].GetAttribute("value"), Is.EqualTo(maxAge.ToString()));
    }

    [Test]
    public void Step3_Capacity_ShowsTheValueHeldInTheState()
    {
        var cut = RenderStep(Create, 2);

        var numberInputs = cut.FindAll("input[type='number']");
        Assert.That(numberInputs[0].GetAttribute("value"), Is.EqualTo(CampFormState.DefaultCapacity.ToString()));
    }

    [Test]
    public void Step3_MinAge_DefaultsTo0WhenNull()
    {
        var cut = RenderStep(Create, 2);

        var numberInputs = cut.FindAll("input[type='number']");
        Assert.That(numberInputs[1].GetAttribute("value"), Is.EqualTo("0"));
    }

    [Test]
    public void Step3_MaxAge_DefaultsTo0WhenNull()
    {
        var cut = RenderStep(Create, 2);

        var numberInputs = cut.FindAll("input[type='number']");
        Assert.That(numberInputs[2].GetAttribute("value"), Is.EqualTo("0"));
    }

    [TestCase(Create, "25", 25)]
    [TestCase(Edit, "50", 50)]
    public void Step3_CapacityInput_DispatchesSetCampCapacityAction(CampFormMode mode, string typed, int expected)
    {
        var cut = RenderStep(mode, 2);
        _dispatcher.DispatchedActions.Clear();

        var numberInputs = cut.FindAll("input[type='number']");
        numberInputs[0].Change(typed);

        Assert.That(_dispatcher.DispatchedActions, Has.Some.TypeOf<SetCampCapacityAction>());
        var action = _dispatcher.DispatchedActions.OfType<SetCampCapacityAction>().Last();
        Assert.That(action.Capacity, Is.EqualTo(expected));
    }

    [TestCase(Create, "6", 6)]
    [TestCase(Edit, "8", 8)]
    public void Step3_MinAgeInput_DispatchesSetCampMinAgeAction(CampFormMode mode, string typed, int expected)
    {
        var cut = RenderStep(mode, 2);
        _dispatcher.DispatchedActions.Clear();

        var numberInputs = cut.FindAll("input[type='number']");
        numberInputs[1].Change(typed);

        Assert.That(_dispatcher.DispatchedActions, Has.Some.TypeOf<SetCampMinAgeAction>());
        var action = _dispatcher.DispatchedActions.OfType<SetCampMinAgeAction>().Last();
        Assert.That(action.MinAge, Is.EqualTo(expected));
    }

    [TestCase(Create, "15", 15)]
    [TestCase(Edit, "18", 18)]
    public void Step3_MaxAgeInput_DispatchesSetCampMaxAgeAction(CampFormMode mode, string typed, int expected)
    {
        var cut = RenderStep(mode, 2);
        _dispatcher.DispatchedActions.Clear();

        var numberInputs = cut.FindAll("input[type='number']");
        numberInputs[2].Change(typed);

        Assert.That(_dispatcher.DispatchedActions, Has.Some.TypeOf<SetCampMaxAgeAction>());
        var action = _dispatcher.DispatchedActions.OfType<SetCampMaxAgeAction>().Last();
        Assert.That(action.MaxAge, Is.EqualTo(expected));
    }

    [Test]
    public void Step3_CapacityIncrement_DispatchesAction()
    {
        var cut = Render(Create, new CampFormState { CurrentStep = 2, Capacity = 10 });
        _dispatcher.DispatchedActions.Clear();

        var incrementButtons = cut.FindAll("button[aria-label='Zvýšit hodnotu']");
        incrementButtons[0].Click();

        Assert.That(_dispatcher.DispatchedActions, Has.Some.TypeOf<SetCampCapacityAction>());
    }

    [Test]
    public void Step3_CapacityDecrement_DispatchesAction()
    {
        var cut = Render(Create, new CampFormState { CurrentStep = 2, Capacity = 10 });
        _dispatcher.DispatchedActions.Clear();

        var decrementButtons = cut.FindAll("button[aria-label='Snížit hodnotu']");
        decrementButtons[0].Click();

        Assert.That(_dispatcher.DispatchedActions, Has.Some.TypeOf<SetCampCapacityAction>());
    }

    [Test]
    public void Step3_MinAge_ZeroValueDispatchesNull()
    {
        var cut = RenderStep(Create, 2);
        _dispatcher.DispatchedActions.Clear();

        var numberInputs = cut.FindAll("input[type='number']");
        var minAgeInput = numberInputs[1];
        minAgeInput.Change("0");

        Assert.That(_dispatcher.DispatchedActions, Has.Some.TypeOf<SetCampMinAgeAction>());
        var action = _dispatcher.DispatchedActions.OfType<SetCampMinAgeAction>().Last();
        Assert.That(action.MinAge, Is.Null);
    }

    [Test]
    public void Step3_MaxAge_ZeroValueDispatchesNull()
    {
        var cut = RenderStep(Create, 2);
        _dispatcher.DispatchedActions.Clear();

        var numberInputs = cut.FindAll("input[type='number']");
        var maxAgeInput = numberInputs[2];
        maxAgeInput.Change("0");

        Assert.That(_dispatcher.DispatchedActions, Has.Some.TypeOf<SetCampMaxAgeAction>());
        var action = _dispatcher.DispatchedActions.OfType<SetCampMaxAgeAction>().Last();
        Assert.That(action.MaxAge, Is.Null);
    }

    // What the audience step keeps about the applications is who sees the occupancy and the waitlist; what the
    // application asks (the birth number too) is the step „Přihláška“.
    [TestCase(Create)]
    [TestCase(Edit)]
    public void Step3_AsksNothingAboutTheApplicationForm(CampFormMode mode)
    {
        var cut = RenderStep(mode, CampFormStep.Audience);

        Assert.That(cut.FindAll("h3").Select(h => h.TextContent.Trim()), Does.Contain("Obsazenost"));
        Assert.That(cut.Markup, Does.Not.Contain("rodné číslo").IgnoreCase);
    }

    // ============================================================
    // STEP 4 - APPLICATION
    // ============================================================

    // A new camp keeps its questions in the form; nothing is asked of the API (none is registered here).
    [Test]
    public void Step4_Create_HasTheFieldsAndTheQuestionsOfTheForm()
    {
        var cut = Render(Create, StateFor(Create, CampFormStep.Application) with
        {
            CustomFields = [new CreateCustomFieldRequest { FieldType = CustomFieldType.ShortText, Label = "Velikost trička" }],
            ValidationErrors = new() { ["CustomFields"] = "Vlastní pole „Velikost trička“: nejde" }
        });

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindAll("[data-application-fields]"), Has.Count.EqualTo(1));
            Assert.That(cut.Find("[data-custom-field-drafts] [data-field-row]").TextContent, Does.Contain("Velikost trička"));
            Assert.That(cut.Find("[data-custom-fields-error]").TextContent, Does.Contain("nejde"));
            Assert.That(cut.FindAll("[data-custom-fields-saved-at-once]"), Is.Empty);
        });
    }

    // An edited camp has the panel of its detail: the questions exist already and every change is saved at once.
    [Test]
    public void Step4_Edit_HasTheFieldsAndTheSavedQuestions_AndSaysTheyAreSavedAtOnce()
    {
        var api = new CustomFieldsApi();
        _ctx.Services.AddSingleton<ITabormatApiClient>(api);
        _ctx.Services.AddSingleton<INotificationService>(new FakeNotificationService());
        _ctx.Services.AddSingleton<IApiErrorHandler>(new ApiErrorHandler(new FakeNotificationService()));

        var cut = RenderStep(Edit, CampFormStep.Application);

        Assert.Multiple(() =>
        {
            Assert.That(api.AskedFor, Is.EqualTo(TestCampId));
            Assert.That(cut.Find("[data-fields-table] [data-field-row]").TextContent, Does.Contain("Plavec"));
            Assert.That(cut.FindAll("[data-custom-field-drafts]"), Is.Empty);
            Assert.That(cut.Find("[data-custom-fields-saved-at-once]").TextContent, Does.Contain("ukládají hned"));
            Assert.That(cut.Markup, Does.Contain("Změna platí pro přihlášky, které rodiče teprve odešlou"));
        });
    }

    private sealed class CustomFieldsApi : FakeTabormatApiClientBase
    {
        public Guid? AskedFor { get; private set; }

        public override Task<ICollection<CustomFieldResponse>> GetCustomFieldsAsync(Guid campId, CancellationToken ct = default)
        {
            AskedFor = campId;
            return Task.FromResult<ICollection<CustomFieldResponse>>([new CustomFieldResponse { Id = Guid.NewGuid(), Label = "Plavec", FieldType = CustomFieldType.Checkbox }]);
        }
    }

    // ============================================================
    // STEP 5 - PRICING
    // ============================================================

    [TestCase(Create)]
    [TestCase(Edit)]
    public void Step4_RendersHeading(CampFormMode mode)
    {
        var cut = RenderStep(mode, CampFormStep.Pricing);

        // B-027: the step publishes nothing, so it is "Cena", not "Cena a publikování".
        Assert.That(cut.FindAll("h1").Select(h => h.TextContent.Trim()), Is.EqualTo(new[] { "Cena" }));
        Assert.That(cut.Markup, Does.Not.Contain("Cena a publikování"));
    }

    // Create: not "a publikujte pro rodiče" any more — the camp is created with closed registration (the note says so).
    [TestCase(Create, "Nastavte cenu tábora.")]
    [TestCase(Edit, "Upravte cenu tábora.")]
    public void Step4_RendersSubheading(CampFormMode mode, string subheading)
    {
        var cut = RenderStep(mode, CampFormStep.Pricing);

        Assert.That(cut.Markup, Does.Contain(subheading));
        Assert.That(cut.Markup, Does.Not.Contain("publikujte"));
    }

    // D-052: at 0 Kč the price field says what a free event means (no invoices to parents) instead of how to enter it.
    [TestCase(Create)]
    [TestCase(Edit)]
    public void Step4_FreePrice_SaysParentsGetNoInvoices(CampFormMode mode)
    {
        var cut = Render(mode, StateFor(mode, CampFormStep.Pricing) with { Price = 0m });

        Assert.That(cut.Markup, Does.Contain("Akce zdarma: rodičům se nevystavují faktury."));
        Assert.That(cut.Markup, Does.Not.Contain("zadejte 0"));
    }

    [Test]
    public void Step4_DoesNotRenderStep1Fields()
    {
        var cut = RenderStep(Create, CampFormStep.Pricing);

        Assert.That(cut.Markup, Does.Not.Contain("Základní informace"));
        Assert.That(cut.Markup, Does.Not.Contain("Fotky tábora"));
        Assert.That(cut.Markup, Does.Not.Contain("URL webu"));
    }

    [Test]
    public void Step4_DoesNotRenderStep2Fields()
    {
        var cut = RenderStep(Create, CampFormStep.Pricing);

        Assert.That(cut.Markup, Does.Not.Contain("Datum zahájení"));
        Assert.That(cut.Markup, Does.Not.Contain("Datum ukončení"));
        Assert.That(cut.Markup, Does.Not.Contain("Místo konání"));
    }

    [Test]
    public void Step4_DoesNotRenderStep3Fields()
    {
        var cut = RenderStep(Create, CampFormStep.Pricing);

        Assert.That(cut.Markup, Does.Not.Contain("Kapacita"));
        Assert.That(cut.Markup, Does.Not.Contain("Minimální věk"));
        Assert.That(cut.Markup, Does.Not.Contain("Maximální věk"));
    }

    [Test]
    public void Step4_DoesNotShowStep3Heading()
    {
        var cut = RenderStep(Edit, CampFormStep.Pricing);

        var headings = cut.FindAll("h1");
        Assert.That(headings.Any(h => h.TextContent.Contains("Publikum a kapacita")), Is.False);
        Assert.That(headings.Any(h => h.TextContent.Trim() == "Cena"), Is.True);
    }

    [Test]
    public void Step4_RendersPriceField()
    {
        var cut = RenderStep(Create, CampFormStep.Pricing);

        Assert.That(cut.Markup, Does.Contain("Cena"));
    }

    [Test]
    public void Step4_PriceField_IsRequired()
    {
        var cut = RenderStep(Create, CampFormStep.Pricing);

        var labels = cut.FindAll("label");
        var priceLabel = labels.FirstOrDefault(l => l.TextContent.Contains("Cena") && !l.TextContent.Contains("publikování"));
        Assert.That(priceLabel, Is.Not.Null);
        Assert.That(priceLabel!.InnerHtml, Does.Contain("text-status-error-text"));
    }

    [Test]
    public void Step4_PriceField_HasNumberInput()
    {
        var cut = RenderStep(Create, CampFormStep.Pricing);

        var numberInputs = cut.FindAll("input[type='number']");
        Assert.That(numberInputs.Count, Is.GreaterThanOrEqualTo(1));
    }

    [Test]
    public void Step4_PriceField_HasPlaceholder()
    {
        var cut = RenderStep(Create, CampFormStep.Pricing);

        Assert.That(cut.Markup, Does.Contain("např. 5000"));
    }

    [Test]
    public void Step4_PriceHelperText_ShowsKc()
    {
        var cut = RenderStep(Create, CampFormStep.Pricing);

        Assert.That(cut.Markup, Does.Contain("Cena v Kč"));
    }

    [Test]
    public void Step4_PriceField_NamesTheWayToACampForFree()
    {
        var cut = RenderStep(Create, CampFormStep.Pricing);

        Assert.That(cut.Markup, Does.Contain("Akce zdarma: zadejte 0."));
    }

    [TestCase(Create, 4500, "4500")]
    [TestCase(Edit, 5000, "5000")]
    public void Step4_Price_ShowsValueFromState(CampFormMode mode, int price, string expected)
    {
        var cut = Render(mode, StateFor(mode, CampFormStep.Pricing) with { Price = price });

        Assert.That(cut.Markup, Does.Contain("Cena"));
        var numberInput = cut.Find("input[type='number']");
        Assert.That(numberInput.GetAttribute("value"), Is.EqualTo(expected));
    }

    [Test]
    public void Step4_Price_EmptyWhenNull()
    {
        var cut = RenderStep(Create, CampFormStep.Pricing);

        var numberInput = cut.Find("input[type='number']");
        var value = numberInput.GetAttribute("value");
        Assert.That(string.IsNullOrEmpty(value), Is.True);
    }

    [TestCase(Create, "5000", 5000)]
    [TestCase(Edit, "6000", 6000)]
    public void Step4_PriceInput_DispatchesSetCampPriceAction(CampFormMode mode, string typed, int expected)
    {
        var cut = RenderStep(mode, CampFormStep.Pricing);
        _dispatcher.DispatchedActions.Clear();

        var numberInput = cut.Find("input[type='number']");
        numberInput.Input(typed);

        Assert.That(_dispatcher.DispatchedActions, Has.Some.TypeOf<SetCampPriceAction>());
        var action = _dispatcher.DispatchedActions.OfType<SetCampPriceAction>().Last();
        Assert.That(action.Price, Is.EqualTo((decimal)expected));
    }

    [Test]
    public void Step4_PriceInput_DispatchesNull_WhenEmpty()
    {
        var cut = Render(Create, new CampFormState { CurrentStep = CampFormStep.Pricing, Price = 5000 });
        _dispatcher.DispatchedActions.Clear();

        var numberInput = cut.Find("input[type='number']");
        numberInput.Input("");

        Assert.That(_dispatcher.DispatchedActions, Has.Some.TypeOf<SetCampPriceAction>());
        var action = _dispatcher.DispatchedActions.OfType<SetCampPriceAction>().Last();
        Assert.That(action.Price, Is.Null);
    }

    // O11: the number input hands over "4500.50" whatever the culture of the page; cs-CZ parsing dropped it.
    [TestCase(Create)]
    [TestCase(Edit)]
    public void Step4_PriceInput_WithDecimalPoint_DispatchesTheDecimalPrice(CampFormMode mode)
    {
        var cut = RenderStep(mode, CampFormStep.Pricing);
        _dispatcher.DispatchedActions.Clear();

        cut.Find("input[type='number']").Input("4500.50");

        Assert.That(_dispatcher.DispatchedActions.OfType<SetCampPriceAction>().Last().Price, Is.EqualTo(4500.50m));
    }

    // "F0" rounded 4500.5 to 4501 while the state kept 4500.5, and the culture would write "4500,5" (empty in a number input).
    [TestCase(Create)]
    [TestCase(Edit)]
    public void Step4_PriceField_ShowsTheDecimalPriceExactlyAsTheBrowserTakesIt(CampFormMode mode)
    {
        var cut = Render(mode, StateFor(mode, CampFormStep.Pricing) with { Price = 4500.5m });

        Assert.That(cut.Find("input[type='number']").GetAttribute("value"), Is.EqualTo("4500.5"));
    }

    // Nothing is published on create: the camp is created (with registration closed); the edit saves its changes.
    [TestCase(Create, "Vytváření tábora…")]
    [TestCase(Edit, "Ukládání změn...")]
    public void Step4_ShowsLoadingIndicator_WhenSubmitting(CampFormMode mode, string text)
    {
        var cut = Render(mode, StateFor(mode, CampFormStep.Pricing) with { IsSubmitting = true });

        Assert.That(cut.Markup, Does.Contain(text));
        Assert.That(cut.Markup, Does.Contain("progress_activity"));
    }

    [TestCase(Create, "Vytváření tábora")]
    [TestCase(Edit, "Ukládání změn...")]
    public void Step4_DoesNotShowLoading_WhenNotSubmitting(CampFormMode mode, string text)
    {
        var cut = Render(mode, StateFor(mode, CampFormStep.Pricing) with { IsSubmitting = false });

        Assert.That(cut.Markup, Does.Not.Contain(text));
    }

    // ============================================================
    // STEP 4 - "NEŽ OTEVŘETE REGISTRACI" FROM THE SERVER'S READINESS (B-027)
    // ============================================================

    // The conditions are the privacy policy and the consent texts of the organizer.
    private static RegistrationReadinessResponse Readiness(bool policy, bool open = false, bool? consentTexts = null) => new()
    {
        CanOpen = policy && (consentTexts ?? policy),
        IsRegistrationOpen = open,
        Conditions =
        [
            new() { Condition = RegistrationCondition.PrivacyPolicy, IsMet = policy, Message = policy ? "Zásady jsou vyplněné." : "Vyplňte zásady ochrany osobních údajů." },
            new() { Condition = RegistrationCondition.ConsentTexts, IsMet = consentTexts ?? policy, Message = (consentTexts ?? policy) ? "Texty souhlasů jsou vyplněné." : "Vyplňte texty souhlasů." },
        ]
    };

    // The step lists only what the server says is still missing, with links.
    [TestCase(Create)]
    [TestCase(Edit)]
    public void Step4_Readiness_ListsOnlyTheUnmetConditions_WithWhereToFixThem(CampFormMode mode)
    {
        var cut = Render(mode, StateFor(mode, CampFormStep.Pricing) with { Readiness = Readiness(policy: false) });

        var box = cut.Find("[data-before-opening]");
        Assert.Multiple(() =>
        {
            Assert.That(box.QuerySelector("p")!.TextContent.Trim(), Is.EqualTo("Než otevřete registraci"));
            Assert.That(box.QuerySelectorAll("li").Select(li => li.GetAttribute("data-readiness-condition")),
                Is.EqualTo(new[] { "PrivacyPolicy", "ConsentTexts" }));
            Assert.That(box.QuerySelectorAll("a").Select(a => (a.GetAttribute("href"), a.TextContent.Trim())), Is.EqualTo(new[]
            {
                ("/organizer/privacy-policy", "Vyplnit zásady"),
                ("/organizer/privacy-policy#consent-texts", "Vyplnit texty souhlasů"),
            }));
            Assert.That(box.TextContent, Does.Contain("Vyplňte zásady ochrany osobních údajů."));
        });
    }

    // Leaving the form loses what was filled in (D-076): the links open in a new tab, and a new camp is told it is created
    // with closed registration that opens in the detail. The edit says nothing extra.
    [TestCase(Create, "Tábor vznikne s uzavřenou registrací. Otevřete ji v detailu, až vyřídíte (odkazy se otevřou v novém panelu):")]
    [TestCase(Edit, null)]
    public void Step4_Readiness_LinksOpenInANewTab_AndCreateSaysWhenTheRegistrationOpens(CampFormMode mode, string? lead)
    {
        var cut = Render(mode, StateFor(mode, CampFormStep.Pricing) with { Readiness = Readiness(policy: false) });

        var box = cut.Find("[data-before-opening]");
        Assert.Multiple(() =>
        {
            Assert.That(box.QuerySelectorAll("a").Select(a => (a.GetAttribute("target"), a.GetAttribute("rel"))),
                Is.All.EqualTo(("_blank", "noopener")));
            Assert.That(box.QuerySelector("[data-readiness-lead]")?.TextContent.Trim(), Is.EqualTo(lead));
        });
    }

    // Everything met: no box at all.
    [TestCase(Create)]
    [TestCase(Edit)]
    public void Step4_Readiness_AllMet_ShowsNoBox(CampFormMode mode)
    {
        var cut = Render(mode, StateFor(mode, CampFormStep.Pricing) with { Readiness = Readiness(policy: true) });

        Assert.That(cut.FindAll("[data-before-opening]"), Is.Empty);
    }

    // Until the readiness arrives (or when it cannot be loaded) the step shows no guess.
    [TestCase(Create)]
    [TestCase(Edit)]
    public void Step4_ReadinessNotLoaded_ShowsNoBox(CampFormMode mode)
    {
        var cut = RenderStep(mode, CampFormStep.Pricing);

        Assert.That(cut.FindAll("[data-before-opening]"), Is.Empty);
    }

    // An edited camp whose registration is open needs nothing before opening.
    [Test]
    public void Step4_Readiness_RegistrationOpen_ShowsNoBox()
    {
        var cut = Render(Edit, StateFor(Edit, CampFormStep.Pricing) with { Readiness = Readiness(policy: false, open: true) });

        Assert.That(cut.FindAll("[data-before-opening]"), Is.Empty);
    }

    // The form is not where registration opens: the box is not announced (no role=alert), unlike after a refused opening.
    [Test]
    public void Step4_Readiness_IsNotAnAlert()
    {
        var cut = Render(Create, StateFor(Create, CampFormStep.Pricing) with { Readiness = Readiness(policy: false) });

        Assert.That(cut.Find("[data-before-opening]").GetAttribute("role"), Is.Null);
    }
}
