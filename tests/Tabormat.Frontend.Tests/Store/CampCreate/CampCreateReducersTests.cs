using Tabormat.Frontend.Store.CampCreate;
using Tabormat.Frontend.Store.CampForm;
using CreateR = Tabormat.Frontend.Store.CampCreate.CampCreateReducers;

namespace Tabormat.Frontend.Tests.Store.CampCreate;

// The form reducers (steps, field setters, reset) are tested in Store/CampForm/CampFormReducersTests.
[TestFixture]
public class CampCreateReducersTests
{
    // ===== Submit =====

    [Test]
    public void Submit_StartsSubmitting_AndClearsTheError()
    {
        var result = CreateR.ReduceSubmitCampAction(new CampFormState { Name = "Bobři", ErrorMessage = "Chyba" });

        Assert.That(result, Is.EqualTo(new CampFormState { Name = "Bobři", IsSubmitting = true, ValidationErrors = result.ValidationErrors }));
    }

    [Test]
    public void SubmitFailure_EndsSubmitting_AndKeepsTheWizardWithTheMessage()
    {
        var submitting = new CampFormState { Name = "Bobři", IsSubmitting = true };

        var result = CreateR.ReduceSubmitCampFailureAction(submitting, new SubmitCampFailureAction("Nepodařilo se vytvořit tábor."));

        Assert.That(result, Is.EqualTo(submitting with { IsSubmitting = false, ErrorMessage = "Nepodařilo se vytvořit tábor." }));
    }

    [Test]
    public void SubmitSuccess_EndsSubmitting()
    {
        var submitting = new CampFormState { Name = "Bobři", IsSubmitting = true };

        var result = CreateR.ReduceSubmitCampSuccessAction(submitting, new SubmitCampSuccessAction(Guid.NewGuid()));

        Assert.That(result, Is.EqualTo(submitting with { IsSubmitting = false }));
    }

    // A server validation problem opens the step of the first failing field with the messages (one reducer, so a step
    // change cannot clear them).
    [Test]
    public void SubmitFailure_WithFieldErrors_OpensTheirStepWithTheMessages()
    {
        var submitting = new CampFormState { CurrentStep = CampFormStep.Pricing, IsSubmitting = true };
        var errors = new Dictionary<string, string> { ["WebsiteUrl"] = "URL webu musí být platná URL adresa" };

        var result = CreateR.ReduceSubmitCampFailureAction(submitting, new SubmitCampFailureAction("Zkontrolujte zvýrazněná pole.", errors, 0));

        Assert.That((result.CurrentStep, result.ValidationErrors, result.ErrorMessage, result.IsSubmitting),
            Is.EqualTo((0, errors, (string?)"Zkontrolujte zvýrazněná pole.", false)));
    }

    // D-065: the organizer left the create page during the create for an edit (reset + load of a camp) or opened the
    // create page again (reset): the late answer must not land in that form.
    private static IEnumerable<TestCaseData> OtherForms()
    {
        yield return new TestCaseData(new CampFormState { CampId = Guid.NewGuid(), Name = "Upravovaný tábor", IsSubmitting = true }).SetArgDisplayNames("an edit saving");
        yield return new TestCaseData(new CampFormState { CampId = Guid.NewGuid(), Name = "Upravovaný tábor", IsLoading = true }).SetArgDisplayNames("an edit loading");
        yield return new TestCaseData(new CampFormState { Name = "Nový tábor" }).SetArgDisplayNames("the create page opened again");
    }

    [TestCaseSource(nameof(OtherForms))]
    public void LateCreateResults_DoNotTouchAnotherForm(CampFormState other)
    {
        var fieldErrors = new Dictionary<string, string> { ["Name"] = "Chyba" };

        Assert.Multiple(() =>
        {
            Assert.That(CreateR.ReduceSubmitCampSuccessAction(other, new SubmitCampSuccessAction(Guid.NewGuid())), Is.SameAs(other));
            Assert.That(CreateR.ReduceSubmitCampFailureAction(other, new SubmitCampFailureAction("Nepodařilo se.", fieldErrors, 1)), Is.SameAs(other));
        });
    }
}
