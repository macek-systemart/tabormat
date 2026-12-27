using Bunit;
using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Store.ApplicationWizard;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;
using static Tabormat.Frontend.Tests.TestDoubles.ApplicationWizardTestData;
using ApplicationWizardPage = Tabormat.Frontend.Pages.Parent.ApplicationWizard;
using Steps = Tabormat.Frontend.Components.Parent.ApplicationWizard.ApplicationWizardSteps;

namespace Tabormat.Frontend.Tests.Components.Parent.ApplicationWizard;

/// <summary>Step „Souhlasy“ (WizardConsentsStep), through the page.</summary>
[TestFixture]
public class WizardConsentsStepTests : ApplicationWizardTestBase
{
    private IRenderedComponent<ApplicationWizardPage> Step(params ConsentDefinition[] definitions)
    {
        _apiClient.CampPrivacyResult = ConsentInfo(definitions);
        _wizardState.SetState(_wizardState.Value with { CurrentStep = Steps.Consents });
        var cut = Render();
        _dispatcher.DispatchedActions.Clear();
        return cut;
    }

    [Test]
    public void OnlyActiveConsents_AreShownWithTheirOwnWordingAndMode()
    {
        const string multiline = "První odstavec ukázkového souhlasu.\nDruhý odstavec – není právní vzor.";
        var cut = Step(Processing with { Description = multiline }, Policy, Cancellation);
        var section = cut.Find("[data-step='consents']");
        Assert.That(section.TextContent, Does.Contain("potvrdit všechny povinné souhlasy").And.Contain("Poznámka rodiče"));
        Assert.That(cut.FindAll("[data-consent-terms], [data-consent-platform-privacy], [data-consent-texts-missing]"), Is.Empty);
        Assert.That(section.TextContent, Does.Not.Contain("zásady platformy").And.Not.Contain("platformou"));
        Assert.That(cut.FindAll("[data-consent-key] input:checked"), Is.Empty);
        Assert.That(cut.FindAll("[data-consent-key] input"), Has.Count.EqualTo(3));
        var processing = cut.Find("[data-consent-processing] label");
        Assert.That(processing.TextContent.Trim(), Does.StartWith(multiline));
        Assert.That(processing.ClassList, Does.Contain("whitespace-pre-line"));
        Assert.That(cut.Find("[data-consent-processing] input").ParentElement!.ClassList, Does.Contain("items-start"));
        Assert.That(cut.Find("[data-consent-processing] input").GetAttribute("aria-required"), Is.EqualTo("true"));
        Assert.That(cut.Find("[data-consent-organizer-privacy] label").TextContent, Does.Contain(PrivacyPolicyConsentText));
        Assert.That(cut.FindAll("[data-show-privacy-policy]"), Has.Count.EqualTo(1));
        Assert.That(cut.Find("[data-consent-processing]").TextContent, Does.Contain("Povinné"));
        Assert.That(cut.Find($"[data-consent-key='{Cancellation.Key}']").TextContent, Does.Contain(Cancellation.Description).And.Not.Contain("ovinné"), "only the required consents are marked");
    }

    [Test]
    public void ReadingAnyDocument_DoesNotGiveConsent_AndTheDialogIsOutsideTheSpacedSection()
    {
        var cut = Step(Processing, Policy, Terms, Cancellation);
        foreach (var item in new[] { Processing, Policy, Terms, Cancellation })
        {
            Assert.That(cut.FindAll("[data-consent-document]"), Is.Empty);
            cut.Find($"[data-consent-key='{item.Key}'] button").Click();
            var text = cut.Find("[data-consent-document]");
            Assert.That(text.GetAttribute("tabindex"), Is.EqualTo("0"));
            Assert.That(text.TextContent, Does.Contain(item.Text).And.Contain(item.Name).And.Contain($"Verze {item.Version}"));
            var dialog = text.Closest("[role='dialog']")!;
            Assert.That(dialog.Closest("section[data-step='consents']"), Is.Null);
            Assert.That(dialog.ParentElement!.ClassList.Any(c => c.StartsWith("space-y-", StringComparison.Ordinal)), Is.False);
            cut.Find("[data-modal-footer] button").Click();
        }
        Assert.That(_dispatcher.DispatchedActions.OfType<SetConsentAnswerAction>(), Is.Empty);
    }

    [Test]
    public void Checkboxes_DispatchTheirOwnKeys()
    {
        var cut = Step(Processing, Policy, Terms, Cancellation);
        foreach (var item in new[] { Processing, Policy, Terms, Cancellation })
        {
            cut.Find($"[data-consent-key='{item.Key}'] input").Change(true);
            Assert.That(_dispatcher.DispatchedActions.OfType<SetConsentAnswerAction>().Last(), Is.EqualTo(new SetConsentAnswerAction(item.Key, true)));
        }
    }

