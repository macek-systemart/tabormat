using ApplicationWizardSteps = Tabormat.Frontend.Components.Parent.ApplicationWizard.ApplicationWizardSteps;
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
using Tabormat.Frontend.Pages.Parent;
using Tabormat.Frontend.Tests.Components.Parent.ApplicationWizard;

namespace Tabormat.Frontend.Tests.Pages.Parent;

/// <summary>
/// The application wizard page: loading, the closed, full and error states, the leave guard, the step navigation,
/// the stepper and the submission. Each step's own tests are in Components/Parent/ApplicationWizard.
/// </summary>
[TestFixture]
public class ApplicationWizardTests : ApplicationWizardTestBase
{
    [Test]
    public void RendersWizardWithSixSteps()
    {
        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("Dítě"));
        Assert.That(cut.Markup, Does.Contain("Zákonní zástupci"));
        Assert.That(cut.Markup, Does.Contain("Doplňující údaje"));
        Assert.That(cut.Markup, Does.Contain("Souhlasy"));
        Assert.That(cut.Markup, Does.Contain("Dokumenty"));
        Assert.That(cut.Markup, Does.Contain("Kontrola"));
    }

    [Test]
    public void CallsCampAndInsuranceApisOnLoad()
    {
        Render();

        Assert.That(_apiClient.CampDetailCalled, Is.True);
        Assert.That(_apiClient.LastCampId, Is.EqualTo(TestCampId));
        Assert.That(_apiClient.HealthInsuranceCalled, Is.True);
    }

    // The consents step shows the organizer's policy of this camp: it is loaded with the camp and handed to the store.
    [Test]
    public void LoadsTheOrganizersPrivacyPolicyOfTheCampIntoTheStore()
    {
        _apiClient.CampPrivacyResult = new CampPrivacyInfoResponse
        {
            OrganizerPrivacyPolicyContent = "Zásady zpracování osobních údajů pořadatele.",
            OrganizerPrivacyPolicyVersion = 3,
            DataProcessingText = DataProcessingText,
            DataProcessingVersion = 2,
            PrivacyPolicyConsentText = PrivacyPolicyConsentText,
            PrivacyPolicyConsentTextVersion = 5,
        };

        Render();

        Assert.That(_apiClient.LastPrivacyCampId, Is.EqualTo(TestCampId));
        Assert.That(_dispatcher.DispatchedActions.OfType<SetOrganizerPrivacyPolicyContentAction>().Single(),
            Is.EqualTo(new SetOrganizerPrivacyPolicyContentAction("Zásady zpracování osobních údajů pořadatele.", 3)));
        Assert.That(_dispatcher.DispatchedActions.OfType<SetOrganizerConsentTextsAction>().Single(),
            Is.EqualTo(new SetOrganizerConsentTextsAction(DataProcessingText, 2, PrivacyPolicyConsentText, 5)));
    }

    // Not critical: an organizer without a policy (404) must not stop the wizard.
    [Test]
    public void MissingOrganizerPrivacyPolicy_DoesNotStopTheWizard()
    {
        var cut = Render();

        Assert.That(_apiClient.LastPrivacyCampId, Is.EqualTo(TestCampId));
        Assert.That(_dispatcher.DispatchedActions.OfType<SetOrganizerPrivacyPolicyContentAction>(), Is.Empty);
        Assert.That(_dispatcher.DispatchedActions.OfType<SetOrganizerConsentTextsAction>().Single(),
            Is.EqualTo(new SetOrganizerConsentTextsAction(null, 0, null, 0)), "no texts either: the consents step says so");
        Assert.That(cut.Markup, Does.Contain("Dítě"));
    }

    [Test]
    public void CallsHealthInsuranceEndpointWithIncludeInactiveFalse()
    {
        Render();

        Assert.That(_apiClient.LastIncludeInactive, Is.False);
    }

    [Test]
    public void ShowsLoadingStatusWhileTheCampLoads()
    {
        _apiClient.CampDetailGate = new TaskCompletionSource();
        var cut = Render();

        Assert.That(cut.FindAll("[role='status'][aria-label='Načítání']"), Is.Not.Empty);
        Assert.That(cut.FindAll("button.bg-primary"), Is.Empty, "the wizard form is not rendered yet");
    }

    [Test]
    public void ShowsErrorWhenLoadFails()
    {
        _apiClient.CampDetailException = new ApiException<ProblemDetails>(
            "Error", 404, "", null!,
            new ProblemDetails { Detail = "Tábor nebyl nalezen." }, null!);

        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("Tábor nebyl nalezen."));
    }

    // Regression: leaving the wizard (logo, account link, browser back) silently threw away everything typed in.
    [Test]
    public void LeavingWithTypedData_AsksFirst_StayKeepsThePage_LeaveNavigates()
    {
        _wizardState.SetState(CreateValidState());
        var navigation = _ctx.Services.GetRequiredService<NavigationManager>();
        var cut = Render();
        var start = navigation.Uri;

        cut.InvokeAsync(() => navigation.NavigateTo("/parent/camps"));

        cut.WaitForAssertion(() => Assert.That(cut.Find("[role='dialog']").TextContent, Does.Contain("Odejít z přihlášky?")));
        Assert.That(navigation.Uri, Is.EqualTo(start));

        cut.FindAll("[role='dialog'] button").First(b => b.TextContent.Trim() == "Zůstat").Click();
        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[role='dialog']"), Is.Empty));
        Assert.That(navigation.Uri, Is.EqualTo(start));

        cut.InvokeAsync(() => navigation.NavigateTo("/parent/camps"));
        cut.WaitForAssertion(() => cut.Find("[role='dialog']"));
        cut.FindAll("[role='dialog'] button").First(b => b.TextContent.Trim() == "Odejít").Click();

        cut.WaitForAssertion(() => Assert.That(navigation.Uri, Does.EndWith("/parent/camps")));
    }

    [Test]
    public void LeavingAnUntouchedWizard_DoesNotAsk()
    {
        var navigation = _ctx.Services.GetRequiredService<NavigationManager>();
        var cut = Render();

        cut.InvokeAsync(() => navigation.NavigateTo("/parent/camps"));

        cut.WaitForAssertion(() => Assert.That(navigation.Uri, Does.EndWith("/parent/camps")));
        Assert.That(cut.FindAll("[role='dialog']"), Is.Empty);
    }

    [Test]
    public void ActionBar_HasAWayBackToTheCamp()
    {
        var cut = Render();

        var cancel = cut.Find("[data-wizard-actions] a[data-wizard-cancel]");
        Assert.That(cancel.GetAttribute("href"), Is.EqualTo($"/parent/camps/{TestCampId}"));
        Assert.That(cancel.TextContent.Trim(), Is.EqualTo("Zrušit"));
    }

    // Regression: a failed load was a bare alert without retry or a way back.
    [Test]
    public void LoadFailure_OffersRetryAndWayBackToTheCamp()
    {
        _apiClient.CampDetailException = new HttpRequestException("offline");

        var cut = Render();

        Assert.That(cut.Find("[data-error-state]").TextContent, Does.Contain("Nepodařilo se připojit k serveru."));
        Assert.That(cut.Find("[data-back-to-camp]").GetAttribute("href"), Is.EqualTo($"/parent/camps/{TestCampId}"));
        Assert.That(cut.FindAll("[data-wizard]"), Is.Empty);

        _apiClient.CampDetailException = null;
        cut.Find("[data-retry-button]").Click();

        cut.WaitForAssertion(() =>
        {
            Assert.That(cut.FindAll("[data-error-state]"), Is.Empty);
            Assert.That(cut.FindAll("[data-wizard]"), Has.Count.EqualTo(1));
        });
    }

    // Regression: a camp with closed registration opened the whole wizard; the server rejected it only at the end.
    [Test]
    public void ClosedRegistration_ShowsClosedStateInsteadOfTheForm()
    {
        _apiClient.CampDetailResult = CreateCamp(c => c.IsRegistrationOpen = false);

        var cut = Render();

        var closed = cut.Find("[data-registration-closed]");
        Assert.That(closed.QuerySelector("h1")!.TextContent.Trim(), Is.EqualTo("Přihlášky jsou uzavřené"));
        Assert.That(closed.TextContent, Does.Contain("Letní dobrodružství"));
        Assert.That(cut.Find("[data-back-to-camp]").GetAttribute("href"), Is.EqualTo($"/parent/camps/{TestCampId}"));
        Assert.That(cut.Find("[data-back-to-catalog]").GetAttribute("href"), Is.EqualTo("/parent/camps"));
        Assert.That(cut.FindAll("[data-wizard]"), Is.Empty);
    }

    // Audit P5: every place was taken, yet the wizard let the parent fill all steps; the server refused at "Odeslat".
    [Test]
    public void FullCamp_ShowsTheFullStateInsteadOfTheForm()
    {
        _apiClient.CampDetailResult = CreateCamp(c => c.IsFull = true);

        var cut = Render();

        var full = cut.Find("[data-camp-full]");
        Assert.That(full.QuerySelector("h1")!.TextContent.Trim(), Is.EqualTo("Kapacita je naplněna"));
        Assert.That(full.TextContent, Does.Contain("Letní dobrodružství"));
        Assert.That(full.TextContent, Does.Contain("už nejsou volná místa"));
        Assert.That(cut.Find("[data-back-to-camp]").GetAttribute("href"), Is.EqualTo($"/parent/camps/{TestCampId}"));
        Assert.That(cut.FindAll("[data-wizard]"), Is.Empty);
    }

    // D-128: with a waitlist the form opens on a full camp, and says up front that the application will wait and hold no place.
    [Test]
    public void FullCampWithAWaitlist_OpensTheForm_AndSaysTheApplicationWillWait()
    {
        _apiClient.CampDetailResult = CreateCamp(c => { c.IsFull = true; c.AllowWaitlist = true; });

        var cut = Render();

        Assert.That(cut.FindAll("[data-camp-full]"), Is.Empty);
        Assert.That(cut.FindAll("[data-registration-closed]"), Is.Empty);
        Assert.That(cut.Find("[data-waitlist-notice]").TextContent, Does.Contain("čekací listinu").And.Contain("místo nedrží")
            .And.Contain("dřívější náhradníci"), "the notice also covers a free place that the substitutes are first in line for (D-133)");
    }

    [Test]
    public void OpenCampWithAWaitlist_HasNoWaitlistNotice()
    {
        _apiClient.CampDetailResult = CreateCamp(c => { c.IsFull = false; c.AllowWaitlist = true; });

        var cut = Render();

        Assert.That(cut.FindAll("[data-waitlist-notice]"), Is.Empty);
    }

    [Test]
    public void FullCamp_ClosedRegistrationWinsWithTheClosedWording()
    {
        _apiClient.CampDetailResult = CreateCamp(c => { c.IsFull = true; c.IsRegistrationOpen = false; });

        var cut = Render();

        Assert.That(cut.Find("[data-registration-closed] h1").TextContent.Trim(), Is.EqualTo("Přihlášky jsou uzavřené"));
        Assert.That(cut.FindAll("[data-camp-full]"), Is.Empty);
    }

    [Test]
    public void ClosedRegistration_AnonymousVisitorDoesNotGetTheLoginStep()
    {
        _authState.SetState(new AuthState { IsAuthenticated = false, IsStoreInitialized = true });
        _apiClient.CampDetailResult = CreateCamp(c => c.IsRegistrationOpen = false);

        var cut = Render();

        Assert.That(cut.FindAll("[data-registration-closed]"), Has.Count.EqualTo(1));
        Assert.That(cut.FindAll("[data-step='auth']"), Is.Empty);
        // The parent catalog would send a visitor to the login page; the public catalog is "/".
        Assert.That(cut.Find("[data-back-to-catalog]").GetAttribute("href"), Is.EqualTo("/"));
    }

    // Regression (UX review 2026-11): after a rejected "Další" a corrected field kept "Jméno je povinné" (and its red
    // border) until the next "Další". A change drops the errors the step no longer has; a field still wrong keeps its.
    [Test]
    public void FieldChange_AfterRejectedNext_DropsTheErrorsTheStepNoLongerHas()
    {
        _wizardState.SetState(CreateValidState(s => s with { FirstName = string.Empty, LastName = string.Empty }));
        var cut = Render();
        cut.Find("[data-wizard-next]").Click();
        var shown = _dispatcher.DispatchedActions.OfType<SetApplicationWizardValidationErrorsAction>().Last().Errors;
        Assert.That(shown.Keys, Is.EquivalentTo(new[] { "FirstName", "LastName" }));

        // The store applied the errors and then the first name the parent typed.
        _wizardState.SetState(_wizardState.Value with { FirstName = "Eliška", ValidationErrors = new(shown) });
        _dispatcher.DispatchedActions.Clear();
        cut.Find("input[placeholder='např. Jan']").Input("Eliška");

        var refreshed = _dispatcher.DispatchedActions.OfType<SetApplicationWizardValidationErrorsAction>().Last().Errors;
        Assert.That(refreshed.ContainsKey("FirstName"), Is.False, "the corrected field has no error");
        Assert.That(refreshed["LastName"], Is.EqualTo("Příjmení je povinné"), "a field still empty keeps its error");
        Assert.That(_dispatcher.DispatchedActions.OfType<SetApplicationWizardStepAction>(), Is.Empty);
    }

    // Before any "Další" nothing turns red while typing.
    [Test]
    public void FieldChange_BeforeAnyNext_RaisesNoErrors()
    {
        _wizardState.SetState(CreateValidState(s => s with { FirstName = string.Empty, LastName = string.Empty }));
        var cut = Render();
        _dispatcher.DispatchedActions.Clear();

        cut.Find("input[placeholder='např. Jan']").Input("E");

        Assert.That(_dispatcher.DispatchedActions.OfType<SetApplicationWizardValidationErrorsAction>(), Is.Empty);
    }

    [Test]
    public void Step2_BackButton_DispatchesPreviousApplicationWizardStepAction()
    {
        _wizardState.SetState(CreateValidState(s => s with { CurrentStep = 1 }));
        var cut = Render();
        _dispatcher.DispatchedActions.Clear();

        var backButton = cut.FindAll("button").First(b => b.TextContent.Contains("Zpět"));
        backButton.Click();

        Assert.That(_dispatcher.DispatchedActions.OfType<SetApplicationWizardStepAction>().Any(a => a.Step == 0), Is.True);
    }

    [Test]
    public void NewApplication_UsesGuardianDefaultsButNotTheVerifiedContactAddress()
    {
        _apiClient.ParentProfile = new ParentProfileResponse
        {
            AccountEmail = "parent@example.cz", ContactEmail = "contact@example.test",
            Profile = new ParentProfileRequest { PrefillGuardian = true, FirstName = "Jana" },
        };
        Render();
        var defaults = _dispatcher.DispatchedActions.OfType<PrefillPrimaryGuardianAction>().Single();
        Assert.That(defaults.Profile.FirstName, Is.EqualTo("Jana"));
        Assert.That(_dispatcher.DispatchedActions.OfType<SetPrimaryGuardianEmailAction>().Single().Email, Is.EqualTo("parent@example.cz"));
    }

    [Test]
    public void PrefillsPrimaryGuardianEmail_FromCurrentUserProfile()
    {
        _wizardState.SetState(new ApplicationWizardState { CurrentStep = 0, PrimaryGuardianEmail = string.Empty });
        Render();

        var action = _dispatcher.DispatchedActions.OfType<SetPrimaryGuardianEmailAction>().FirstOrDefault();
        Assert.That(action, Is.Not.Null);
        Assert.That(action!.Email, Is.EqualTo("parent@example.cz"));
        // Email is now taken from AuthState (not /me API) when available
        Assert.That(_apiClient.MeCalled, Is.False);
    }

    [Test]
    public void CompletedStepClick_DispatchesSetApplicationWizardStepAction()
    {
        _wizardState.SetState(CreateValidState(s => s with { CurrentStep = 1 }));
        var cut = Render();
        _dispatcher.DispatchedActions.Clear();

        var completedStepButton = cut.Find("button[aria-label*='Dítě (dokončeno)']");
        completedStepButton.Click();

        var action = _dispatcher.DispatchedActions.OfType<SetApplicationWizardStepAction>().LastOrDefault();
        Assert.That(action, Is.Not.Null);
        Assert.That(action!.Step, Is.EqualTo(0));
    }

    [Test]
    public void PrefillsPrimaryGuardianEmail_FromAuthState_WhenAvailable()
    {
        _authState.SetState(new AuthState
        {
            IsAuthenticated = true,
            UserId = Guid.NewGuid(),
            Email = "authstate@example.cz",
            Role = "Parent",
            IsStoreInitialized = true
        });
        _wizardState.SetState(new ApplicationWizardState { CurrentStep = 0, PrimaryGuardianEmail = string.Empty });

        Render();

        var action = _dispatcher.DispatchedActions.OfType<SetPrimaryGuardianEmailAction>().FirstOrDefault();
        Assert.That(action, Is.Not.Null);
        Assert.That(action!.Email, Is.EqualTo("authstate@example.cz"));
        // Should NOT call the Me API when AuthState has the email
        Assert.That(_apiClient.MeCalled, Is.False);
    }

    [Test]
    public void PrefillsPrimaryGuardianEmail_FallsBackToApi_WhenAuthStateEmailMissing()
    {
        _authState.SetState(new AuthState
        {
            IsAuthenticated = true,
            UserId = Guid.NewGuid(),
            Email = null,
            Role = "Parent",
            IsStoreInitialized = true
        });
        _wizardState.SetState(new ApplicationWizardState { CurrentStep = 0, PrimaryGuardianEmail = string.Empty });

        Render();

        var action = _dispatcher.DispatchedActions.OfType<SetPrimaryGuardianEmailAction>().FirstOrDefault();
        Assert.That(action, Is.Not.Null);
        Assert.That(action!.Email, Is.EqualTo("parent@example.cz"));
        Assert.That(_apiClient.MeCalled, Is.True);
    }

    [Test]
    public void PrefillsPrimaryGuardianEmail_OverwritesExisting_FromAuthState()
    {
        _authState.SetState(new AuthState
        {
            IsAuthenticated = true,
            UserId = Guid.NewGuid(),
            Email = "authstate@example.cz",
            Role = "Parent",
            IsStoreInitialized = true
        });
        _wizardState.SetState(new ApplicationWizardState
        {
            CurrentStep = 0,
            PrimaryGuardianEmail = "old-value@example.cz"
        });

        Render();

        var action = _dispatcher.DispatchedActions.OfType<SetPrimaryGuardianEmailAction>().FirstOrDefault();
        Assert.That(action, Is.Not.Null);
        Assert.That(action!.Email, Is.EqualTo("authstate@example.cz"));
    }

    [Test]
    public void CallsRequiredDocumentsApiOnLoad()
    {
        Render();

        Assert.That(_apiClient.RequiredDocumentsCalled, Is.True);
        Assert.That(_apiClient.LastRequiredDocumentsCampId, Is.EqualTo(TestCampId));
    }

    // A4 split: a step's field change goes through the page, which re-renders, so what the page shows from the store
    // (the leave guard, the stepper, "Další") follows the change.
    [Test]
    public void StepFieldChange_ReRendersThePage()
    {
        var cut = Render();
        var renders = cut.RenderCount;

        cut.Find("input[placeholder='např. Jan']").Input("Petr");

        Assert.That(cut.RenderCount, Is.GreaterThan(renders));
    }

    [Test]
    public void DocumentsStep_SkippedInStepper_WhenNoRequiredDocuments()
    {
        _apiClient.RequiredDocumentsResult = new List<RequiredDocumentResponse>();
        _wizardState.SetState(CreateValidState());
        var cut = Render();

        // The stepper should have 5 steps (no Documents), not 6
        var stepperSteps = cut.FindAll("[data-step-index]");
        // Check that "Dokumenty" is not in the sidebar steps
        Assert.That(cut.Markup, Does.Not.Contain("Nahrání souborů"));
    }

    [Test]
    public void DocumentsStep_ShownInStepper_WhenRequiredDocumentsExist()
    {
        _wizardState.SetState(CreateValidState());
        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("Nahrání souborů"));
    }

    [Test]
    public void NextFromConsents_SkipsToReview_WhenNoDocuments()
    {
        _apiClient.RequiredDocumentsResult = new List<RequiredDocumentResponse>();
        _wizardState.SetState(CreateValidState(s => s with
        {
            CurrentStep = 3,
            DataProcessingConsent = true,
            CampTermsConsent = true
        }));
        var cut = Render();
        _dispatcher.DispatchedActions.Clear();

        cut.Find("button.bg-primary").Click();

        // Should skip step 4 (Documents) and go directly to the Review step
        Assert.That(_dispatcher.DispatchedActions.OfType<SetApplicationWizardStepAction>().Any(a => a.Step == ApplicationWizardSteps.Review), Is.True);
    }

    [Test]
    public void NextFromConsents_GoesToDocuments_WhenDocumentsExist()
    {
        _wizardState.SetState(CreateValidState(s => s with
        {
            CurrentStep = 3,
            DataProcessingConsent = true,
            CampTermsConsent = true
        }));
        var cut = Render();
        _dispatcher.DispatchedActions.Clear();

        cut.Find("button.bg-primary").Click();

        // Should go to step 4 (Documents)
        Assert.That(_dispatcher.DispatchedActions.OfType<SetApplicationWizardStepAction>().Any(a => a.Step == 4), Is.True);
    }

    [Test]
    public void BackFromReview_SkipsToConsents_WhenNoDocuments()
    {
        _apiClient.RequiredDocumentsResult = new List<RequiredDocumentResponse>();
        _wizardState.SetState(CreateValidState(s => s with { CurrentStep = ApplicationWizardSteps.Review }));
        var cut = Render();
        _dispatcher.DispatchedActions.Clear();

        var backButton = cut.FindAll("button").First(b => b.TextContent.Contains("Zpět"));
        backButton.Click();

        // Should skip step 4 (Documents) and go back to step 3 (Consents)
        Assert.That(_dispatcher.DispatchedActions.OfType<SetApplicationWizardStepAction>().Any(a => a.Step == 3), Is.True);
    }

    [Test]
    public void BackFromReview_GoesToDocuments_WhenDocumentsExist()
    {
        _wizardState.SetState(CreateValidState(s => s with { CurrentStep = ApplicationWizardSteps.Review }));
        var cut = Render();
        _dispatcher.DispatchedActions.Clear();

        var backButton = cut.FindAll("button").First(b => b.TextContent.Contains("Zpět"));
        backButton.Click();

        // Should go back to step 4 (Documents)
        Assert.That(_dispatcher.DispatchedActions.OfType<SetApplicationWizardStepAction>().Any(a => a.Step == 4), Is.True);
    }

    [Test]
    public void CallsCustomFieldsApiOnLoad()
    {
        Render();

        Assert.That(_apiClient.CustomFieldsCalled, Is.True);
        Assert.That(_apiClient.LastCustomFieldsCampId, Is.EqualTo(TestCampId));
    }

    // Regression: opened directly (/parent/camps/{id}/apply), the auth store finished initializing while the wizard was
    // still loading; that state change started a second load of the same context and both appended their results,
    // so every custom field (and required document) was rendered twice.
    [Test]
    public void AuthStateChangeDuringLoad_SameParent_RendersEachCustomFieldOnce()
    {
        _apiClient.ListsGate = new TaskCompletionSource();
        _wizardState.SetState(CreateValidState(s => s with { CurrentStep = 2 }));
        var cut = Render();

        _authState.SetState(_authState.Value with { IsStoreInitialized = true });
        _apiClient.ListsGate.SetResult();

        cut.WaitForAssertion(() =>
            Assert.That(cut.FindAll("[data-custom-field-id]").Count, Is.EqualTo(_apiClient.CustomFieldsResult.Count)));
        Assert.That(_apiClient.CustomFieldsCallCount, Is.EqualTo(1));
    }

    [Test]
    public void AuthStateChangeDuringLoad_SameParent_RendersEachRequiredDocumentOnce()
    {
        _apiClient.ListsGate = new TaskCompletionSource();
        _wizardState.SetState(CreateValidState(s => s with { CurrentStep = 4 }));
        var cut = Render();

        _authState.SetState(_authState.Value with { IsStoreInitialized = true });
        _apiClient.ListsGate.SetResult();

        cut.WaitForAssertion(() =>
            Assert.That(cut.FindAll("[data-required-document-id]").Count, Is.EqualTo(_apiClient.RequiredDocumentsResult.Count)));
        Assert.That(_apiClient.RequiredDocumentsCallCount, Is.EqualTo(1));
    }

    [Test]
    public void CustomFieldsStep_SkippedInStepper_WhenNoCustomFields()
    {
        _apiClient.CustomFieldsResult = new List<CustomFieldResponse>();
        _wizardState.SetState(CreateValidState());
        var cut = Render();

        // "Doplňující údaje" step subtitle should not appear in stepper
        Assert.That(cut.Markup, Does.Not.Contain("Informace od pořadatele"));
    }

    [Test]
    public void Step6_SubmitButton_OpensConfirmationDialog()
    {
        _wizardState.SetState(CreateReviewReadyState());
        var cut = Render();

        cut.Find("button.bg-primary").Click();

        Assert.That(cut.Markup, Does.Contain("Opravdu chcete odeslat přihlášku?"));
    }

    // The parent picks the custom-field file on the custom fields step (index 2) and clicks "Další" through
    // consents and documents to the review step; the step reducer is applied, the rest of the state is review-ready.
    private IRenderedComponent<ApplicationWizard> RenderReviewWithCustomFieldFile(
        IBrowserFile file, Func<ApplicationWizardState, ApplicationWizardState>? mutate = null)
    {
        var review = CreateReviewReadyState(mutate);
        _wizardState.SetState(review with { CurrentStep = 2 });
        _dispatcher.Reduce = action =>
        {
            if (action is SetApplicationWizardStepAction step)
            {
                _wizardState.SetStateWithoutNotify(_wizardState.Value with { CurrentStep = step.Step });
            }
        };
        var cut = Render();
        BrowserFiles.Select(cut, $"article[data-custom-field-id='{FileFieldId}']", file);

        for (var i = 0; i < 3; i++)
        {
            cut.Find("button.bg-primary").Click();
        }

        Assert.That(_wizardState.Value.CurrentStep, Is.EqualTo(ApplicationWizardSteps.Review), "the wizard reached the review step");
        Assert.That(cut.FindAll("[data-review-section]"), Is.Not.Empty);
        return cut;
    }

    [Test]
    public async Task Submit_LeavingWhileSavingChild_DoesNotSubmitWithoutBufferedFile()
    {
        _apiClient.ChildPutGate = new TaskCompletionSource();
        var cut = RenderReviewWithCustomFieldFile(new FakeBrowserFile("soubor.pdf", "application/pdf", 1024));
        cut.Find("button.bg-primary").Click();
        var pending = cut.FindAll("button").First(button => button.TextContent.Trim() == "Odeslat přihlášku").ClickAsync(new());
        cut.WaitForAssertion(() => Assert.That(_apiClient.ChildPutCalled, Is.True));
        await cut.InvokeAsync(() => cut.Instance.Dispose());
        await cut.InvokeAsync(() => _apiClient.ChildPutGate.SetResult());
        await pending;
        Assert.That(_apiClient.SubmitCalled, Is.False);
    }

    [Test]
    public async Task Submit_LeavingWhileUploadingFile_DoesNotSubmit()
    {
        _apiClient.CustomFieldUploadGate = new TaskCompletionSource();
        var cut = RenderReviewWithCustomFieldFile(new FakeBrowserFile("soubor.pdf", "application/pdf", 1024));
        cut.Find("button.bg-primary").Click();
        var pending = cut.FindAll("button").First(button => button.TextContent.Trim() == "Odeslat přihlášku").ClickAsync(new());
        cut.WaitForAssertion(() => Assert.That(_apiClient.CustomFieldFileUploadCalled, Is.True));
        await cut.InvokeAsync(() => cut.Instance.Dispose());
        await cut.InvokeAsync(() => _apiClient.CustomFieldUploadGate.SetResult());
        await pending;
        Assert.That(_apiClient.SubmitCalled, Is.False);
    }

    [Test]
    public void Step6_SubmitConfirmation_CallsFullApiFlow_AndRendersSuccessScreen()
    {
        var cut = RenderReviewWithCustomFieldFile(new FakeBrowserFile("bezinfekcnost.pdf", "application/pdf", 1024));

        cut.Find("button.bg-primary").Click();
        var confirmButton = cut.FindAll("button").First(button => button.TextContent.Trim() == "Odeslat přihlášku");
        confirmButton.Click();

        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[data-submit-success]").Count, Is.EqualTo(1)));

        Assert.That(_apiClient.CreateApplicationCalled, Is.True);
        Assert.That(_apiClient.ChildPutCalled, Is.True);
        Assert.That(_apiClient.GuardiansPutCalled, Is.True);
        Assert.That(_apiClient.ConsentsPutCalled, Is.True);
        Assert.That(_apiClient.CustomFieldFileUploadCalled, Is.True);
        Assert.That(_apiClient.CustomFieldsPutCalled, Is.True);
        Assert.That(_apiClient.SubmitCalled, Is.True);
        Assert.That(_apiClient.ApiCallSequence, Is.EqualTo(new[]
        {
            "ApplicationsPOSTAsync",
            "ChildPUTAsync",
            "GuardiansPUTAsync",
            "ConsentsPUTAsync",
            "FilePOSTAsync",
            "CustomFieldsPUTAsync",
            "SubmitAsync"
        }));
        // UX review 2026-11: the success heading is the confirmation; a toast only repeated it. The screen says what
        // happens next and keeps the application's number readable (e2e reads it from p.break-all).
        Assert.That(_notificationService.LastSuccessMessage, Is.Null);
        var success = cut.Find("[data-submit-success]");
        Assert.That(success.QuerySelector("[data-next-steps]")!.TextContent, Does.Contain("Potvrzení jsme poslali na e-mail"));
        Assert.That(success.QuerySelectorAll("p.break-all"), Has.Length.EqualTo(1));
        Assert.That(success.QuerySelector("p.break-all")!.TextContent.Trim(), Does.Match("^[0-9a-f-]{36}$"));
    }

    // D-128: the camp was full and the server stored the application as a waiting one; the screen must not promise a place.
    [Test]
    public void Step6_SubmitOfAWaitingApplication_SaysTheParentIsASubstitute_NotThatTheApplicationWillBeJudged()
    {
        _apiClient.SubmitResult.Status = ApplicationStatus.Waitlisted;
        var cut = RenderReviewWithCustomFieldFile(new FakeBrowserFile("bezinfekcnost.pdf", "application/pdf", 1024));

        cut.Find("button.bg-primary").Click();
        cut.FindAll("button").First(button => button.TextContent.Trim() == "Odeslat přihlášku").Click();

        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[data-submit-success]").Count, Is.EqualTo(1)));
        var success = cut.Find("[data-submit-success]");
        Assert.That(success.QuerySelector("h1")!.TextContent.Trim(), Is.EqualTo("Jste na čekací listině"));
        Assert.That(success.QuerySelector("[data-next-step-waitlist]")!.TextContent, Does.Contain("jste náhradník").And.Contain("Pořadí uvidíte v detailu"));
        Assert.That(success.QuerySelector("[data-next-steps]")!.TextContent, Does.Not.Contain("posoudí"));
    }

    [Test]
    public void Step6_Submit_UploadsCustomFieldFile_SelectedInEarlierStep_AfterInputFileWasRemoved()
    {
        var content = new byte[] { 0x25, 0x50, 0x44, 0x46, 0x2D, 0x31, 0x2E, 0x37 };
        var browserFile = new FakeBrowserFile("kartička-pojištěnce.pdf", "application/pdf", content.Length, content);
        var cut = RenderReviewWithCustomFieldFile(browserFile);

        // The parent moved on to Souhlasy -> Kontrola: the custom-field step (and its InputFile) left the DOM.
        Assert.That(cut.FindAll($"article[data-custom-field-id='{FileFieldId}']"), Is.Empty);
        browserFile.Detached = true;

        cut.Find("button.bg-primary").Click();
        cut.FindAll("button").First(button => button.TextContent.Trim() == "Odeslat přihlášku").Click();

        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[data-submit-success]").Count, Is.EqualTo(1)));
        Assert.That(_apiClient.LastCustomFieldFileBytes, Is.EqualTo(content));
        Assert.That(_apiClient.LastCustomFieldFileName, Is.EqualTo("kartička-pojištěnce.pdf"));
        Assert.That(_apiClient.SubmitCalled, Is.True);
    }

    // D-052: after applying to a free event the success screen does not promise an invoice.
    [Test]
    public void Step6_Submit_FreeEvent_SuccessSaysThereIsNothingToPay()
    {
        _apiClient.CampDetailResult = CreateCamp(c => c.Price = 0);
        _wizardState.SetState(CreateReviewReadyState());
        var cut = Render();

        cut.Find("button.bg-primary").Click();
        cut.FindAll("button").First(button => button.TextContent.Trim() == "Odeslat přihlášku").Click();

        cut.WaitForState(() => cut.FindAll("[data-submit-success]").Count == 1);
        var nextSteps = cut.Find("[data-next-steps]").TextContent;
        Assert.That(nextSteps, Does.Contain("Účast je zdarma, nic neplatíte."));
        Assert.That(nextSteps, Does.Not.Contain("fakturu"));
    }

    // GDPR: the submitted consents carry every agreement and the organizer's privacy policy version that was shown.
    [Test]
    public void Step6_Submit_SendsEveryConsentWithThePrivacyPolicyVersion()
    {
        _apiClient.CampDetailResult = CreateCamp(c => { c.TermsEnabled = true; c.TermsText = "Podmínky účasti na táboře."; });
        _wizardState.SetState(CreateReviewReadyState(s => s with
        {
            OrganizerPrivacyPolicyContent = "Zásady zpracování osobních údajů pořadatele.",
            OrganizerPrivacyPolicyVersion = 3,
            OrganizerPrivacyPolicyConsent = true,
            ParentNote = "  Alergie na ořechy.  "
        }));
        var cut = Render();

        cut.Find("button.bg-primary").Click();
        cut.FindAll("button").First(button => button.TextContent.Trim() == "Odeslat přihlášku").Click();

        cut.WaitForState(() => cut.FindAll("[data-submit-success]").Count == 1);
        var consents = _apiClient.LastConsentsRequest!;
        Assert.Multiple(() =>
        {
            Assert.That(consents.DataProcessingConsent, Is.True);
            Assert.That(consents.CampTermsConsent, Is.True);
            Assert.That(consents.OrganizerPrivacyPolicyConsent, Is.True);
            Assert.That(consents.OrganizerPrivacyPolicyVersion, Is.EqualTo(3));
            Assert.That(consents.DataProcessingVersion, Is.EqualTo(1), "the version of the organizer's text the parent saw");
            Assert.That(consents.PrivacyPolicyConsentTextVersion, Is.EqualTo(1));
            Assert.That(consents.ParentNote, Is.EqualTo("Alergie na ořechy."));
        });
    }

    // Camp terms are only agreed to when the camp shows them; a stale "true" in the state is not sent.
    [Test]
    public void Step6_Submit_WithoutCampTerms_SendsCampTermsConsentFalse()
    {
        _apiClient.CampDetailResult = CreateCamp(c => { c.TermsEnabled = false; });
        _wizardState.SetState(CreateReviewReadyState(s => s with { CampTermsConsent = true, ParentNote = "   " }));
        var cut = Render();

        cut.Find("button.bg-primary").Click();
        cut.FindAll("button").First(button => button.TextContent.Trim() == "Odeslat přihlášku").Click();

        cut.WaitForState(() => cut.FindAll("[data-submit-success]").Count == 1);
        Assert.That(_apiClient.LastConsentsRequest!.CampTermsConsent, Is.False);
        Assert.That(_apiClient.LastConsentsRequest.ParentNote, Is.Null);
    }

    [Test]
    public void Step6_SuccessScreen_ContainsLinkToMyApplications()
    {
        var cut = RenderReviewWithCustomFieldFile(new FakeBrowserFile("bezinfekcnost.pdf", "application/pdf", 1024));

        cut.Find("button.bg-primary").Click();
        var confirmButton = cut.FindAll("button").First(button => button.TextContent.Trim() == "Odeslat přihlášku");
        confirmButton.Click();

        cut.WaitForAssertion(() => Assert.That(cut.FindAll("[data-submit-success]").Count, Is.EqualTo(1)));

        var link = cut.Find("[data-my-applications-button]");
        Assert.That(link.GetAttribute("href"), Is.EqualTo("/parent/applications"));
        Assert.That(link.TextContent, Does.Contain("Přejít na moje přihlášky"));
    }

    [Test]
    public void Step6_Submit_ShowsCapacityError_WhenCampIsFull()
    {
        _apiClient.CreateApplicationException = new ApiException<ProblemDetails>(
            "Error", 400, "", null!,
            new ProblemDetails { Detail = "Kapacita tábora je naplněna." }, null!);
        _wizardState.SetState(CreateReviewReadyState(s => s with { DraftApplicationId = null }));
        var cut = Render();

        cut.Find("button.bg-primary").Click();
        cut.FindAll("button").First(button => button.TextContent.Trim() == "Odeslat přihlášku").Click();

        cut.WaitForAssertion(() => Assert.That(cut.Markup, Does.Contain("Kapacita tábora je naplněna.")));
        Assert.That(_notificationService.LastErrorMessage, Is.EqualTo("Kapacita tábora je naplněna."));
    }

    [Test]
    public void Step6_Submit_ShowsRegistrationClosedError_WhenRegistrationIsClosed()
    {
        _apiClient.CreateApplicationException = new ApiException<ProblemDetails>(
            "Error", 400, "", null!,
            new ProblemDetails { Detail = "Přihlašování na tento tábor není otevřeno." }, null!);
        _wizardState.SetState(CreateReviewReadyState(s => s with { DraftApplicationId = null }));
        var cut = Render();

        cut.Find("button.bg-primary").Click();
        cut.FindAll("button").First(button => button.TextContent.Trim() == "Odeslat přihlášku").Click();

        cut.WaitForAssertion(() => Assert.That(cut.Markup, Does.Contain("Přihlašování na tento tábor není otevřeno.")));
        Assert.That(_notificationService.LastErrorMessage, Is.EqualTo("Přihlašování na tento tábor není otevřeno."));
    }

    // B-233, D-092: the wizard words a refused submission in the type of the event ("toto soustředění", "tuto akci"),
    // whatever noun the server's message carries.
    [TestCase(EventType.Camp, "Kapacita akce je naplněna.", "Kapacita tábora je naplněna.")]
    [TestCase(EventType.Training, "Kapacita tábora je naplněna.", "Kapacita soustředění je naplněna.")]
    [TestCase(EventType.Other, "Kapacita tábora je naplněna.", "Kapacita akce je naplněna.")]
    [TestCase(EventType.Camp, "Přihlašování na tuto akci není otevřeno.", "Přihlašování na tento tábor není otevřeno.")]
    [TestCase(EventType.Training, "Přihlašování na tento tábor není otevřeno.", "Přihlašování na toto soustředění není otevřeno.")]
    [TestCase(EventType.Other, "Přihlašování na tento tábor není otevřeno.", "Přihlašování na tuto akci není otevřeno.")]
    public void Step6_Submit_RefusalNamesTheEventByItsType(EventType eventType, string serverMessage, string expected)
    {
        _apiClient.CampDetailResult = CreateCamp(c => c.EventType = eventType);
        _apiClient.CreateApplicationException = new ApiException<ProblemDetails>(
            "Error", 400, "", null!, new ProblemDetails { Detail = serverMessage }, null!);
        _wizardState.SetState(CreateReviewReadyState(s => s with { DraftApplicationId = null }));
        var cut = Render();

        cut.Find("button.bg-primary").Click();
        cut.FindAll("button").First(button => button.TextContent.Trim() == "Odeslat přihlášku").Click();

        cut.WaitForAssertion(() => Assert.That(_notificationService.LastErrorMessage, Is.EqualTo(expected)));
    }
}
