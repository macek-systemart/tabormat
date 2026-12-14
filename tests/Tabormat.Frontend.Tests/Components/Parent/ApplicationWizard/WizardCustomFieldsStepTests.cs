using Bunit;
using Microsoft.Extensions.Time.Testing;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Store.ApplicationWizard;
using Tabormat.Frontend.Store.Auth;
using Tabormat.Frontend.Tests.TestDoubles;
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

/// <summary>Step „Doplňující údaje“ (WizardCustomFieldsStep), through the page.</summary>
[TestFixture]
public class WizardCustomFieldsStepTests : ApplicationWizardTestBase
{
    // Audit P8: "musí mít alespoň 2 znaků", "může mít maximálně 2 vybraných možností", "Lze vybrat maximálně 2 možností."
    [Test]
    public void CustomFieldLimits_AreWrittenWithTheNounInAgreement()
    {
        _wizardState.SetState(CreateValidState(s => s with
        {
            CurrentStep = 2,
            CustomFieldValues = new Dictionary<Guid, ApplicationWizardCustomFieldValue>
            {
                [ShortTextFieldId] = new(ShortTextFieldId, CustomFieldType.ShortText, StringValue: "A"),
                [MultiSelectFieldId] = new(MultiSelectFieldId, CustomFieldType.MultiSelect, MultiSelectValues: ["swim", "hike", "creative"])
            }
        }));
        var cut = Render();
        _dispatcher.DispatchedActions.Clear();

        Assert.That(cut.Find($"[data-custom-field-id='{MultiSelectFieldId}']").TextContent, Does.Contain("Lze vybrat maximálně 2 možnosti."));
        cut.Find("button.bg-primary").Click();

        var errors = _dispatcher.DispatchedActions.OfType<SetApplicationWizardValidationErrorsAction>().Single().Errors.Values.ToList();
        Assert.That(errors, Has.Some.Contains("musí mít alespoň 2 znaky"));
        Assert.That(errors, Has.Some.Contains("může mít maximálně 2 vybrané možnosti"));
        Assert.That(errors, Has.None.Contains("2 znaků"));
        Assert.That(errors, Has.None.Contains("2 vybraných"));
    }

    // Regression: the inputs were labelled „Krátká odpověď“, „Vyberte možnost“, „Potvrzuji“… instead of the organizer's
    // field name, and a technical type badge („Výběr“) sat next to the name.
    [TestCase("ShortText", "input[type='text']", "Přezdívka dítěte")]
    [TestCase("LongText", "textarea", "Doplňující informace")]
    [TestCase("Number", "input[type='number']", "Počet předchozích účastí")]
    [TestCase("Date", "input[type='date']", "Datum poslední lékařské prohlídky")]
    [TestCase("Select", "select", "Preferovaná strava")]
    [TestCase("Checkbox", "input[type='checkbox']", "Souhlas s noční hrou")]
    public void Step3_CustomFieldInput_IsLabelledWithTheFieldName(string fieldType, string control, string label)
    {
        _wizardState.SetState(CreateValidState(s => s with { CurrentStep = 2 }));
        var cut = Render();

        var input = cut.Find($"[data-custom-field-type='{fieldType}'] {control}");
        var labelElement = cut.Find($"label[for='{input.Id}']");
        Assert.That(labelElement.TextContent.Trim(), Does.StartWith(label));
    }

    // Regression (B-042 point 6): the organizer's description of a single-control field sat above the field's label.
    // It reads as a hint under the control.
    [Test]
    public void Step3_CustomFieldDescription_FollowsTheControl()
    {
        _wizardState.SetState(CreateValidState(s => s with { CurrentStep = 2 }));
        var cut = Render();

        var article = cut.Find($"[data-custom-field-id='{ShortTextFieldId}']");
        var html = article.InnerHtml;
        Assert.That(article.QuerySelector("[data-custom-field-description]")!.TextContent.Trim(), Is.EqualTo("Zkrácené oslovení během tábora."));
        Assert.That(html.IndexOf("Zkrácené oslovení", StringComparison.Ordinal), Is.GreaterThan(html.IndexOf("<input", StringComparison.Ordinal)));
        Assert.That(article.QuerySelectorAll("[data-custom-field-description]"), Has.Length.EqualTo(1));
    }

