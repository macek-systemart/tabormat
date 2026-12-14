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

/// <summary>Step „Zákonní zástupci“ (WizardGuardiansStep), through the page.</summary>
[TestFixture]
public class WizardGuardiansStepTests : ApplicationWizardTestBase
{
    [Test]
    public void Step2_RendersPrimaryGuardianFields()
    {
        _wizardState.SetState(CreateValidState(s => s with { CurrentStep = 1 }));
        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("Zákonní zástupci"));
        Assert.That(cut.Markup, Does.Contain("Zástupce 1 (povinný)"));
        Assert.That(cut.Markup, Does.Contain("Vztah k dítěti"));
        Assert.That(cut.Markup, Does.Contain("Přidat druhého zákonného zástupce"));
    }

    [Test]
    public void Step2_RelationshipSelectContainsCzechOptions()
    {
        _wizardState.SetState(CreateValidState(s => s with { CurrentStep = 1 }));
        var cut = Render();

        var relationshipSelect = cut.Find("[data-primary-guardian] select");
        Assert.That(relationshipSelect.InnerHtml, Does.Contain("Matka"));
        Assert.That(relationshipSelect.InnerHtml, Does.Contain("Otec"));
        Assert.That(relationshipSelect.InnerHtml, Does.Contain("Zákonný zástupce"));
        Assert.That(relationshipSelect.InnerHtml, Does.Contain("Jiné"));
    }

    [Test]
    public void Step2_PrimaryFirstNameInput_DispatchesSetPrimaryGuardianFirstNameAction()
    {
        _wizardState.SetState(CreateValidState(s => s with { CurrentStep = 1 }));
        var cut = Render();
        _dispatcher.DispatchedActions.Clear();

        cut.Find("[data-primary-guardian] input[placeholder='např. Jana']").Input("Petra");

        var action = _dispatcher.DispatchedActions.OfType<SetPrimaryGuardianFirstNameAction>().LastOrDefault();
        Assert.That(action, Is.Not.Null);
        Assert.That(action!.FirstName, Is.EqualTo("Petra"));
    }

    [Test]
    public void Step2_PrimaryRelationshipSelect_DispatchesSetPrimaryGuardianRelationshipAction()
    {
        _wizardState.SetState(CreateValidState(s => s with { CurrentStep = 1 }));
        var cut = Render();
        _dispatcher.DispatchedActions.Clear();

        cut.Find("[data-primary-guardian] select").Change("Father");

        var action = _dispatcher.DispatchedActions.OfType<SetPrimaryGuardianRelationshipAction>().LastOrDefault();
        Assert.That(action, Is.Not.Null);
        Assert.That(action!.Relationship, Is.EqualTo(Relationship.Father));
    }

    [Test]
    public void Step2_PrimaryEmailInput_IsDisabledAndShowsPrefilledValue()
    {
        _wizardState.SetState(CreateValidState(s => s with { CurrentStep = 1 }));
        var cut = Render();

        var emailInput = cut.Find("[data-primary-guardian] input[type='email']");
        Assert.That(emailInput.HasAttribute("disabled"), Is.True,
            "Primary guardian email field should be disabled.");
        Assert.That(emailInput.GetAttribute("value"), Is.EqualTo("jana.novakova@example.cz"),
            "Primary guardian email field should show the pre-filled value.");
    }

    [Test]
    public void Step2_PrimaryPhoneInput_DispatchesSetPrimaryGuardianPhoneAction()
    {
        _wizardState.SetState(CreateValidState(s => s with { CurrentStep = 1 }));
        var cut = Render();
        _dispatcher.DispatchedActions.Clear();

        cut.Find("[data-primary-guardian] input[type='tel']").Input("+420 605 123 456");

        var action = _dispatcher.DispatchedActions.OfType<SetPrimaryGuardianPhoneAction>().LastOrDefault();
        Assert.That(action, Is.Not.Null);
        Assert.That(action!.Phone, Is.EqualTo("+420 605 123 456"));
    }

    [Test]
    public void Step2_SecondaryGuardianToggle_DispatchesSetHasSecondaryGuardianAction()
    {
        _wizardState.SetState(CreateValidState(s => s with { CurrentStep = 1, HasSecondaryGuardian = false }));
        var cut = Render();
        _dispatcher.DispatchedActions.Clear();

        cut.Find("input[type='checkbox']").Change(true);

        var action = _dispatcher.DispatchedActions.OfType<SetHasSecondaryGuardianAction>().LastOrDefault();
        Assert.That(action, Is.Not.Null);
        Assert.That(action!.HasSecondaryGuardian, Is.True);
    }

    [Test]
    public void Step2_ShowsSecondaryGuardianFields_WhenEnabled()
    {
        _wizardState.SetState(CreateValidState(s => s with
        {
            CurrentStep = 1,
            HasSecondaryGuardian = true
        }));

        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("Zástupce 2 (volitelný)"));
        Assert.That(cut.FindAll("[data-secondary-guardian]").Count, Is.EqualTo(1));
    }

    [Test]
    public void Step2_SecondaryEmailInput_DispatchesSetSecondaryGuardianEmailAction()
    {
        _wizardState.SetState(CreateValidState(s => s with
        {
            CurrentStep = 1,
            HasSecondaryGuardian = true
        }));
        var cut = Render();
        _dispatcher.DispatchedActions.Clear();

        cut.Find("[data-secondary-guardian] input[placeholder='např. rodic2@example.cz']").Input("druhy@example.cz");

        var action = _dispatcher.DispatchedActions.OfType<SetSecondaryGuardianEmailAction>().LastOrDefault();
        Assert.That(action, Is.Not.Null);
        Assert.That(action!.Email, Is.EqualTo("druhy@example.cz"));
    }

    [Test]
    public void Step2_NextButton_ShowsValidationErrors_WhenPrimaryGuardianFieldsMissing()
    {
        _wizardState.SetState(new ApplicationWizardState { CurrentStep = 1 });
        var cut = Render();
        _dispatcher.DispatchedActions.Clear();

        cut.Find("button.bg-primary").Click();

        var action = _dispatcher.DispatchedActions.OfType<SetApplicationWizardValidationErrorsAction>().FirstOrDefault();
        Assert.That(action, Is.Not.Null);
        Assert.That(action!.Errors.ContainsKey("PrimaryGuardianFirstName"), Is.True);
        Assert.That(action.Errors.ContainsKey("PrimaryGuardianLastName"), Is.True);
        Assert.That(action.Errors.ContainsKey("PrimaryGuardianRelationship"), Is.True);
        Assert.That(action.Errors.ContainsKey("PrimaryGuardianEmail"), Is.True);
        Assert.That(action.Errors.ContainsKey("PrimaryGuardianPhone"), Is.True);
    }

    [Test]
    public void Step2_NextButton_DispatchesNextStep_WhenStep2IsValid()
    {
        _wizardState.SetState(CreateValidState(s => s with { CurrentStep = 1, HasSecondaryGuardian = false }));
        var cut = Render();
        _dispatcher.DispatchedActions.Clear();

        cut.Find("button.bg-primary").Click();

        Assert.That(_dispatcher.DispatchedActions, Has.Some.TypeOf<ClearApplicationWizardValidationErrorsAction>());
        Assert.That(_dispatcher.DispatchedActions.OfType<SetApplicationWizardStepAction>().Any(a => a.Step == 2), Is.True);
        Assert.That(_dispatcher.DispatchedActions.OfType<SetApplicationWizardValidationErrorsAction>().Any(), Is.False);
    }

    [Test]
    public void Step2_NextButton_DispatchesNextStep_WhenSecondaryGuardianIsValid()
    {
        _wizardState.SetState(CreateValidState(s => s with
        {
            CurrentStep = 1,
            HasSecondaryGuardian = true,
            SecondaryGuardianFirstName = "Petr",
            SecondaryGuardianLastName = "Novák",
            SecondaryGuardianRelationship = Relationship.Father,
            SecondaryGuardianEmail = "petr.novak@example.cz",
            SecondaryGuardianPhone = "+420 608 222 333",
            SecondaryGuardianAddress = "Nádražní 25"
        }));
        var cut = Render();
        _dispatcher.DispatchedActions.Clear();

        cut.Find("button.bg-primary").Click();

        Assert.That(_dispatcher.DispatchedActions.OfType<SetApplicationWizardStepAction>().Any(a => a.Step == 2), Is.True);
        Assert.That(_dispatcher.DispatchedActions.OfType<SetApplicationWizardValidationErrorsAction>().Any(), Is.False);
    }

    [Test]
    public void Step2_PrimaryGuardianEmailField_IsDisabled()
    {
        _wizardState.SetState(CreateValidState(s => s with { CurrentStep = 1 }));
        var cut = Render();

        var emailInput = cut.Find("[data-primary-guardian] input[type='email']");
        Assert.That(emailInput.HasAttribute("disabled"), Is.True,
            "Primary guardian email field should be disabled (readonly from user account).");
    }

    [Test]
    public void Step2_PrimaryGuardianEmailField_ShowsHelperText()
    {
        _wizardState.SetState(CreateValidState(s => s with { CurrentStep = 1 }));
        var cut = Render();

        Assert.That(cut.Markup, Does.Contain("E-mail je převzatý z vašeho účtu a nelze ho změnit."));
    }
}
