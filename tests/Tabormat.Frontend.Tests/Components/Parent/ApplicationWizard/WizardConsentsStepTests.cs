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

/// <summary>Step „Souhlasy“ (WizardConsentsStep), through the page.</summary>
[TestFixture]
public class WizardConsentsStepTests : ApplicationWizardTestBase
{
    [Test]
    public void Step4_RendersConsentFields_WithoutTerms()
    {
        _wizardState.SetState(CreateValidState(s => s with { CurrentStep = 3 }));
        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("Souhlasy"));
        Assert.That(cut.Find("[data-consent-processing] label").TextContent.Trim(), Is.EqualTo(DataProcessingText));
        Assert.That(cut.Markup, Does.Not.Contain("Souhlasím s podmínkami tábora."));
        Assert.That(cut.Markup, Does.Contain("Poznámka rodiče"));
        Assert.That(cut.Markup, Does.Contain("potvrdit všechny povinné souhlasy"));
    }

    [Test]
    public void Step4_RendersConsentFields_WithTerms()
    {
        _apiClient.CampDetailResult = CreateCamp(c => { c.TermsEnabled = true; c.TermsText = "Podmínky účasti na táboře."; });
        _wizardState.SetState(CreateValidState(s => s with { CurrentStep = 3 }));
        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("Souhlasy"));
        Assert.That(cut.Find("[data-consent-processing] label").TextContent.Trim(), Is.EqualTo(DataProcessingText));
        Assert.That(cut.Markup, Does.Contain("Souhlasím s podmínkami tábora."));
        Assert.That(cut.Markup, Does.Contain("Poznámka rodiče"));
        Assert.That(cut.Markup, Does.Contain("potvrdit všechny povinné souhlasy"));
    }

    [Test]
    public void Step4_CampTermsCheckbox_Hidden_WhenTermsDisabled()
    {
        _apiClient.CampDetailResult = CreateCamp(c => { c.TermsEnabled = false; });
        _wizardState.SetState(CreateValidState(s => s with { CurrentStep = 3 }));
        var cut = Render();

        Assert.That(cut.FindAll("[data-consent-terms]").Count, Is.EqualTo(0));
    }

    [Test]
    public void Step4_CampTermsCheckbox_Hidden_WhenTermsTextEmpty()
    {
        _apiClient.CampDetailResult = CreateCamp(c => { c.TermsEnabled = true; c.TermsText = ""; });
        _wizardState.SetState(CreateValidState(s => s with { CurrentStep = 3 }));
        var cut = Render();

        Assert.That(cut.FindAll("[data-consent-terms]").Count, Is.EqualTo(0));
    }

    [Test]
    public void Step4_CampTermsCheckbox_Visible_WhenTermsEnabledAndTextFilled()
    {
        _apiClient.CampDetailResult = CreateCamp(c => { c.TermsEnabled = true; c.TermsText = "Podmínky účasti."; });
        _wizardState.SetState(CreateValidState(s => s with { CurrentStep = 3 }));
        var cut = Render();

        Assert.That(cut.FindAll("[data-consent-terms]").Count, Is.EqualTo(1));
    }

    [Test]
    public void Step4_ShowTermsButton_OpensModal()
    {
        _apiClient.CampDetailResult = CreateCamp(c => { c.TermsEnabled = true; c.TermsText = "Plné znění podmínek tábora."; });
        _wizardState.SetState(CreateValidState(s => s with { CurrentStep = 3 }));
        var cut = Render();

        Assert.That(cut.FindAll("[data-terms-modal-content]").Count, Is.EqualTo(0));

        cut.Find("[data-show-terms]").Click();

        Assert.That(cut.FindAll("[data-terms-modal-content]").Count, Is.EqualTo(1));
        Assert.That(cut.Markup, Does.Contain("Plné znění podmínek tábora."));
        Assert.That(cut.Markup, Does.Contain("Podmínky tábora"));
    }

    // D-063: the modal is a fixed overlay; as an item of the step's space-y section it would get a bottom margin.
    [Test]
    public void Step4_TermsModal_IsNotAnItemOfTheSpacedSection()
    {
        _apiClient.CampDetailResult = CreateCamp(c => { c.TermsEnabled = true; c.TermsText = "Plné znění podmínek tábora."; });
        _wizardState.SetState(CreateValidState(s => s with { CurrentStep = 3 }));
        var cut = Render();

        cut.Find("[data-show-terms]").Click();

        var dialog = cut.Find("[data-terms-modal-content]").Closest("[role='dialog']")!;
        Assert.That(dialog.Closest("section[data-step='consents']"), Is.Null);
        Assert.That(dialog.ParentElement!.ClassList.Any(c => c.StartsWith("space-y-", StringComparison.Ordinal)), Is.False);
    }

    [Test]
    public void Step4_DataProcessingCheckbox_DispatchesSetDataProcessingConsentAction()
    {
        _wizardState.SetState(CreateValidState(s => s with { CurrentStep = 3 }));
        var cut = Render();
        _dispatcher.DispatchedActions.Clear();

        cut.Find("[data-consent-processing] input[type='checkbox']").Change(true);

        var action = _dispatcher.DispatchedActions.OfType<SetDataProcessingConsentAction>().LastOrDefault();
        Assert.That(action, Is.Not.Null);
        Assert.That(action!.Value, Is.True);
    }

    [Test]
    public void Step4_CampTermsCheckbox_DispatchesSetCampTermsConsentAction()
    {
        _apiClient.CampDetailResult = CreateCamp(c => { c.TermsEnabled = true; c.TermsText = "Podmínky účasti."; });
        _wizardState.SetState(CreateValidState(s => s with { CurrentStep = 3 }));
        var cut = Render();
        _dispatcher.DispatchedActions.Clear();

        cut.Find("[data-consent-terms] input[type='checkbox']").Change(true);

        var action = _dispatcher.DispatchedActions.OfType<SetCampTermsConsentAction>().LastOrDefault();
        Assert.That(action, Is.Not.Null);
        Assert.That(action!.Value, Is.True);
    }

    [Test]
    public void Step4_ParentNoteTextarea_DispatchesSetParentNoteAction()
    {
        _wizardState.SetState(CreateValidState(s => s with { CurrentStep = 3 }));
        var cut = Render();
        _dispatcher.DispatchedActions.Clear();

        cut.Find("[data-parent-note] textarea").Input("Prosím o individuální přístup.");

        var action = _dispatcher.DispatchedActions.OfType<SetParentNoteAction>().LastOrDefault();
        Assert.That(action, Is.Not.Null);
        Assert.That(action!.Value, Is.EqualTo("Prosím o individuální přístup."));
    }

    [Test]
    public void Step4_ParentNote_ShowsCounter()
    {
        _wizardState.SetState(CreateValidState(s => s with
        {
            CurrentStep = 3,
            ParentNote = "abc"
        }));

        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("3/1000"));
    }

    // Regression: the consents step disabled "Další" without saying why, unlike the other steps that validate on click.
    [Test]
    public void Step4_NextButton_IsEnabled_WithoutConsents_AndClickNamesTheMissingOnes()
    {
        _wizardState.SetState(CreateValidState(s => s with
        {
            CurrentStep = 3,
            DataProcessingConsent = false,
            CampTermsConsent = false
        }));

        var cut = Render();

        var nextButton = cut.Find("button.bg-primary");
        Assert.That(nextButton.HasAttribute("disabled"), Is.False);
        _dispatcher.DispatchedActions.Clear();
        nextButton.Click();

        var errors = _dispatcher.DispatchedActions.OfType<SetApplicationWizardValidationErrorsAction>().Single().Errors;
        Assert.That(errors.Keys, Is.EqualTo(new[] { "DataProcessingConsent" }));
        Assert.That(_dispatcher.DispatchedActions.OfType<SetApplicationWizardStepAction>(), Is.Empty);
    }

    // GDPR: the organizer's privacy policy must be agreed to when the organizer published one, and only then.
    [TestCase(true, false, true)]
    [TestCase(true, true, false)]
    [TestCase(false, false, false)]
    public void Step4_OrganizerPrivacyPolicyConsent_IsRequiredOnlyWhenThePolicyExists(
        bool policyPublished, bool consented, bool expectError)
    {
        _wizardState.SetState(CreateValidState(s => s with
        {
            CurrentStep = 3,
            DataProcessingConsent = true,
            CampTermsConsent = true,
            OrganizerPrivacyPolicyContent = policyPublished ? "Zásady zpracování osobních údajů pořadatele." : null,
            OrganizerPrivacyPolicyVersion = policyPublished ? 3 : 0,
            OrganizerPrivacyPolicyConsent = consented
        }));
        var cut = Render();
        _dispatcher.DispatchedActions.Clear();

        cut.Find("button.bg-primary").Click();

        if (expectError)
        {
            var errors = _dispatcher.DispatchedActions.OfType<SetApplicationWizardValidationErrorsAction>().Single().Errors;
            Assert.That(errors, Is.EqualTo(new Dictionary<string, string>
            {
                ["OrganizerPrivacyPolicyConsent"] = "Pro pokračování potvrďte tento souhlas"
            }));
            Assert.That(_dispatcher.DispatchedActions.OfType<SetApplicationWizardStepAction>(), Is.Empty);
        }
        else
        {
            Assert.That(_dispatcher.DispatchedActions.OfType<SetApplicationWizardValidationErrorsAction>(), Is.Empty);
            Assert.That(_dispatcher.DispatchedActions.OfType<SetApplicationWizardStepAction>().Single().Step, Is.EqualTo(4));
        }
    }

    // The parent consents to the organizer's policy only: the platform's policy is neither asked for nor required.
    [Test]
    public void Step4_OnlyThePolicyOfTheOrganizer_IsAskedFor_NoOtherPolicyIsRequired()
    {
        _wizardState.SetState(CreateValidState(s => s with
        {
            CurrentStep = 3,
            DataProcessingConsent = true,
            CampTermsConsent = true
        }));
        var cut = Render();

        Assert.That(cut.FindAll("[data-consent-platform-privacy]"), Is.Empty);
        Assert.That(cut.Markup, Does.Not.Contain("zásady platformy").And.Not.Contain("platformou"));

        _dispatcher.DispatchedActions.Clear();
        cut.Find("button.bg-primary").Click();

        Assert.That(_dispatcher.DispatchedActions.OfType<SetApplicationWizardValidationErrorsAction>(), Is.Empty);
        Assert.That(_dispatcher.DispatchedActions.OfType<SetApplicationWizardStepAction>().Single().Step, Is.EqualTo(4));
    }

    [Test]
    public void Step4_MissingConsent_IsMarkedInvalidAndDescribedByItsError()
    {
        _wizardState.SetState(CreateValidState(s => s with
        {
            CurrentStep = 3,
            ValidationErrors = new Dictionary<string, string>
            {
                ["DataProcessingConsent"] = "Pro pokračování potvrďte tento souhlas"
            }
        }));

        var cut = Render();

        var box = cut.Find("[data-consent-processing] input[type='checkbox']");
        Assert.That(box.GetAttribute("aria-invalid"), Is.EqualTo("true"));
        Assert.That(cut.Find($"#{box.GetAttribute("aria-describedby")}").TextContent, Is.EqualTo("Pro pokračování potvrďte tento souhlas"));
    }

    [Test]
    public void Step4_NextButton_IsEnabled_WhenDataProcessingConsentAccepted_NoTerms()
    {
        _wizardState.SetState(CreateValidState(s => s with
        {
            CurrentStep = 3,
            DataProcessingConsent = true,
            CampTermsConsent = false
        }));

        var cut = Render();

        var nextButton = cut.Find("button.bg-primary");
        Assert.That(nextButton.HasAttribute("disabled"), Is.False);
    }

    [Test]
    public void Step4_NextButton_IsEnabled_WhenTermsEnabled_ButNotAccepted()
    {
        _apiClient.CampDetailResult = CreateCamp(c => { c.TermsEnabled = true; c.TermsText = "Podmínky."; });
        _wizardState.SetState(CreateValidState(s => s with
        {
            CurrentStep = 3,
            DataProcessingConsent = true,
            CampTermsConsent = false
        }));

        var cut = Render();

        var nextButton = cut.Find("button.bg-primary");
        Assert.That(nextButton.HasAttribute("disabled"), Is.False);
    }

    [Test]
    public void Step4_NextButton_IsEnabled_WhenTermsEnabled_AndAccepted()
    {
        _apiClient.CampDetailResult = CreateCamp(c => { c.TermsEnabled = true; c.TermsText = "Podmínky."; });
        _wizardState.SetState(CreateValidState(s => s with
        {
            CurrentStep = 3,
            DataProcessingConsent = true,
            CampTermsConsent = true
        }));

        var cut = Render();

        var nextButton = cut.Find("button.bg-primary");
        Assert.That(nextButton.HasAttribute("disabled"), Is.False);
    }

    [Test]
    public void Step4_Validation_SkipsCampTerms_WhenTermsDisabled()
    {
        _wizardState.SetState(CreateValidState(s => s with
        {
            CurrentStep = 3,
            DataProcessingConsent = true,
            CampTermsConsent = false
        }));
        var cut = Render();
        _dispatcher.DispatchedActions.Clear();

        cut.Find("button.bg-primary").Click();

        Assert.That(_dispatcher.DispatchedActions.OfType<SetApplicationWizardStepAction>().Any(a => a.Step == 4), Is.True);
    }

    [Test]
    public void Step4_NextButton_ShowsValidationError_WhenParentNoteIsTooLong()
    {
        _wizardState.SetState(CreateValidState(s => s with
        {
            CurrentStep = 3,
            DataProcessingConsent = true,
            CampTermsConsent = true,
            ParentNote = new string('a', 1001)
        }));
        var cut = Render();
        _dispatcher.DispatchedActions.Clear();

        cut.Find("button.bg-primary").Click();

        var action = _dispatcher.DispatchedActions.OfType<SetApplicationWizardValidationErrorsAction>().FirstOrDefault();
        Assert.That(action, Is.Not.Null);
        Assert.That(action!.Errors.ContainsKey("ParentNote"), Is.True);
        Assert.That(_dispatcher.DispatchedActions.OfType<SetApplicationWizardStepAction>().Any(), Is.False);
    }

    [Test]
    public void Step4_NextButton_DispatchesNextStep_WhenStep4IsValid()
    {
        _wizardState.SetState(CreateValidState(s => s with
        {
            CurrentStep = 3,
            DataProcessingConsent = true,
            CampTermsConsent = true,
            ParentNote = "Bez doplňujících poznámek."
        }));
        var cut = Render();
        _dispatcher.DispatchedActions.Clear();

        cut.Find("button.bg-primary").Click();

        Assert.That(_dispatcher.DispatchedActions, Has.Some.TypeOf<ClearApplicationWizardValidationErrorsAction>());
        // Step 4 = Documents, which is the next step after consents when camp has documents
        Assert.That(_dispatcher.DispatchedActions.OfType<SetApplicationWizardStepAction>().Any(a => a.Step == 4), Is.True);
        Assert.That(_dispatcher.DispatchedActions.OfType<SetApplicationWizardValidationErrorsAction>().Any(), Is.False);
    }

    // Tabormat ships no wording: the boxes carry the organizer's own texts, kept as written (line breaks too), the box at their first line.
    [Test]
    public void Step4_TheConsentBoxes_CarryTheOrganizersOwnTexts()
    {
        const string multiline = "První odstavec ukázkového souhlasu.\nDruhý odstavec – není právní vzor.";
        _wizardState.SetState(CreateValidState(s => s with
        {
            CurrentStep = 3,
            DataProcessingText = multiline,
            OrganizerPrivacyPolicyContent = "Zásady zpracování osobních údajů pořadatele.",
            OrganizerPrivacyPolicyVersion = 2,
        }));

        var cut = Render();

        var processing = cut.Find("[data-consent-processing] label");
        Assert.Multiple(() =>
        {
            Assert.That(processing.TextContent.Trim(), Is.EqualTo(multiline));
            Assert.That(processing.ClassList, Does.Contain("whitespace-pre-line"));
            Assert.That(cut.Find("[data-consent-processing] input").ParentElement!.ClassList, Does.Contain("items-start"));
            Assert.That(cut.Find("[data-consent-organizer-privacy] label").TextContent.Trim(), Is.EqualTo(PrivacyPolicyConsentText));
            Assert.That(cut.FindAll("[data-show-privacy-policy]"), Has.Count.EqualTo(1), "the policy is still a click away");
            Assert.That(cut.FindAll("[data-consent-texts-missing]"), Is.Empty);
        });
    }

    // An organizer without consent texts (a registration opened before they existed): the step says the application cannot be sent and lets nobody on.
    [Test]
    public void Step4_WithoutTheOrganizersTexts_SaysTheApplicationCannotBeSent_AndStops()
    {
        _wizardState.SetState(CreateValidState(s => s with
        {
            CurrentStep = 3,
            DataProcessingText = null,
            DataProcessingVersion = 0,
            PrivacyPolicyConsentText = null,
            PrivacyPolicyConsentTextVersion = 0,
            OrganizerPrivacyPolicyContent = "Zásady zpracování osobních údajů pořadatele.",
        }));
        var cut = Render();

        Assert.That(cut.Find("[data-consent-texts-missing]").TextContent, Does.Contain("Pořadatel zatím nevyplnil texty souhlasů, přihlášku proto nelze odeslat."));
        Assert.That(cut.FindAll("[data-consent-processing]"), Is.Empty);
        Assert.That(cut.FindAll("[data-consent-organizer-privacy]"), Is.Empty);

        _dispatcher.DispatchedActions.Clear();
        cut.Find("button.bg-primary").Click();

        var errors = _dispatcher.DispatchedActions.OfType<SetApplicationWizardValidationErrorsAction>().Single().Errors;
        Assert.That(errors.Keys, Is.EqualTo(new[] { "ConsentTexts" }));
        Assert.That(_dispatcher.DispatchedActions.OfType<SetApplicationWizardStepAction>(), Is.Empty);
    }

    // A failed load is not "the organizer has none": the step says to reload.
    [Test]
    public void Step4_WhenTheTextsCouldNotBeLoaded_SaysSo()
    {
        _apiClient.CampPrivacyException = new HttpRequestException("offline");
        _wizardState.SetState(CreateValidState(s => s with { CurrentStep = 3, DataProcessingText = null, PrivacyPolicyConsentText = null }));

        var cut = Render();

        Assert.That(cut.Find("[data-consent-texts-error]").TextContent, Does.Contain("Texty souhlasů pořadatele se nepodařilo načíst. Načtěte stránku znovu."));
        Assert.That(cut.FindAll("[data-consent-texts-missing]"), Is.Empty);
    }
}