    // Regression: the required custom checkbox had a literal " *" in its name, no aria-required and its error was
    // not tied to the box (the consents on the next step already were).
    [Test]
    public void Step3_RequiredCustomCheckbox_HasNoAsteriskInItsName_AndIsDescribedByItsError()
    {
        _wizardState.SetState(CreateValidState(s => s with
        {
            CurrentStep = 2,
            ValidationErrors = new Dictionary<string, string>
            {
                [$"CustomField_{CheckboxFieldId:N}"] = "Pole „Souhlas s noční hrou“ je povinné"
            }
        }));
        var cut = Render();

        var input = cut.Find($"[data-custom-field-id='{CheckboxFieldId}'] input[type='checkbox']");
        Assert.That(input.GetAttribute("aria-required"), Is.EqualTo("true"));
        Assert.That(input.GetAttribute("aria-invalid"), Is.EqualTo("true"));
        var label = cut.Find($"label[for='{input.Id}']");
        var spokenLabel = string.Concat(label.ChildNodes
            .Where(n => n is not AngleSharp.Dom.IElement e || e.GetAttribute("aria-hidden") != "true")
            .Select(n => n.TextContent)).Trim();
        Assert.That(spokenLabel, Is.EqualTo("Souhlas s noční hrou"));
        var error = cut.Find($"#{input.GetAttribute("aria-describedby")}");
        Assert.That(error.TextContent.Trim(), Is.EqualTo("Pole „Souhlas s noční hrou“ je povinné"));
    }

    // Regression: the custom file field's input was named „Nahrát soubor“; the field name sat in an unrelated heading.
    [Test]
    public void Step3_CustomFileInput_IsNamedByTheFieldHeading_AndRequired()
    {
        _wizardState.SetState(CreateValidState(s => s with { CurrentStep = 2 }));
        var cut = Render();

        var input = cut.Find("[data-custom-field-type='File'] input[type='file']");
        Assert.That(cut.Find($"#{input.GetAttribute("aria-labelledby")}").TextContent.Trim(), Does.StartWith("Potvrzení o bezinfekčnosti"));
        Assert.That(input.HasAttribute("aria-label"), Is.False);
        Assert.That(input.GetAttribute("aria-required"), Is.EqualTo("true"));
    }

    [Test]
    public void Step3_CustomFileInput_IsDescribedByItsError()
    {
        _wizardState.SetState(CreateValidState(s => s with
        {
            CurrentStep = 2,
            ValidationErrors = new Dictionary<string, string>
            {
                [$"CustomField_{FileFieldId:N}"] = "Pole „Potvrzení o bezinfekčnosti“ je povinné"
            }
        }));
        var cut = Render();

        var input = cut.Find("[data-custom-field-type='File'] input[type='file']");
        Assert.That(input.GetAttribute("aria-invalid"), Is.EqualTo("true"));
        Assert.That(cut.Find($"#{input.GetAttribute("aria-describedby")}").TextContent.Trim(),
            Is.EqualTo("Pole „Potvrzení o bezinfekčnosti“ je povinné"));
    }

    [Test]
    public void Step3_MultiSelectOptions_AreAGroupNamedByTheField_AndNoTypeBadges()
    {
        _wizardState.SetState(CreateValidState(s => s with { CurrentStep = 2 }));
        var cut = Render();

        var group = cut.Find("[data-custom-field-type='MultiSelect'] [role='group']");
        Assert.That(cut.Find($"#{group.GetAttribute("aria-labelledby")}").TextContent.Trim(), Does.StartWith("Oblíbené aktivity"));
        var step = cut.Find("[data-step='custom-fields']").TextContent;
        Assert.That(step, Does.Not.Contain("Krátký text").And.Not.Contain("Výběr").And.Not.Contain("Více možností")
            .And.Not.Contain("Krátká odpověď").And.Not.Contain("Potvrzuji"));
    }

