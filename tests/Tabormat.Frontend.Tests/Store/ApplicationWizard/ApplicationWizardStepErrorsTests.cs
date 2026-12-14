using NUnit.Framework;
using Tabormat.Frontend.Store.ApplicationWizard;

namespace Tabormat.Frontend.Tests.Store.ApplicationWizard;

// Which errors the application wizard shows while the parent fixes a rejected step (UX review 2026-11; the page's
// FieldChange_* tests check the same through the rendered wizard).
[TestFixture]
public class ApplicationWizardStepErrorsTests
{
    private static Dictionary<string, string> Errors(params (string Key, string Message)[] errors)
        => errors.ToDictionary(e => e.Key, e => e.Message);

    [Test]
    public void BeforeAnyRejectedNext_NothingIsRefreshed()
    {
        var stepErrors = new ApplicationWizardStepErrors();
        var validated = false;

        var updated = stepErrors.Refresh(Errors(("BirthNumber", "Rodné číslo obsahuje neplatný den")), () =>
        {
            validated = true;
            return Errors(("FirstName", "Jméno je povinné"));
        });

        Assert.That(updated, Is.Null);
        Assert.That(validated, Is.False, "the step's rules do not run when there is nothing to refresh");
    }

    [Test]
    public void ACorrectedField_LosesItsError_AFieldStillWrong_GetsTheCurrentMessage()
    {
        var stepErrors = new ApplicationWizardStepErrors();
        var shown = stepErrors.Reject(Errors(("FirstName", "Jméno je povinné"), ("LastName", "Příjmení je povinné")));

        var updated = stepErrors.Refresh(shown, () => Errors(("LastName", "Příjmení musí mít alespoň 2 znaky")));

        Assert.That(updated, Is.EqualTo(Errors(("LastName", "Příjmení musí mít alespoň 2 znaky"))));
    }

    [Test]
    public void NothingNew_TurnsRed_AndOtherErrorsStay()
    {
        var stepErrors = new ApplicationWizardStepErrors();
        stepErrors.Reject(Errors(("FirstName", "Jméno je povinné")));
        // The inline birth number check added its own error after the rejected "Další".
        var shown = Errors(("FirstName", "Jméno je povinné"), ("BirthNumber", "Rodné číslo obsahuje neplatný den"));

        var updated = stepErrors.Refresh(shown, () => Errors(("LastName", "Příjmení je povinné")));

        Assert.That(updated, Is.EqualTo(Errors(("BirthNumber", "Rodné číslo obsahuje neplatný den"))));
    }

    [Test]
    public void WhenNothingChanges_ThereIsNothingToDispatch()
    {
        var stepErrors = new ApplicationWizardStepErrors();
        var shown = stepErrors.Reject(Errors(("FirstName", "Jméno je povinné")));

        Assert.That(stepErrors.Refresh(shown, () => Errors(("FirstName", "Jméno je povinné"))), Is.Null);
    }
}
