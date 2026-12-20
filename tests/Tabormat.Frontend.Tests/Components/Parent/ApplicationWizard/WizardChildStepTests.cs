using Bunit;
using Microsoft.Extensions.Time.Testing;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Store.ApplicationWizard;
using Tabormat.Frontend.Store.Auth;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;
using Fluxor;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using System.Linq;
using static Tabormat.Frontend.Tests.TestDoubles.ApplicationWizardTestData;
using ApplicationWizardPage = Tabormat.Frontend.Pages.Parent.ApplicationWizard;

namespace Tabormat.Frontend.Tests.Components.Parent.ApplicationWizard;

/// <summary>Step „Údaje o dítěti“ (WizardChildStep), through the page.</summary>
[TestFixture]
public class WizardChildStepTests : ApplicationWizardTestBase
{
    [Test]
    public void RendersStep1Fields()
    {
        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("Jméno"));
        Assert.That(cut.Markup, Does.Contain("Příjmení"));
        Assert.That(cut.Markup, Does.Contain("Datum narození"));
        Assert.That(cut.Markup, Does.Contain("Pohlaví"));
        Assert.That(cut.Markup, Does.Contain("Rodné číslo"));
        Assert.That(cut.Markup, Does.Contain("Zdravotní pojišťovna"));
        Assert.That(cut.Markup, Does.Contain("Zdravotní omezení"));
    }

    [Test]
    public void RendersHealthInsuranceOptionsFromApi()
    {
        var cut = Render();

        var insuranceSelect = cut.FindAll("select").First(s => s.InnerHtml.Contains("VZP"));
        Assert.That(insuranceSelect.InnerHtml, Does.Contain("111 – VZP"));
        Assert.That(insuranceSelect.InnerHtml, Does.Contain("207 – OZP"));
    }

    [Test]
    public void InsuranceOptions_IncludeOtherCompany()
    {
        var cut = Render();

        var insuranceSelect = cut.FindAll("select").First(s => s.InnerHtml.Contains("VZP"));
        Assert.That(insuranceSelect.InnerHtml, Does.Contain("Jiná pojišťovna"));
    }

    [Test]
    public void Age_ShowsWithoutLimitsForManualForeignDate()
    {
        _apiClient.CampDetailResult = CreateCamp(c => { c.MinAge = null; c.MaxAge = null; });
        _wizardState.SetState(CreateValidState(s => s with { Nationality = "SK", BirthNumber = null, DateOfBirth = new DateOnly(2016, 1, 1) }));
        var cut = Render();

        Assert.That(cut.Find("[data-child-age]").TextContent, Does.Contain("10 let"));
    }

    [Test]
    public void Age_DoesNotUseStaleDateWhenBirthNumberIsInvalid()
    {
        _wizardState.SetState(CreateValidState(s => s with { BirthNumber = "140510/1234", DateOfBirth = new DateOnly(2014, 5, 10) }));
        var cut = Render();

        Assert.That(cut.FindAll("[data-child-age]"), Is.Empty);
    }

    [Test]
    public void SwitchingToCzech_UsesTheBirthNumberDateAndClearsItWhenSwitchingBack()
    {
        _wizardState.SetState(CreateValidState(s => s with { Nationality = "SK", BirthNumber = "140510/1005", DateOfBirth = new DateOnly(2016, 1, 1) }));
        _dispatcher.Reduce = action => _wizardState.SetStateWithoutNotify(action switch
        {
            SetChildNationalityAction a => ApplicationWizardReducers.ReduceSetChildNationalityAction(_wizardState.Value, a),
            SetChildBirthNumberAction a => ApplicationWizardReducers.ReduceSetChildBirthNumberAction(_wizardState.Value, a),
            SetChildDateOfBirthAction a => ApplicationWizardReducers.ReduceSetChildDateOfBirthAction(_wizardState.Value, a),
            _ => _wizardState.Value
        });
        var cut = Render();

        cut.Find("[data-field='nationality'] select").Change("CZ");
        Assert.That(_wizardState.Value.DateOfBirth, Is.EqualTo(new DateOnly(2014, 5, 10)));
        Assert.That(cut.Find("input[type='date']").GetAttribute("value"), Is.EqualTo("2014-05-10"));

        cut.Find("[data-field='nationality'] select").Change("SK");
        Assert.That(_wizardState.Value.DateOfBirth, Is.Null);
        Assert.That(_wizardState.Value.BirthNumber, Is.Null);
    }

    [Test]
    public void ForeignBirthNumber_IsNotValidatedAsCzech()
    {
        _wizardState.SetState(CreateValidState(s => s with { Nationality = "SK", BirthNumber = "140510/1234", DateOfBirth = new DateOnly(2016, 1, 1) }));
        var cut = Render();
        _dispatcher.DispatchedActions.Clear();

        var input = cut.Find("input[placeholder='např. 105512/1234']");
        Assert.That(input.GetAttribute("maxlength"), Is.EqualTo("20"));
        input.Input("140510/1234");
        Assert.That(_dispatcher.DispatchedActions.OfType<SetApplicationWizardValidationErrorsAction>().Any(a => a.Errors.ContainsKey("BirthNumber")), Is.False);
        cut.Find("[data-wizard-next]").Click();
        Assert.That(_dispatcher.DispatchedActions.OfType<SetApplicationWizardValidationErrorsAction>().Any(a => a.Errors.ContainsKey("BirthNumber")), Is.False);
    }

    [Test]
    public void Age_DisappearsAndDateClearsWhenBirthNumberIsRemoved()
    {
        _wizardState.SetState(CreateValidState(s => s with { BirthNumber = "140510/1005", DateOfBirth = new DateOnly(2014, 5, 10) }));
        _dispatcher.Reduce = action => _wizardState.SetStateWithoutNotify(action switch
        {
            SetChildBirthNumberAction a => ApplicationWizardReducers.ReduceSetChildBirthNumberAction(_wizardState.Value, a),
            SetChildDateOfBirthAction a => ApplicationWizardReducers.ReduceSetChildDateOfBirthAction(_wizardState.Value, a),
            _ => _wizardState.Value
        });
        var cut = Render();
        Assert.That(cut.FindAll("[data-child-age]"), Has.Count.EqualTo(1));

        cut.Find("input[placeholder='např. 105512/1234']").Input("");

        Assert.That(_wizardState.Value.DateOfBirth, Is.Null);
        Assert.That(cut.FindAll("[data-child-age]"), Is.Empty);
    }

    [Test]
    public void RendersCampAgeHint()
    {
        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("Věkové omezení tábora: 7 až 15 let"));
    }

    [Test]
    public void FirstNameInput_DispatchesSetChildFirstNameAction()
    {
        var cut = Render();
        _dispatcher.DispatchedActions.Clear();

        cut.Find("input[placeholder='např. Jan']").Input("Petr");

        var action = _dispatcher.DispatchedActions.OfType<SetChildFirstNameAction>().LastOrDefault();
        Assert.That(action, Is.Not.Null);
        Assert.That(action!.FirstName, Is.EqualTo("Petr"));
    }

    [Test]
    public void LastNameInput_DispatchesSetChildLastNameAction()
    {
        var cut = Render();
        _dispatcher.DispatchedActions.Clear();

        cut.Find("input[placeholder='např. Novák']").Input("Svoboda");

        var action = _dispatcher.DispatchedActions.OfType<SetChildLastNameAction>().LastOrDefault();
        Assert.That(action, Is.Not.Null);
        Assert.That(action!.LastName, Is.EqualTo("Svoboda"));
    }

    [Test]
    public void DateOfBirthInput_DispatchesSetChildDateOfBirthAction()
    {
        var cut = Render();
        _dispatcher.DispatchedActions.Clear();

        cut.Find("input[type='date']").Change("2015-02-01");

        var action = _dispatcher.DispatchedActions.OfType<SetChildDateOfBirthAction>().LastOrDefault();
        Assert.That(action, Is.Not.Null);
        Assert.That(action!.DateOfBirth, Is.EqualTo(new DateOnly(2015, 2, 1)));
    }

    [Test]
    public void GenderSelect_DispatchesSetChildGenderAction()
    {
        var cut = Render();
        _dispatcher.DispatchedActions.Clear();

        var genderSelect = cut.FindAll("select").First(s => s.InnerHtml.Contains("Dívka"));
        genderSelect.Change("Female");

        var action = _dispatcher.DispatchedActions.OfType<SetChildGenderAction>().LastOrDefault();
        Assert.That(action, Is.Not.Null);
        Assert.That(action!.Gender, Is.EqualTo(Gender.Female));
    }

    [Test]
    public void BirthNumberInput_DispatchesSetChildBirthNumberAction()
    {
        var cut = Render();
        _dispatcher.DispatchedActions.Clear();

        cut.Find("input[placeholder='např. 105512/1234']").Input("140510/1005");

        var action = _dispatcher.DispatchedActions.OfType<SetChildBirthNumberAction>().LastOrDefault();
        Assert.That(action, Is.Not.Null);
        Assert.That(action!.BirthNumber, Is.EqualTo("140510/1005"));
    }

    [Test]
    public void HealthInsuranceSelect_DispatchesSetChildHealthInsuranceCompanyAction()
    {
        var cut = Render();
        _dispatcher.DispatchedActions.Clear();

        var insuranceSelect = cut.FindAll("select").First(s => s.InnerHtml.Contains("VZP"));
        insuranceSelect.Change(OzpId.ToString());

        var action = _dispatcher.DispatchedActions.OfType<SetChildHealthInsuranceCompanyAction>().LastOrDefault();
        Assert.That(action, Is.Not.Null);
        Assert.That(action!.HealthInsuranceCompanyId, Is.EqualTo(OzpId));
    }

    [Test]
    public void HealthRestrictionsInput_DispatchesSetChildHealthRestrictionsAction()
    {
        var cut = Render();
        _dispatcher.DispatchedActions.Clear();

        cut.Find("textarea").Input("Alergie na ořechy");

        var action = _dispatcher.DispatchedActions.OfType<SetChildHealthRestrictionsAction>().LastOrDefault();
        Assert.That(action, Is.Not.Null);
        Assert.That(action!.HealthRestrictions, Is.EqualTo("Alergie na ořechy"));
    }

    [Test]
    public void NextButton_ShowsValidationErrors_WhenRequiredFieldsAreMissing()
    {
        _wizardState.SetState(new ApplicationWizardState { CurrentStep = 0 });
        var cut = Render();
        _dispatcher.DispatchedActions.Clear();

        cut.Find("button.bg-primary").Click();

        var action = _dispatcher.DispatchedActions.OfType<SetApplicationWizardValidationErrorsAction>().FirstOrDefault();
        Assert.That(action, Is.Not.Null);
        Assert.That(action!.Errors.ContainsKey("FirstName"), Is.True);
        Assert.That(action.Errors.ContainsKey("LastName"), Is.True);
        Assert.That(action.Errors.ContainsKey("DateOfBirth"), Is.True);
        Assert.That(action.Errors.ContainsKey("Gender"), Is.True);
        Assert.That(action.Errors.ContainsKey("HealthInsuranceCompanyId"), Is.True);
    }

    // Audit P8: "Dítě nesplňuje minimální věk tábora (3 let)", "Věkové omezení tábora: 3 až 4 let"
    [TestCase(3, 4, 2025, "Věkové omezení tábora: 3 až 4 roky", "minimální věk tábora (3 roky)")]
    [TestCase(1, 2, 2000, "Věkové omezení tábora: 1 až 2 roky", "maximální věk tábora (2 roky)")]
    [TestCase(1, 15, 2026, "Věkové omezení tábora: 1 až 15 let", "minimální věk tábora (1 rok)")]
    public void AgeLimits_AreWrittenWithTheNounInAgreement(int minAge, int maxAge, int birthYear, string banner, string error)
    {
        _apiClient.CampDetailResult = CreateCamp(c => { c.MinAge = minAge; c.MaxAge = maxAge; });
        _wizardState.SetState(CreateValidState(s => s with { Nationality = "SK", BirthNumber = null, DateOfBirth = new DateOnly(birthYear, 1, 1) }));
        var cut = Render();
        _dispatcher.DispatchedActions.Clear();

        Assert.That(cut.Markup, Does.Contain(banner));
        cut.Find("button.bg-primary").Click();

        var action = _dispatcher.DispatchedActions.OfType<SetApplicationWizardValidationErrorsAction>().Single();
        Assert.That(action.Errors["DateOfBirth"], Does.Contain(error));
    }

    [Test]
    public void BirthNumberInput_WithANonExistentDate_ShowsTheErrorAndDoesNotFillTheDateOfBirth()
    {
        var cut = Render();
        _dispatcher.DispatchedActions.Clear();

        cut.Find("input[placeholder='např. 105512/1234']").Input("150231/0000");

        Assert.That(_dispatcher.DispatchedActions.OfType<SetChildDateOfBirthAction>(), Is.Empty);
        var errors = _dispatcher.DispatchedActions.OfType<SetApplicationWizardValidationErrorsAction>().Last().Errors;
        Assert.That(errors["BirthNumber"], Does.Contain("neplatný den"));
    }

    [Test]
    public void NextButton_PassesValidation_WhenBirthNumberHasValidChecksum()
    {
        // 1405101005 % 11 == 0, valid checksum
        _wizardState.SetState(CreateValidState(s => s with { BirthNumber = "140510/1005" }));
        var cut = Render();
        _dispatcher.DispatchedActions.Clear();

        cut.Find("button.bg-primary").Click();

        Assert.That(_dispatcher.DispatchedActions.OfType<SetApplicationWizardValidationErrorsAction>().Any(), Is.False);
        Assert.That(_dispatcher.DispatchedActions.OfType<SetApplicationWizardStepAction>().Any(a => a.Step == 1), Is.True);
    }

    [Test]
    public void BirthNumberInput_MonthPlus20_ExtractsDateOfBirth()
    {
        _wizardState.SetState(CreateValidState(s => s with { Nationality = "CZ", BirthNumber = null }));
        var cut = Render();
        _dispatcher.DispatchedActions.Clear();

        cut.Find("input[placeholder='např. 105512/1234']").Input("102315/1008");

        var dobAction = _dispatcher.DispatchedActions.OfType<SetChildDateOfBirthAction>().LastOrDefault();
        Assert.That(dobAction, Is.Not.Null);
        Assert.That(dobAction!.DateOfBirth, Is.EqualTo(new DateOnly(2010, 3, 15)));
    }

    [Test]
    public void BirthNumberInput_DispatchesInlineValidationError_WhenChecksumInvalid()
    {
        var cut = Render();
        _dispatcher.DispatchedActions.Clear();

        cut.Find("input[placeholder='např. 105512/1234']").Input("140510/1234");

        var errorAction = _dispatcher.DispatchedActions.OfType<SetApplicationWizardValidationErrorsAction>().LastOrDefault();
        Assert.That(errorAction, Is.Not.Null);
        Assert.That(errorAction!.Errors.ContainsKey("BirthNumber"), Is.True);
        Assert.That(errorAction.Errors["BirthNumber"], Does.Contain("kontrolní součet"));
    }

    // A4 split: the step dispatches through the page and reads the store afterwards, never a snapshot taken before the
    // change. With the store applying the actions, a birth number typed after a rejected "Další" fills the date of birth
    // and both errors go; a stale copy of the errors would bring "Datum narození je povinné" back.
    [Test]
    public void BirthNumberInput_AfterRejectedNext_ReadsTheStoreAfterEachChange()
    {
        _wizardState.SetState(CreateValidState(s => s with { BirthNumber = null, DateOfBirth = null }));
        _dispatcher.Reduce = action => _wizardState.SetStateWithoutNotify(action switch
        {
            SetChildBirthNumberAction a => ApplicationWizardReducers.ReduceSetChildBirthNumberAction(_wizardState.Value, a),
            SetChildDateOfBirthAction a => ApplicationWizardReducers.ReduceSetChildDateOfBirthAction(_wizardState.Value, a),
            SetApplicationWizardValidationErrorsAction a => ApplicationWizardReducers.ReduceSetApplicationWizardValidationErrorsAction(_wizardState.Value, a),
            _ => _wizardState.Value
        });
        var cut = Render();
        cut.Find("[data-wizard-next]").Click();
        Assert.That(_wizardState.Value.ValidationErrors.Keys, Is.EquivalentTo(new[] { "BirthNumber", "DateOfBirth" }));

        cut.Find("input[placeholder='např. 105512/1234']").Input("140510/1005");

        Assert.That(_wizardState.Value.DateOfBirth, Is.EqualTo(new DateOnly(2014, 5, 10)));
        Assert.That(_wizardState.Value.ValidationErrors, Is.Empty);
    }

    [Test]
    public void NextButton_DispatchesNextStep_WhenStep1IsValid()
    {
        _wizardState.SetState(CreateValidState());
        var cut = Render();
        _dispatcher.DispatchedActions.Clear();

        cut.Find("button.bg-primary").Click();

        Assert.That(_dispatcher.DispatchedActions, Has.Some.TypeOf<ClearApplicationWizardValidationErrorsAction>());
        Assert.That(_dispatcher.DispatchedActions.OfType<SetApplicationWizardStepAction>().Any(a => a.Step == 1), Is.True);
        Assert.That(_dispatcher.DispatchedActions.OfType<SetApplicationWizardValidationErrorsAction>().Any(), Is.False);
    }

    [Test]
    public void NextButton_DoesNotDispatchNextStep_WhenStep1IsInvalid()
    {
        _wizardState.SetState(new ApplicationWizardState { CurrentStep = 0 });
        var cut = Render();
        _dispatcher.DispatchedActions.Clear();

        cut.Find("button.bg-primary").Click();

        Assert.That(_dispatcher.DispatchedActions.OfType<SetApplicationWizardStepAction>().Any(), Is.False);
    }

    [Test]
    public void ValidationError_IsTiedToItsField()
    {
        _wizardState.SetState(new ApplicationWizardState
        {
            CurrentStep = 0,
            ValidationErrors = new Dictionary<string, string>
            {
                ["FirstName"] = "Jméno je povinné"
            }
        });

        var cut = Render();

        Assert.That(FieldError.Of(cut, "input[placeholder='např. Jan']"), Is.EqualTo("Jméno je povinné"));
        Assert.That(cut.FindAll("input[aria-invalid='true']"), Has.Count.EqualTo(1), "only the first name is invalid");
    }

    [Test]
    public void DateOfBirthInput_HasMaxDateInPast()
    {
        var cut = Render();

        // TestClock: 15 July 00:30 in Prague (14 July in UTC) → the latest birth date is 14 July.
        var dateInput = cut.Find("input[type='date']");
        Assert.That(dateInput.GetAttribute("max"), Is.EqualTo("2026-07-14"));
    }

    // Regression: the latest birth date was a static readonly field computed once per browser session.
    [Test]
    public void DateOfBirthInput_MaxFollowsTheClockAfterMidnight()
    {
        var cut = Render();

        _clock.Advance(TimeSpan.FromDays(1));
        cut.Render();

        Assert.That(cut.Find("input[type='date']").GetAttribute("max"), Is.EqualTo("2026-07-15"));
    }

    // D-055: „Státní občanství“ is a select of every ISO 3166-1 country with its Czech name, CZ and SK first; the value
    // is the code the server stores.
    [Test]
    public void Step1_ShowsCitizenshipSelectOfEveryCountry_CzAndSkFirst()
    {
        var cut = Render();

        var nationalityDiv = cut.Find("[data-field='nationality']");
        Assert.That(nationalityDiv.QuerySelector("label")!.TextContent, Does.Contain("Státní občanství"));
        var options = nationalityDiv.QuerySelectorAll("option").Where(o => o.GetAttribute("value") != "").ToList();
        Assert.Multiple(() =>
        {
            Assert.That(options, Has.Count.EqualTo(249));
            Assert.That(options.Take(2).Select(o => (o.GetAttribute("value"), o.TextContent)),
                Is.EqualTo(new[] { ("CZ", "Česká republika"), ("SK", "Slovensko") }));
            Assert.That(options.Single(o => o.GetAttribute("value") == "US").TextContent, Is.EqualTo("Spojené státy americké"));
            Assert.That(options.Select(o => o.GetAttribute("value")), Does.Not.Contain("OTHER"));
        });
    }

    [Test]
    public void Step1_NationalityDefaultIsCZ()
    {
        var cut = Render();

        var nationalitySelect = cut.Find("[data-field='nationality'] select");
        Assert.That(nationalitySelect.GetAttribute("value"), Is.EqualTo("CZ"));
    }

    [Test]
    public void NationalitySelect_DispatchesSetChildNationalityAction()
    {
        var cut = Render();
        _dispatcher.DispatchedActions.Clear();

        var nationalitySelect = cut.Find("[data-field='nationality'] select");
        nationalitySelect.Change("SK");

        var action = _dispatcher.DispatchedActions.OfType<SetChildNationalityAction>().LastOrDefault();
        Assert.That(action, Is.Not.Null);
        Assert.That(action!.Nationality, Is.EqualTo("SK"));
    }

    [Test]
    public void NationalitySelect_SwitchToNonCz_ClearsBirthNumber()
    {
        _wizardState.SetState(CreateValidState(s => s with { Nationality = "CZ", BirthNumber = "140510/1005" }));
        var cut = Render();
        _dispatcher.DispatchedActions.Clear();

        var nationalitySelect = cut.Find("[data-field='nationality'] select");
        nationalitySelect.Change("DE");

        var clearAction = _dispatcher.DispatchedActions.OfType<SetChildBirthNumberAction>().LastOrDefault();
        Assert.That(clearAction, Is.Not.Null);
        Assert.That(clearAction!.BirthNumber, Is.Null);
    }

    [Test]
    public void NationalitySelect_SwitchToSk_ClearsBirthNumber()
    {
        _wizardState.SetState(CreateValidState(s => s with { Nationality = "CZ", BirthNumber = "140510/1005" }));
        var cut = Render();
        _dispatcher.DispatchedActions.Clear();

        var nationalitySelect = cut.Find("[data-field='nationality'] select");
        nationalitySelect.Change("SK");

        var clearAction = _dispatcher.DispatchedActions.OfType<SetChildBirthNumberAction>().LastOrDefault();
        Assert.That(clearAction, Is.Not.Null);
        Assert.That(clearAction!.BirthNumber, Is.Null);
    }

    [Test]
    public void NationalitySelect_SwitchFromCz_ClearsStaleBirthNumberError()
    {
        _wizardState.SetState(CreateValidState(s => s with
        {
            Nationality = "CZ",
            BirthNumber = null,
            ValidationErrors = new Dictionary<string, string>
            {
                ["BirthNumber"] = "Rodné číslo je povinné pro české státní občanství",
                ["FirstName"] = "Jméno je povinné"
            }
        }));
        var cut = Render();
        _dispatcher.DispatchedActions.Clear();

        cut.Find("[data-field='nationality'] select").Change("UA");

        var action = _dispatcher.DispatchedActions.OfType<SetApplicationWizardValidationErrorsAction>().LastOrDefault();
        Assert.That(action, Is.Not.Null);
        Assert.That(action!.Errors.ContainsKey("BirthNumber"), Is.False);
        Assert.That(action.Errors["FirstName"], Is.EqualTo("Jméno je povinné"), "unrelated errors stay");
    }

    [Test]
    public void NationalitySelect_Choice_ClearsStaleNationalityError()
    {
        _wizardState.SetState(CreateValidState(s => s with
        {
            Nationality = "CZ",
            BirthNumber = null,
            ValidationErrors = new Dictionary<string, string> { ["Nationality"] = "Státní občanství je povinné" }
        }));
        var cut = Render();
        _dispatcher.DispatchedActions.Clear();

        cut.Find("[data-field='nationality'] select").Change("SK");

        var action = _dispatcher.DispatchedActions.OfType<SetApplicationWizardValidationErrorsAction>().LastOrDefault();
        Assert.That(action, Is.Not.Null);
        Assert.That(action!.Errors, Is.Empty);
    }

    [Test]
    public void NationalitySelect_WithoutDependentErrors_DoesNotDispatchValidationErrors()
    {
        _wizardState.SetState(CreateValidState(s => s with { Nationality = "CZ" }));
        var cut = Render();
        _dispatcher.DispatchedActions.Clear();

        cut.Find("[data-field='nationality'] select").Change("UA");

        Assert.That(_dispatcher.DispatchedActions.OfType<SetApplicationWizardValidationErrorsAction>(), Is.Empty);
    }

    [Test]
    public void Step1_BirthNumberVisible_WhenBirthNumberRequired()
    {
        _apiClient.CampDetailResult = CreateCamp(c => c.FieldSettings = Modes((ApplicationFieldCatalog.ChildBirthNumber, ApplicationFieldMode.Required)));
        var cut = Render();

        Assert.That(cut.FindAll("[data-field='birth-number']").Count, Is.EqualTo(1));
    }

    [Test]
    public void Step1_BirthNumberHidden_WhenBirthNumberHidden()
    {
        _apiClient.CampDetailResult = CreateCamp(c => c.FieldSettings = Modes((ApplicationFieldCatalog.ChildBirthNumber, ApplicationFieldMode.Hidden)));
        var cut = Render();

        Assert.That(cut.FindAll("[data-field='birth-number']").Count, Is.EqualTo(0));
    }

    [Test]
    public void Step1_BirthNumberNotRequired_ForNonCzNationality()
    {
        _apiClient.CampDetailResult = CreateCamp(c => c.FieldSettings = Modes((ApplicationFieldCatalog.ChildBirthNumber, ApplicationFieldMode.Required)));
        _wizardState.SetState(CreateValidState(s => s with { Nationality = "DE", BirthNumber = null }));
        var cut = Render();
        _dispatcher.DispatchedActions.Clear();

        cut.Find("button.bg-primary").Click();

        AssertStep1Passed();
    }

    [Test]
    public void Step1_BirthNumberNotRequired_WhenBirthNumberHidden()
    {
        _apiClient.CampDetailResult = CreateCamp(c => c.FieldSettings = Modes((ApplicationFieldCatalog.ChildBirthNumber, ApplicationFieldMode.Hidden)));
        _wizardState.SetState(CreateValidState(s => s with { Nationality = "CZ", BirthNumber = null }));
        var cut = Render();
        _dispatcher.DispatchedActions.Clear();

        cut.Find("button.bg-primary").Click();

        AssertStep1Passed();
    }

    private void AssertStep1Passed()
    {
        Assert.That(_dispatcher.DispatchedActions.OfType<SetApplicationWizardValidationErrorsAction>(), Is.Empty);
        Assert.That(_dispatcher.DispatchedActions.OfType<SetApplicationWizardStepAction>().Select(a => a.Step), Is.EqualTo(new[] { 1 }));
    }

    // The select covers every country, so the former „Jiná“ option with a typed ISO code is gone.
    [Test]
    public void Step1_HasNoCustomCountryCodeInput()
    {
        _wizardState.SetState(CreateValidState(s => s with { Nationality = "US" }));
        var cut = Render();

        Assert.Throws<Bunit.ElementNotFoundException>(() => cut.Find("[data-field='custom-nationality-code']"));
        Assert.That(cut.Find("[data-field='nationality'] select").GetAttribute("value"), Is.EqualTo("US"));
    }

    [Test]
    public void Step1_CountryOutsideTheFormerShortList_PassesWithoutBirthNumber()
    {
        _wizardState.SetState(CreateValidState(s => s with { Nationality = "US", BirthNumber = null }));
        var cut = Render();
        _dispatcher.DispatchedActions.Clear();

        cut.Find("button.bg-primary").Click();

        Assert.That(_dispatcher.DispatchedActions.OfType<SetApplicationWizardValidationErrorsAction>().Any(), Is.False);
        Assert.That(_dispatcher.DispatchedActions, Has.Some.TypeOf<ClearApplicationWizardValidationErrorsAction>());
    }

    [Test]
    public void NationalitySelect_AnyCountry_DispatchesItsCode()
    {
        _wizardState.SetState(CreateValidState());
        var cut = Render();

        var nationalitySelect = cut.Find("[data-field='nationality'] select");
        nationalitySelect.Change("FR");

        var action = _dispatcher.DispatchedActions.OfType<SetChildNationalityAction>().LastOrDefault();
        Assert.That(action, Is.Not.Null);
        Assert.That(action!.Nationality, Is.EqualTo("FR"));
    }

    [Test]
    public void Step1_FieldOrder_NationalityBeforeBirthNumberBeforeDateOfBirth()
    {
        _apiClient.CampDetailResult = CreateCamp(c => c.FieldSettings = Modes((ApplicationFieldCatalog.ChildBirthNumber, ApplicationFieldMode.Required)));
        _wizardState.SetState(CreateValidState(s => s with { Nationality = "CZ" }));
        var cut = Render();

        var html = cut.Find("[data-step='child-info']").InnerHtml;
        var nationalityIdx = html.IndexOf("data-field=\"nationality\"");
        var birthNumberIdx = html.IndexOf("data-field=\"birth-number\"");
        var dateOfBirthIdx = html.IndexOf("Datum narození");

        Assert.That(nationalityIdx, Is.GreaterThan(0), "Nationality field should be present");
        Assert.That(birthNumberIdx, Is.GreaterThan(nationalityIdx), "Birth number should come after nationality");
        Assert.That(dateOfBirthIdx, Is.GreaterThan(birthNumberIdx), "Date of birth should come after birth number");
    }

    [Test]
    public void Step1_DateOfBirthReadOnly_WhenCzAndBirthNumberRequiredAndValidBirthNumber()
    {
        _apiClient.CampDetailResult = CreateCamp(c => c.FieldSettings = Modes((ApplicationFieldCatalog.ChildBirthNumber, ApplicationFieldMode.Required)));
        _wizardState.SetState(CreateValidState(s => s with { Nationality = "CZ", BirthNumber = "140510/1005" }));
        var cut = Render();

        var dateInput = cut.Find("input[type='date']");
        Assert.That(dateInput.HasAttribute("disabled"), Is.True, "DOB should be disabled for CZ with valid birth number");
    }

    [Test]
    public void Step1_DateOfBirthEditable_WhenSkAndBirthNumberRequired()
    {
        _apiClient.CampDetailResult = CreateCamp(c => c.FieldSettings = Modes((ApplicationFieldCatalog.ChildBirthNumber, ApplicationFieldMode.Required)));
        _wizardState.SetState(CreateValidState(s => s with { Nationality = "SK", BirthNumber = "140510/1005" }));
        var cut = Render();

        var dateInput = cut.Find("input[type='date']");
        Assert.That(dateInput.HasAttribute("disabled"), Is.False, "DOB should be editable for SK nationality");
    }

    [Test]
    public void Step1_DateOfBirthEditable_WhenNonCzNationality()
    {
        _apiClient.CampDetailResult = CreateCamp(c => c.FieldSettings = Modes((ApplicationFieldCatalog.ChildBirthNumber, ApplicationFieldMode.Required)));
        _wizardState.SetState(CreateValidState(s => s with { Nationality = "DE", BirthNumber = null }));
        var cut = Render();

        var dateInput = cut.Find("input[type='date']");
        Assert.That(dateInput.HasAttribute("disabled"), Is.False, "DOB should be editable for non-CZ nationality");
    }

    [Test]
    public void Step1_DateOfBirthEditable_WhenBirthNumberHidden()
    {
        _apiClient.CampDetailResult = CreateCamp(c => c.FieldSettings = Modes((ApplicationFieldCatalog.ChildBirthNumber, ApplicationFieldMode.Hidden)));
        _wizardState.SetState(CreateValidState(s => s with { Nationality = "CZ", BirthNumber = null }));
        var cut = Render();

        var dateInput = cut.Find("input[type='date']");
        Assert.That(dateInput.HasAttribute("disabled"), Is.False, "DOB should be editable when the camp does not ask for the birth number");
    }

    [Test]
    public void Step1_DateOfBirthShowsHelperText_WhenCzAutoExtract()
    {
        _apiClient.CampDetailResult = CreateCamp(c => c.FieldSettings = Modes((ApplicationFieldCatalog.ChildBirthNumber, ApplicationFieldMode.Required)));
        _wizardState.SetState(CreateValidState(s => s with { Nationality = "CZ", BirthNumber = "140510/1005" }));
        var cut = Render();

        var html = cut.Find("[data-step='child-info']").InnerHtml;
        Assert.That(html, Does.Contain("Vypočítáno z rodného čísla"));
    }

    // Regression: the date of birth computed from the birth number still carried the required asterisk, as if the
    // parent had to fill it in.
    [Test]
    public void Step1_ComputedDateOfBirth_IsNotMarkedRequired_EditableOneIs()
    {
        _apiClient.CampDetailResult = CreateCamp(c => c.FieldSettings = Modes((ApplicationFieldCatalog.ChildBirthNumber, ApplicationFieldMode.Required)));
        _wizardState.SetState(CreateValidState(s => s with { Nationality = "CZ", BirthNumber = "140510/1005" }));
        var cut = Render();

        var computed = cut.Find("input[type='date']");
        Assert.That(computed.HasAttribute("aria-required"), Is.False);
        Assert.That(cut.Find($"label[for='{computed.Id}']").TextContent, Does.Not.Contain("*"));

        _wizardState.SetState(CreateValidState(s => s with { Nationality = "SK", BirthNumber = "140510/1005" }));
        cut.Render();
        var editable = cut.Find("input[type='date']");
        Assert.That(editable.GetAttribute("aria-required"), Is.EqualTo("true"));
    }

    [Test]
    public void Step1_InsurancePlaceholder_FitsAPhone()
    {
        var cut = Render();

        var options = cut.FindAll("[data-step='child-info'] select option").Select(o => o.TextContent.Trim());
        Assert.That(options, Does.Contain("Vyberte pojišťovnu").And.Not.Contain("Vyberte zdravotní pojišťovnu"));
    }

    // Regression: the "Vybraný tábor" card is desktop-only, so on a phone the parent did not see which camp they apply to.
    [Test]
    public void ChildStep_NamesTheCampForPhones()
    {
        var cut = Render();

        var context = cut.Find("[data-wizard-camp-mobile]");
        Assert.That(context.ClassList, Does.Contain("lg:hidden"));
        Assert.That(context.TextContent, Does.Contain("Letní dobrodružství").And.Contain("01.07.2026 – 14.07.2026"));
    }

    // UX review w2: a one-day "Jiná akce" reads "Vybraná akce" (not "Vybraný akce") with one date, on a phone too.
    [Test]
    public void SelectedCamp_OneDayOtherEvent_AgreesWithTheEventAndShowsOneDate()
    {
        _apiClient.CampDetailResult = CreateCamp(c =>
        {
            c.EventType = EventType.Other;
            c.StartDate = new DateTime(2027, 1, 14);
            c.EndDate = new DateTime(2027, 1, 14);
        });
        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("Vybraná akce").And.Not.Contain("Vybraný akce"));
        var phoneLine = cut.Find("[data-wizard-camp-mobile]").TextContent;
        Assert.That(phoneLine, Does.Contain("14.01.2027").And.Not.Contain("14.01.2027 – 14.01.2027"));
    }

    [Test]
    public void Step1_DateOfBirthNoHelperText_WhenSkNationality()
    {
        _apiClient.CampDetailResult = CreateCamp(c => c.FieldSettings = Modes((ApplicationFieldCatalog.ChildBirthNumber, ApplicationFieldMode.Required)));
        _wizardState.SetState(CreateValidState(s => s with { Nationality = "SK", BirthNumber = "140510/1005" }));
        var cut = Render();

        var html = cut.Find("[data-step='child-info']").InnerHtml;
        Assert.That(html, Does.Not.Contain("Vypočítáno z rodného čísla"));
    }

    [Test]
    public void Step1_BirthNumberNotRequired_ForSkNationality_WhenBirthNumberRequired()
    {
        _apiClient.CampDetailResult = CreateCamp(c => c.FieldSettings = Modes((ApplicationFieldCatalog.ChildBirthNumber, ApplicationFieldMode.Required)));
        _wizardState.SetState(CreateValidState(s => s with { Nationality = "SK", BirthNumber = null }));
        var cut = Render();
        _dispatcher.DispatchedActions.Clear();

        cut.Find("button.bg-primary").Click();

        AssertStep1Passed();
    }
}
