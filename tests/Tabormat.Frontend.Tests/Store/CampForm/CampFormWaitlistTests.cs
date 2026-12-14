using Tabormat.Frontend.ApiClient;
using Tabormat.Frontend.Store.CampForm;
using Tabormat.Frontend.Tests.TestDoubles;
using Tabormat.Shared;
using Tabormat.Shared.DTOs;

namespace Tabormat.Frontend.Tests.Store.CampForm;

/// <summary>D-128, D-129: "Čekací listina" and "Platnost nabídky místa" in the camp form: the defaults, the rule, the requests and the server's field error.</summary>
[TestFixture]
public class CampFormWaitlistTests
{
    private static readonly DateTime Now = new(2027, 3, 1, 10, 0, 0, DateTimeKind.Utc);

    private static Dictionary<string, string> ValidateAudienceStep(CampFormState form) =>
        CampFormValidation.ValidateStep(form, 2, startMustBeAfter: null, nowUtc: Now);

    [Test]
    public void ANewForm_KeepsAWaitlist_ForTheDefaultNumberOfDays()
    {
        var form = new CampFormState();

        Assert.That((form.AllowWaitlist, form.WaitlistOfferDays), Is.EqualTo((true, WaitlistRules.DefaultOfferDays)));
    }

    [TestCase(1)]
    [TestCase(3)]
    [TestCase(14)]
    public void OfferDaysInTheRange_AreValid(int days) =>
        Assert.That(ValidateAudienceStep(new CampFormState { WaitlistOfferDays = days }), Is.Empty);

    [TestCase(0)]
    [TestCase(15)]
    [TestCase(-1)]
    public void OfferDaysOutOfTheRange_AreRefused_OnTheAudienceStep(int days)
    {
        var errors = ValidateAudienceStep(new CampFormState { WaitlistOfferDays = days });

        Assert.That(errors, Is.EqualTo(new Dictionary<string, string> { ["WaitlistOfferDays"] = "Platnost nabídky místa musí být 1 až 14 dní" }));
    }

    // Without a waitlist the number means nothing, so it cannot block the form.
    [Test]
    public void WithoutAWaitlist_TheOfferDaysAreNotChecked() =>
        Assert.That(ValidateAudienceStep(new CampFormState { AllowWaitlist = false, WaitlistOfferDays = 0 }), Is.Empty);

    [Test]
    public void ALoadedCamp_BringsItsWaitlistSettings()
    {
        var form = new CampFormState().WithCamp(new CampDetailResponse
        {
            Id = Guid.NewGuid(), Name = "Tábor", StartDate = new DateTime(2027, 7, 1), EndDate = new DateTime(2027, 7, 10),
            AllowWaitlist = false, WaitlistOfferDays = 9
        });

        Assert.That((form.AllowWaitlist, form.WaitlistOfferDays), Is.EqualTo((false, 9)));
    }

    [Test]
    public void BothRequests_SendTheWaitlistSettings()
    {
        var form = new CampFormState { AllowWaitlist = false, WaitlistOfferDays = 5 };

        var create = form.ToCreateRequest();
        var update = form.ToUpdateRequest();

        Assert.Multiple(() =>
        {
            Assert.That((create.AllowWaitlist, create.WaitlistOfferDays), Is.EqualTo((false, 5)));
            Assert.That((update.AllowWaitlist, update.WaitlistOfferDays), Is.EqualTo(((bool?)false, (int?)5)));
        });
    }

    // A server refusal of the number takes the parent to the step where the field is.
    [Test]
    public void AServerErrorOfTheOfferDays_PointsToTheAudienceStep()
    {
        var problem = ApiErrorResponses.ValidationProblem(("WaitlistOfferDays", "Platnost nabídky místa musí být 1 až 14 dní")).Result;

        var mapped = CampFormServerErrors.From(problem);

        Assert.That(mapped!.Value.Step, Is.EqualTo(2));
        Assert.That(mapped.Value.Errors.Keys, Is.EqualTo(new[] { "WaitlistOfferDays" }));
    }
}