    [Test]
    public void Next_IsEnabled_AndNamesOnlyTheMissingRequiredItems()
    {
        _wizardState.SetState(CreateValidState() with { AcceptedConsents = [Terms.Key] });
        var cut = Step(Processing, Terms, Policy with { Mode = ApplicationFieldMode.Optional }, Cancellation with { Mode = ApplicationFieldMode.Required });
        var next = cut.Find("[data-wizard-next]");
        Assert.That(next.HasAttribute("disabled"), Is.False);
        next.Click();
        var errors = _dispatcher.DispatchedActions.OfType<SetApplicationWizardValidationErrorsAction>().Single().Errors;
        Assert.That(errors.Keys, Is.EquivalentTo(new[] { Processing.Key, Cancellation.Key }));
        Assert.That(_dispatcher.DispatchedActions.OfType<SetApplicationWizardStepAction>(), Is.Empty);
    }

    [Test]
    public void MissingConsent_IsMarkedInvalidAndDescribedByItsError()
    {
        _wizardState.SetState(CreateValidState() with { ValidationErrors = new() { [Processing.Key] = ApplicationWizardValidator.ConfirmThisConsent } });
        var cut = Step(Processing);
        var box = cut.Find("[data-consent-processing] input[type='checkbox']");
        Assert.That(box.GetAttribute("aria-invalid"), Is.EqualTo("true"));
        Assert.That(cut.Find($"#{box.GetAttribute("aria-describedby")}").TextContent, Is.EqualTo("Pro pokračování potvrďte tento souhlas"));
    }

    [TestCase(true, false, true)]
    [TestCase(true, true, false)]
    [TestCase(false, false, false)]
    public void ThePolicyIsRequiredOnlyWhenConfigured(bool required, bool consented, bool expectError)
    {
        var state = CreateValidState() with { AcceptedConsents = consented ? [Processing.Key, Policy.Key] : [Processing.Key] };
        _wizardState.SetState(state);
        var cut = Step(Processing, Policy with { Mode = required ? ApplicationFieldMode.Required : ApplicationFieldMode.Optional }, Cancellation);
        cut.Find("[data-wizard-next]").Click();
        if (expectError)
        {
            var errors = _dispatcher.DispatchedActions.OfType<SetApplicationWizardValidationErrorsAction>().Single().Errors;
            Assert.That(errors.Keys, Is.EqualTo(new[] { Policy.Key }));
            Assert.That(_dispatcher.DispatchedActions.OfType<SetApplicationWizardStepAction>(), Is.Empty);
        }
        else
        {
            Assert.That(_dispatcher.DispatchedActions, Has.Some.TypeOf<ClearApplicationWizardValidationErrorsAction>());
            Assert.That(_dispatcher.DispatchedActions.OfType<SetApplicationWizardStepAction>().Single().Step, Is.EqualTo(Steps.Documents));
        }
    }

    [Test]
    public void EmptySetWithRequiredNote_KeepsTheNoteCounterValidationAndChange()
    {
        _apiClient.CampDetailResult.FieldSettings = Modes((ApplicationFieldCatalog.ParentNote, ApplicationFieldMode.Required));
        _wizardState.SetState(CreateValidState() with { ParentNote = "abc" });
        var cut = Step();
        Assert.That(cut.Find("[data-step='consents'] h1").TextContent, Is.EqualTo("Poznámka rodiče"));
        Assert.That(cut.Markup, Does.Contain("3/1000"));
        Assert.That(cut.FindAll("[data-consent-key]"), Is.Empty);
        cut.Find("[data-parent-note] textarea").Input("Vzkaz");
        Assert.That(_dispatcher.DispatchedActions.OfType<SetParentNoteAction>().Single().Value, Is.EqualTo("Vzkaz"));
        foreach (var note in new[] { "   ", new string('a', 1001) })
        {
            _wizardState.SetState(_wizardState.Value with { ParentNote = note });
            cut.Find("[data-wizard-next]").Click();
            Assert.That(_dispatcher.DispatchedActions.OfType<SetApplicationWizardValidationErrorsAction>().Last().Errors.Keys, Is.EqualTo(new[] { "ParentNote" }));
        }
        Assert.That(_dispatcher.DispatchedActions.OfType<SetApplicationWizardStepAction>(), Is.Empty);
    }