    [Test]
    public void Step3_RequiredCustomFieldError_UsesCzechQuotes()
    {
        _wizardState.SetState(CreateValidState(s => s with { CurrentStep = 2 }));
        var cut = Render();
        _dispatcher.DispatchedActions.Clear();

        cut.Find("button.bg-primary").Click();

        var errors = _dispatcher.DispatchedActions.OfType<SetApplicationWizardValidationErrorsAction>().Single().Errors;
        Assert.That(errors.Values, Does.Contain("Pole „Počet předchozích účastí“ je povinné"));
        Assert.That(errors.Values, Has.None.Contains("'"));
    }

    [Test]
    public void Step3_RendersDynamicCustomFields_ForAllSupportedTypes()
    {
        _wizardState.SetState(CreateValidState(s => s with { CurrentStep = 2 }));
        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("Doplňující údaje"));
        Assert.That(cut.FindAll("[data-custom-field-id]").Count, Is.EqualTo(8));
        Assert.That(cut.Find($"[data-custom-field-id='{ShortTextFieldId}'] input[type='text']"), Is.Not.Null);
        Assert.That(cut.Find($"[data-custom-field-id='{LongTextFieldId}'] textarea"), Is.Not.Null);
        Assert.That(cut.Find($"[data-custom-field-id='{NumberFieldId}'] input[type='number']"), Is.Not.Null);
        Assert.That(cut.Find($"[data-custom-field-id='{DateFieldId}'] input[type='date']"), Is.Not.Null);
        Assert.That(cut.Find($"[data-custom-field-id='{SelectFieldId}'] select"), Is.Not.Null);
        Assert.That(cut.FindAll($"[data-custom-field-id='{MultiSelectFieldId}'] input[type='checkbox']").Count, Is.EqualTo(3));
        Assert.That(cut.Find($"[data-custom-field-id='{CheckboxFieldId}'] input[type='checkbox']"), Is.Not.Null);
        Assert.That(cut.Find($"[data-custom-field-id='{FileFieldId}'] input[type='file']"), Is.Not.Null);
    }

    // B6: the API limits a File field without own validation to the default types and size; the drop zone shows the
    // same limits and refuses the rest at selection, not with the API's 400 after the step was saved.
    [Test]
    public void Step3_FileFieldWithoutOwnValidation_HintsTheDefaultTypesAndSize_AndRefusesOtherTypes()
    {
        var field = _apiClient.CustomFieldsResult.Single(f => f.Id == FileFieldId);
        field.ValidationAllowedFileTypes = null;
        field.ValidationMaxFileSizeMB = null;
        _wizardState.SetState(CreateValidState(s => s with { CurrentStep = 2 }));
        var cut = Render();
        var container = $"[data-custom-field-id='{FileFieldId}']";

        var hint = cut.Find($"{container} [data-upload-hint]").TextContent;
        Assert.That(hint, Does.Contain($"max. {Tabormat.Shared.CustomFieldFileDefaults.MaxFileSizeMB} MB"));
        foreach (var type in Tabormat.Shared.CustomFieldFileDefaults.AllowedFileTypes)
        {
            Assert.That(hint, Does.Contain(type.ToUpperInvariant()));
        }

        BrowserFiles.Select(cut, container, new FakeBrowserFile("stranka.html", "text/html", 1024));

        Assert.That(cut.Find($"{container} [data-upload-error]").TextContent, Does.Contain("nepodporovaný typ"));
    }

    [Test]
    public void Step3_SelectAndMultiSelect_RenderValuesFromApi()
    {
        _wizardState.SetState(CreateValidState(s => s with { CurrentStep = 2 }));
        var cut = Render();

        var select = cut.Find($"[data-custom-field-id='{SelectFieldId}'] select");
        Assert.That(select.InnerHtml, Does.Contain("Vegetariánská strava"));
        Assert.That(select.InnerHtml, Does.Contain("Bezlepková strava"));
        Assert.That(cut.Markup, Does.Contain("Plavání"));
        Assert.That(cut.Markup, Does.Contain("Turistika"));
        Assert.That(cut.Markup, Does.Contain("Tvořivé dílny"));
    }

    [Test]
    public void Step3_ShortTextInput_DispatchesSetCustomFieldValueAction()
    {
        _wizardState.SetState(CreateValidState(s => s with { CurrentStep = 2 }));
        var cut = Render();
        _dispatcher.DispatchedActions.Clear();

        cut.Find($"[data-custom-field-id='{ShortTextFieldId}'] input[type='text']").Input("Doplňující informace");

        var action = _dispatcher.DispatchedActions
            .OfType<SetApplicationWizardCustomFieldValueAction>()
            .LastOrDefault(a => a.Value.CustomFieldId == ShortTextFieldId);
        Assert.That(action, Is.Not.Null);
        Assert.That(action!.Value.FieldType, Is.EqualTo(CustomFieldType.ShortText));
        Assert.That(action.Value.StringValue, Is.EqualTo("Doplňující informace"));
    }

    private IRenderedComponent<ApplicationWizardPage> RenderStep3WithoutNumberAnswer()
    {
        _wizardState.SetState(CreateValidState(s => s with
        {
            CurrentStep = 2,
            CustomFieldValues = s.CustomFieldValues
                .Where(v => v.Key != NumberFieldId)
                .ToDictionary(v => v.Key, v => v.Value)
        }));
        return Render();
    }

    // Audit P3: an unanswered number field showed the minimum ("0") yet "Další" complained that it was required.
    [Test]
    public void Step3_NumberField_IsEmptyUntilAnswered()
    {
        var cut = RenderStep3WithoutNumberAnswer();

        var input = cut.Find($"[data-custom-field-id='{NumberFieldId}'] input[type='number']");
        Assert.That(input.GetAttribute("value") ?? string.Empty, Is.Empty);
    }

    [Test]
    public void Step3_NumberField_ShowsTheStoredAnswer()
    {
        _wizardState.SetState(CreateValidState(s => s with
        {
            CurrentStep = 2,
            CustomFieldValues = new Dictionary<Guid, ApplicationWizardCustomFieldValue>
            {
                [NumberFieldId] = new(NumberFieldId, CustomFieldType.Number, NumberValue: 2.5m)
            }
        }));
        var cut = Render();

        // A number input carries its value with a decimal point whatever the page culture.
        Assert.That(cut.Find($"[data-custom-field-id='{NumberFieldId}'] input[type='number']").GetAttribute("value"), Is.EqualTo("2.5"));
    }

    // The browser sends "0", "2.5" or "4.5" (decimal point) from a number input in any locale; the tests run in cs-CZ.
    [TestCase("0", 0)]
    [TestCase("2.5", 2.5)]
    [TestCase("4.5", 4.5)]
    [TestCase("11", 11)]
    [TestCase("-1", -1)]
    public void Step3_NumberField_AcceptsWhatTheBrowserSends(string typed, double expected)
    {
        var cut = RenderStep3WithoutNumberAnswer();
        _dispatcher.DispatchedActions.Clear();

        cut.Find($"[data-custom-field-id='{NumberFieldId}'] input[type='number']").Change(typed);

        var action = _dispatcher.DispatchedActions.OfType<SetApplicationWizardCustomFieldValueAction>().Single();
        Assert.That(action.Value.CustomFieldId, Is.EqualTo(NumberFieldId));
        Assert.That(action.Value.NumberValue, Is.EqualTo((decimal)expected), "no silent rounding or clamping to the allowed range");
    }

    [Test]
    public void Step3_NumberField_EmptiedAgain_RemovesTheAnswer()
    {
        _wizardState.SetState(CreateValidState(s => s with { CurrentStep = 2 }));
        var cut = Render();
        _dispatcher.DispatchedActions.Clear();

        cut.Find($"[data-custom-field-id='{NumberFieldId}'] input[type='number']").Change(string.Empty);

        Assert.That(_dispatcher.DispatchedActions.OfType<RemoveApplicationWizardCustomFieldValueAction>().Single().CustomFieldId, Is.EqualTo(NumberFieldId));
        Assert.That(_dispatcher.DispatchedActions.OfType<SetApplicationWizardCustomFieldValueAction>(), Is.Empty);
    }

    // Audit P3/O22: with no clamping the range message is the normal path; the bounds come from the API with their scale
    // ("200.00") and were printed as "200,00" / "250,50".
    [TestCase("100", "musí být alespoň 200", "200.00", "250.50")]
    [TestCase("300", "může být maximálně 250,5", "200.00", "250.50")]
    public void Step3_NumberOutOfRange_NamesTheBoundWithoutTrailingZeros(string typed, string expectedPart, string min, string max)
    {
        _apiClient.CustomFieldsResult = new List<CustomFieldResponse>
        {
            new()
            {
                Id = NumberFieldId, CampId = TestCampId, FieldType = CustomFieldType.Number, Label = "Příspěvek", IsRequired = true, SortOrder = 1,
                ValidationMinValue = decimal.Parse(min, System.Globalization.CultureInfo.InvariantCulture),
                ValidationMaxValue = decimal.Parse(max, System.Globalization.CultureInfo.InvariantCulture)
            }
        };
        _wizardState.SetState(CreateValidState(s => s with
        {
            CurrentStep = 2,
            CustomFieldValues = new Dictionary<Guid, ApplicationWizardCustomFieldValue>
            {
                [NumberFieldId] = new(NumberFieldId, CustomFieldType.Number, NumberValue: decimal.Parse(typed, System.Globalization.CultureInfo.InvariantCulture))
            }
        }));
        var cut = Render();
        _dispatcher.DispatchedActions.Clear();

        cut.Find("button.bg-primary").Click();

        var message = _dispatcher.DispatchedActions.OfType<SetApplicationWizardValidationErrorsAction>().Single().Errors.Values.Single();
        Assert.That(message, Does.Contain(expectedPart));
        Assert.That(message, Does.Not.Contain(",00"));
    }

    [Test]
    public void Step3_NextButton_ShowsValidationErrors_WhenCustomFieldsAreInvalid()
    {
        _wizardState.SetState(CreateValidState(s => s with
        {
            CurrentStep = 2,
            CustomFieldValues = new Dictionary<Guid, ApplicationWizardCustomFieldValue>
            {
                [ShortTextFieldId] = new(ShortTextFieldId, CustomFieldType.ShortText, StringValue: "A"),
                [LongTextFieldId] = new(LongTextFieldId, CustomFieldType.LongText, StringValue: "OK"),
                [NumberFieldId] = new(NumberFieldId, CustomFieldType.Number, NumberValue: 0),
                [DateFieldId] = new(DateFieldId, CustomFieldType.Date, DateValue: new DateOnly(2026, 9, 1)),
                [SelectFieldId] = new(SelectFieldId, CustomFieldType.Select, StringValue: "invalid-option"),
                [MultiSelectFieldId] = new(MultiSelectFieldId, CustomFieldType.MultiSelect, MultiSelectValues: ["swim", "hike", "creative"]),
                [CheckboxFieldId] = new(CheckboxFieldId, CustomFieldType.Checkbox, BoolValue: false)
            }
        }));

        var cut = Render();
        _dispatcher.DispatchedActions.Clear();

        cut.Find("button.bg-primary").Click();

        var action = _dispatcher.DispatchedActions.OfType<SetApplicationWizardValidationErrorsAction>().FirstOrDefault();
        Assert.That(action, Is.Not.Null);
        Assert.That(action!.Errors.Keys.Any(k => k.Contains(ShortTextFieldId.ToString("N"), StringComparison.OrdinalIgnoreCase)), Is.True);
        Assert.That(action.Errors.Keys.Any(k => k.Contains(NumberFieldId.ToString("N"), StringComparison.OrdinalIgnoreCase)), Is.True);
        Assert.That(action.Errors.Keys.Any(k => k.Contains(DateFieldId.ToString("N"), StringComparison.OrdinalIgnoreCase)), Is.True);
        Assert.That(action.Errors.Keys.Any(k => k.Contains(SelectFieldId.ToString("N"), StringComparison.OrdinalIgnoreCase)), Is.True);
        Assert.That(action.Errors.Keys.Any(k => k.Contains(MultiSelectFieldId.ToString("N"), StringComparison.OrdinalIgnoreCase)), Is.True);
        Assert.That(action.Errors.Keys.Any(k => k.Contains(CheckboxFieldId.ToString("N"), StringComparison.OrdinalIgnoreCase)), Is.True);
        Assert.That(action.Errors.Keys.Any(k => k.Contains(FileFieldId.ToString("N"), StringComparison.OrdinalIgnoreCase)), Is.True);
        Assert.That(_dispatcher.DispatchedActions.OfType<SetApplicationWizardStepAction>().Any(), Is.False);
    }
}
