using ApplicationWizardSteps = Tabormat.Frontend.Components.Parent.ApplicationWizard.ApplicationWizardSteps;
using AngleSharp.Dom;
using Bunit;
using NUnit.Framework;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Store.ApplicationWizard;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;
using static Tabormat.Frontend.Tests.TestDoubles.ApplicationWizardTestData;
using ApplicationWizardPage = Tabormat.Frontend.Pages.Parent.ApplicationWizard;

namespace Tabormat.Frontend.Tests.Components.Parent.ApplicationWizard;

/// <summary>The wizard follows the modes of the camp's fields (hidden, optional, required) in every step and in the review.</summary>
[TestFixture]
public class WizardFieldModesTests : ApplicationWizardTestBase
{
    private IRenderedComponent<ApplicationWizardPage> RenderStep(int step, Dictionary<string, ApplicationFieldMode>? settings, Func<ApplicationWizardState, ApplicationWizardState>? mutate = null)
    {
        _apiClient.CampDetailResult = CreateCamp(c => c.FieldSettings = settings ?? new());
        _wizardState.SetState(CreateReviewReadyState(s => (mutate?.Invoke(s) ?? s) with { CurrentStep = step }));
        return Render();
    }

    /// <summary>The labels of a step's inputs, the required ones with their asterisk.</summary>
    private static List<string> Labels(IRenderedComponent<ApplicationWizardPage> cut, string selector) =>
        cut.FindAll($"{selector} label[for]").Select(l => string.Join(' ', l.TextContent.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))).ToList();

    private static IElement SelectOf(IRenderedComponent<ApplicationWizardPage> cut, string label) =>
        cut.Find($"#{cut.FindAll("label[for]").First(l => l.TextContent.Trim().StartsWith(label, StringComparison.Ordinal)).GetAttribute("for")}");

    [Test]
    public void ChildStep_HasOnlyTheNameWhenEverythingIsHidden()
    {
        var cut = RenderStep(ApplicationWizardSteps.ChildInfo, AllFields(ApplicationFieldMode.Hidden));

        Assert.That(Labels(cut, "[data-step='child-info']"), Is.EqualTo(new[] { "Jméno*", "Příjmení*" }));
    }

    [Test]
    public void ChildStep_OptionalFieldsHaveNoAsterisk()
    {
        var cut = RenderStep(ApplicationWizardSteps.ChildInfo, AllFields(ApplicationFieldMode.Optional), s => s with { BirthNumber = null });

        Assert.That(Labels(cut, "[data-step='child-info']"), Is.EqualTo(new[]
        {
            "Jméno*", "Příjmení*", "Pohlaví", "Státní občanství", "Rodné číslo", "Datum narození", "Zdravotní pojišťovna", "Zdravotní omezení"
        }));
        Assert.That(cut.Find("[data-field='birth-number']").TextContent, Does.Contain("Nepovinné, formát XXXXXX/XXXX, datum narození se z něj doplní samo."));
    }

    [Test]
    public void ChildStep_RequiredFieldsHaveTheAsterisk()
    {
        var cut = RenderStep(ApplicationWizardSteps.ChildInfo, AllFields(ApplicationFieldMode.Required), s => s with { BirthNumber = null });

        Assert.That(Labels(cut, "[data-step='child-info']"), Has.All.EndsWith("*"));
    }

    // The prompt of a list cannot be chosen again, so an answer nobody has to give could not be taken back.
    [Test]
    public void AnOptionalList_LetsTheParentTakeTheAnswerBack()
    {
        var cut = RenderStep(ApplicationWizardSteps.ChildInfo, Modes((ApplicationFieldCatalog.ChildGender, ApplicationFieldMode.Optional)));
        var gender = SelectOf(cut, "Pohlaví");
        Assert.That(gender.Children[0].TextContent.Trim(), Is.EqualTo("Nevyplněno"));
        Assert.That(gender.Children[0].HasAttribute("disabled"), Is.False);
        _dispatcher.DispatchedActions.Clear();

        gender.Change(string.Empty);

        Assert.That(_dispatcher.DispatchedActions.OfType<SetChildGenderAction>().Single().Gender, Is.Null);
        Assert.That(SelectOf(cut, "Zdravotní pojišťovna").Children[0].HasAttribute("disabled"), Is.True, "a required list keeps its prompt");
    }

    // The server takes the date from the number of a Czech child whenever the camp asks for the number, optional or not.
    [Test]
    public void AnOptionalBirthNumber_StillGivesTheDateOfBirth()
    {
        var cut = RenderStep(ApplicationWizardSteps.ChildInfo, Modes((ApplicationFieldCatalog.ChildBirthNumber, ApplicationFieldMode.Optional)));

        Assert.That(cut.Find("input[type='date']").HasAttribute("disabled"), Is.True);
    }

    [Test]
    public void ABirthNumberWithoutTheDateOfBirth_DoesNotPromiseToFillItIn()
    {
        var cut = RenderStep(ApplicationWizardSteps.ChildInfo, Modes((ApplicationFieldCatalog.ChildDateOfBirth, ApplicationFieldMode.Hidden)));

        Assert.That(cut.FindAll("input[type='date']"), Is.Empty);
        Assert.That(cut.Find("[data-field='birth-number']").TextContent, Does.Contain("Formát XXXXXX/XXXX.").And.Not.Contain("datum narození"));
    }

    [Test]
    public void HiddenGuardians_HaveNoStep_AndNextGoesPastIt()
    {
        var cut = RenderStep(ApplicationWizardSteps.ChildInfo, AllFields(ApplicationFieldMode.Hidden));
        Assert.That(cut.Markup, Does.Not.Contain("Zákonní zástupci"), "neither in the stepper");
        _dispatcher.DispatchedActions.Clear();

        cut.Find("[data-wizard-next]").Click();

        Assert.That(_dispatcher.DispatchedActions.OfType<SetApplicationWizardStepAction>().Select(a => a.Step), Is.EqualTo(new[] { ApplicationWizardSteps.CustomFields }));
    }

    [Test]
    public void GuardiansStep_WithDefaults_AsksAsBefore()
    {
        var cut = RenderStep(ApplicationWizardSteps.Guardians, settings: null);

        Assert.That(Labels(cut, "[data-primary-guardian]"), Is.EqualTo(new[] { "Jméno*", "Příjmení*", "Vztah k dítěti*", "E-mail*", "Telefon*", "Adresa" }));
        Assert.That(Labels(cut, "[data-secondary-guardian]"), Is.EqualTo(new[] { "Jméno*", "Příjmení*", "Vztah k dítěti*", "E-mail*", "Telefon*", "Adresa" }));
        Assert.That(cut.Markup, Does.Contain("Zástupce 1 (povinný)").And.Contain("Zástupce 2 (volitelný)").And.Contain("Přidat druhého zákonného zástupce").And.Contain("Druhý zástupce je volitelný."));
    }

    // Nothing is required of an optional guardian until the parent starts with them.
    [Test]
    public void GuardiansStep_OptionalFirstGuardian_IsRequiredOnlyOnceStarted()
    {
        var settings = Modes((ApplicationFieldCatalog.PrimaryGuardian, ApplicationFieldMode.Optional));
        var empty = RenderStep(ApplicationWizardSteps.Guardians, settings, s => new ApplicationWizardState { PrimaryGuardianEmail = s.PrimaryGuardianEmail });

        Assert.That(empty.Markup, Does.Contain("Zástupce 1 (volitelný)").And.Contain("Krok můžete nechat prázdný.").And.Not.Contain("Druhý zástupce je volitelný."));
        Assert.That(Labels(empty, "[data-primary-guardian]"), Is.EqualTo(new[] { "Jméno", "Příjmení", "Vztah k dítěti", "E-mail", "Telefon", "Adresa" }));

        var started = RenderStep(ApplicationWizardSteps.Guardians, settings, s => new ApplicationWizardState { PrimaryGuardianEmail = s.PrimaryGuardianEmail, PrimaryGuardianFirstName = "Jana" });

        Assert.That(Labels(started, "[data-primary-guardian]"), Is.EqualTo(new[] { "Jméno*", "Příjmení*", "Vztah k dítěti*", "E-mail", "Telefon*", "Adresa" }));
    }

    [Test]
    public void GuardiansStep_RequiredSecondGuardian_HasNoCheckbox()
    {
        var cut = RenderStep(ApplicationWizardSteps.Guardians, Modes((ApplicationFieldCatalog.SecondaryGuardian, ApplicationFieldMode.Required)), s => s with { HasSecondaryGuardian = false });

        Assert.That(cut.FindAll("[data-secondary-guardian]"), Has.Count.EqualTo(1));
        Assert.That(cut.Markup, Does.Contain("Zástupce 2 (povinný)").And.Not.Contain("Přidat druhého zákonného zástupce").And.Not.Contain("Druhý zástupce je volitelný"));
    }

    [Test]
    public void GuardiansStep_HiddenFields_AreGone()
    {
        var cut = RenderStep(ApplicationWizardSteps.Guardians, Modes(
            (ApplicationFieldCatalog.PrimaryGuardianPhone, ApplicationFieldMode.Hidden),
            (ApplicationFieldCatalog.PrimaryGuardianAddress, ApplicationFieldMode.Hidden),
            (ApplicationFieldCatalog.SecondaryGuardian, ApplicationFieldMode.Hidden)));

        Assert.That(Labels(cut, "[data-step='guardians']"), Is.EqualTo(new[] { "Jméno*", "Příjmení*", "Vztah k dítěti*", "E-mail*" }));
        Assert.That(cut.FindAll("[data-secondary-guardian]"), Is.Empty);
        Assert.That(cut.Markup, Does.Not.Contain("druhého zákonného zástupce"));
    }

    [TestCase(ApplicationFieldMode.Hidden, null)]
    [TestCase(ApplicationFieldMode.Optional, "Poznámka rodiče")]
    [TestCase(ApplicationFieldMode.Required, "Poznámka rodiče*")]
    public void ConsentsStep_TheNoteFollowsItsMode(ApplicationFieldMode mode, string? expectedLabel)
    {
        var cut = RenderStep(ApplicationWizardSteps.Consents, Modes((ApplicationFieldCatalog.ParentNote, mode)));

        Assert.That(Labels(cut, "[data-parent-note]"), Is.EqualTo(expectedLabel is null ? Array.Empty<string>() : new[] { expectedLabel }));
        Assert.That(cut.Markup.Contains("Volitelné pole."), Is.EqualTo(mode == ApplicationFieldMode.Optional));
    }

    // The state is full of values from the time the camp asked for everything.
    [Test]
    public void Review_HasNoTraceOfHiddenFields()
    {
        var cut = RenderStep(ApplicationWizardSteps.Review, AllFields(ApplicationFieldMode.Hidden));

        Assert.That(cut.FindAll("[data-review-section='child-info'] dt").Select(d => d.TextContent.Trim()), Is.EqualTo(new[] { "Jméno" }));
        Assert.That(cut.FindAll("[data-review-section='guardians']"), Is.Empty);
        Assert.That(cut.Find("[data-review-section='consents']").TextContent, Does.Not.Contain("Poznámka rodiče"));
    }

    [Test]
    public void Review_ShowsTheShownFieldsOfAGuardian_AndSaysWhenNobodyWasFilledIn()
    {
        var withoutPhone = RenderStep(ApplicationWizardSteps.Review, Modes((ApplicationFieldCatalog.PrimaryGuardianPhone, ApplicationFieldMode.Hidden), (ApplicationFieldCatalog.PrimaryGuardianAddress, ApplicationFieldMode.Hidden)));
        Assert.That(withoutPhone.FindAll("[data-review-primary-guardian] p").Select(p => p.TextContent.Trim()),
            Is.EqualTo(new[] { "Zástupce 1", "Jana Nováková", "Matka", "jana.novakova@example.cz" }));

        var nobody = RenderStep(ApplicationWizardSteps.Review, Modes((ApplicationFieldCatalog.PrimaryGuardian, ApplicationFieldMode.Optional)), s => new ApplicationWizardState { PrimaryGuardianEmail = s.PrimaryGuardianEmail });
        var guardians = nobody.Find("[data-review-section='guardians']");
        Assert.That(guardians.TextContent, Does.Contain("Zákonný zástupce nebyl vyplněn.").And.Contain("Druhý zákonný zástupce nebyl vyplněn."));
        Assert.That(guardians.QuerySelectorAll("[data-review-primary-guardian]"), Is.Empty);
    }

    // The organizer turned the phone on while the parent was filling in: the parent saw no such field, so the server's message alone would lead nowhere.
    [Test]
    public void ARefusedSubmission_AfterTheCampChangedItsFields_OpensTheStepThatLacksTheAnswer()
    {
        _apiClient.CampDetailResult = CreateCamp(c => c.FieldSettings = Modes((ApplicationFieldCatalog.PrimaryGuardianPhone, ApplicationFieldMode.Hidden)));
        _wizardState.SetState(CreateReviewReadyState(s => s with { PrimaryGuardianPhone = string.Empty }));
        _dispatcher.Reduce = action => _wizardState.SetStateWithoutNotify(action switch
        {
            SetApplicationWizardStepAction a => ApplicationWizardReducers.ReduceSetApplicationWizardStepAction(_wizardState.Value, a),
            SetApplicationWizardValidationErrorsAction a => ApplicationWizardReducers.ReduceSetApplicationWizardValidationErrorsAction(_wizardState.Value, a),
            _ => _wizardState.Value
        });
        var cut = Render();
        _apiClient.CampDetailResult = CreateCamp();
        _apiClient.GuardiansPutException = Refused("Telefon zákonného zástupce je povinný.");

        Submit(cut);

        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[data-step='guardians']"), Has.Count.EqualTo(1)));
        Assert.That(FieldError.Of(cut, "[data-primary-guardian] input[type='tel']"), Is.EqualTo("Telefon je povinný"));
        Assert.That(cut.Find("[data-questions-changed]").TextContent, Does.Contain("Pořadatel mezitím změnil"));
        Assert.That(_notificationService.LastErrorMessage, Is.Null, "the page says it, a toast would only repeat it");
        // Which element got the focus checks the e2e flow (toBeFocused).
        cut.WaitForAssertion(() => _ctx.JSInterop.VerifyFocusAsyncInvoke());
    }

    // The organizer hid the citizenship between the save of the child and the submission: the child on the server is foreign, so the wizard must not start to ask for a Czech birth number.
    [Test]
    public void ARefusedSubmission_AfterTheCampHidTheCitizenship_GoesByTheOneJustSaved()
    {
        _apiClient.CampDetailResult = CreateCamp();
        _apiClient.ChildPutResult.Nationality = "DE";
        _wizardState.SetState(CreateReviewReadyState(s => s with { Nationality = "DE", BirthNumber = null }));
        _dispatcher.Reduce = action => _wizardState.SetStateWithoutNotify(action switch
        {
            SetApplicationWizardStepAction a => ApplicationWizardReducers.ReduceSetApplicationWizardStepAction(_wizardState.Value, a),
            SetChildSavedNationalityAction a => ApplicationWizardReducers.ReduceSetChildSavedNationalityAction(_wizardState.Value, a),
            _ => _wizardState.Value
        });
        var cut = Render();
        _apiClient.CampDetailResult = CreateCamp(c => c.FieldSettings = Modes((ApplicationFieldCatalog.ChildNationality, ApplicationFieldMode.Hidden)));
        _apiClient.SubmitException = Refused("Přihlášku teď nejde odeslat.");

        Submit(cut);

        cut.WaitForAssertion(() => Assert.That(_notificationService.LastErrorMessage, Is.EqualTo("Přihlášku teď nejde odeslat.")));
        Assert.That(_wizardState.Value.CurrentStep, Is.EqualTo(ApplicationWizardSteps.Review));
    }

    // A question the organizer added meanwhile, the same way; what the parent picked and wrote stays.
    [Test]
    public void ARefusedSubmission_AfterTheCampAddedAQuestion_OpensTheQuestions()
    {
        _apiClient.CustomFieldsResult = CustomFields().Where(f => f.Id == ShortTextFieldId).ToList();
        _wizardState.SetState(CreateReviewReadyState(s => s with { CustomFieldValues = s.CustomFieldValues.Where(v => v.Key == ShortTextFieldId).ToDictionary() }));
        _dispatcher.Reduce = action => _wizardState.SetStateWithoutNotify(action switch
        {
            SetApplicationWizardStepAction a => ApplicationWizardReducers.ReduceSetApplicationWizardStepAction(_wizardState.Value, a),
            SetApplicationWizardValidationErrorsAction a => ApplicationWizardReducers.ReduceSetApplicationWizardValidationErrorsAction(_wizardState.Value, a),
            _ => _wizardState.Value
        });
        var cut = Render();
        _apiClient.CustomFieldsResult = CustomFields().Where(f => f.Id == ShortTextFieldId || f.Id == NumberFieldId).ToList();
        _apiClient.SubmitException = Refused("Chybí odpověď na povinné otázky.");

        Submit(cut);

        cut.WaitForAssertion(() => Assert.That(cut.FindAll($"article[data-custom-field-id='{NumberFieldId}']"), Has.Count.EqualTo(1)));
        Assert.That(_wizardState.Value.CurrentStep, Is.EqualTo(ApplicationWizardSteps.CustomFields));
        Assert.That(_wizardState.Value.ValidationErrors, Has.Count.EqualTo(1));
        Assert.That(_wizardState.Value.CustomFieldValues, Does.ContainKey(ShortTextFieldId));
    }

    [Test]
    public void ARefusedSubmission_ForAnotherReason_StaysInTheReviewWithTheMessage()
    {
        _wizardState.SetState(CreateReviewReadyState());
        var cut = Render();
        _apiClient.SubmitException = Refused("Něco jiného se nepovedlo.");

        Submit(cut);

        cut.WaitForAssertion(() => Assert.That(_notificationService.LastErrorMessage, Is.EqualTo("Něco jiného se nepovedlo.")));
        Assert.That(cut.Find("[data-step='review-submit']").TextContent, Does.Contain("Něco jiného se nepovedlo."));
        Assert.That(cut.FindAll("[data-questions-changed]"), Is.Empty);
        Assert.That(_ctx.JSInterop.Invocations.Where(i => i.Identifier.EndsWith("focus", StringComparison.Ordinal)), Is.Empty);
    }

    private static ApiException<ProblemDetails> Refused(string detail) => new("Error", 400, "", null!, new ProblemDetails { Detail = detail }, null!);

    private static void Submit(IRenderedComponent<ApplicationWizardPage> cut)
    {
        cut.Find("[data-wizard-next]").Click();
        cut.FindAll("button").First(button => button.TextContent.Trim() == "Odeslat přihlášku").Click();
    }
}