    [Test]
    public void EmptySetWithNoNote_SkipsTheStepAndHidesItsReviewSection()
    {
        _apiClient.CampDetailResult.FieldSettings = Modes((ApplicationFieldCatalog.ParentNote, ApplicationFieldMode.Hidden));
        _apiClient.CampPrivacyResult = ConsentInfo();
        _apiClient.RequiredDocumentsResult = [];
        _wizardState.SetState(CreateReviewReadyState());
        var cut = Render();
        Assert.That(cut.FindAll("[data-review-section='consents']"), Is.Empty);
        Assert.That(cut.Markup, Does.Not.Contain("Souhlasy"));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void MissingOrUnavailableWording_BlocksNextAndCanBeRetried(bool offline)
    {
        _apiClient.CampPrivacyResult = new();
        if (offline) _apiClient.CampPrivacyException = new HttpRequestException("offline");
        _wizardState.SetState(CreateValidState() with { CurrentStep = Steps.Consents, ParentNote = "Poznámka" });
        var cut = Render();
        Assert.That(cut.FindAll("[data-consent-key]"), Is.Empty);
        Assert.That(cut.FindAll("[data-consent-texts-error]").Count, Is.EqualTo(offline ? 1 : 0));
        Assert.That(cut.FindAll("[data-consent-texts-missing]").Count, Is.EqualTo(offline ? 0 : 1));
        cut.Find("[data-wizard-next]").Click();
        Assert.That(_dispatcher.DispatchedActions.OfType<SetApplicationWizardValidationErrorsAction>().Last().Errors.Keys, Is.EqualTo(new[] { "ConsentTexts" }));
        Assert.That(_dispatcher.DispatchedActions.OfType<SetApplicationWizardStepAction>(), Is.Empty);
        _apiClient.CampPrivacyException = null;
        _apiClient.CampPrivacyResult = ConsentInfo(Processing);
        cut.Find("[data-step='consents'] button").Click();
        Assert.That(cut.FindAll("[data-consent-processing]"), Has.Count.EqualTo(1));
        Assert.That(cut.Find("[data-parent-note] textarea").TextContent, Is.EqualTo("Poznámka"));
    }

    [TestCase(true)]
    [TestCase(false)]
    public void ChangedOnSaveOrSubmit_ReloadsOnlyChangedConsentsWithoutLosingAnswers(bool duringSave)
    {
        _apiClient.CampPrivacyResult = ConsentInfo(Processing, Policy, Terms);
        var initial = CreateReviewReadyState() with { AcceptedConsents = [Processing.Key, Policy.Key, Terms.Key] };
        _wizardState.SetState(initial);
        _dispatcher.Reduce = action => _wizardState.SetStateWithoutNotify(action switch
        {
            SetApplicationWizardStepAction a => ApplicationWizardReducers.ReduceSetApplicationWizardStepAction(_wizardState.Value, a),
            SetApplicationWizardValidationErrorsAction a => ApplicationWizardReducers.ReduceSetApplicationWizardValidationErrorsAction(_wizardState.Value, a),
            RefreshConsentAnswersAction a => ApplicationWizardReducers.ReduceRefreshConsentAnswersAction(_wizardState.Value, a),
            _ => _wizardState.Value
        });
        var cut = Render();
        _apiClient.CampPrivacyResult = ConsentInfo(Processing, Policy with { PolicyVersion = 4 }, Terms with { Mode = ApplicationFieldMode.Optional }, Cancellation);
        var conflict = new ApiException<ProblemDetails>("Error", 400, "", null!, new ProblemDetails { Detail = "Texty souhlasů se změnily." }, null!);
        if (duringSave) _apiClient.ConsentsPutException = conflict;
        else _apiClient.SubmitException = conflict;
        cut.Find("[data-wizard-next]").Click();
        cut.FindAll("button").First(button => button.TextContent.Trim() == "Odeslat přihlášku").Click();
        cut.WaitForElement("[data-step='consents']");
        Assert.That(cut.Find("[data-questions-changed]").TextContent, Does.Contain("Souhlasy se mezitím změnily"));
        Assert.That(_wizardState.Value.AcceptedConsents, Is.EquivalentTo(new[] { Processing.Key }));
        Assert.That(_wizardState.Value.ValidationErrors.Keys, Is.EquivalentTo(new[] { Policy.Key }));
        Assert.That(_wizardState.Value.ParentNote, Is.EqualTo(initial.ParentNote));
        Assert.That(_wizardState.Value.CustomFieldValues, Is.SameAs(initial.CustomFieldValues));
        Assert.That(_wizardState.Value.UploadedDocuments, Is.SameAs(initial.UploadedDocuments));
    }
}
