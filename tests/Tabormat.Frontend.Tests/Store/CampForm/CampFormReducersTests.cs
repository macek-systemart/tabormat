using Tabormat.Frontend.Store.CampForm;
using Tabormat.Shared.Enums;
using Tabormat.Shared.DTOs;
using R = Tabormat.Frontend.Store.CampForm.CampFormReducers;

namespace Tabormat.Frontend.Tests.Store.CampForm;

/// <summary>The reducers of the camp form shared by the create and the edit page: steps, field setters, reset.</summary>
[TestFixture]
public class CampFormReducersTests
{
    // Regression: the capacity field showed 1 while the state held null, so "Další" reported a missing capacity
    // under a field that visibly had a value.
    [Test]
    public void NewState_HoldsTheCapacityTheFieldShows()
    {
        var state = R.ReduceResetCampFormAction(new CampFormState { Capacity = 3 });

        Assert.That(state.Capacity, Is.EqualTo(CampFormState.DefaultCapacity));
        Assert.That(state.Capacity, Is.GreaterThanOrEqualTo(1));
    }

    // Regression: an error stayed under a corrected field until the next "Další".
    [Test]
    public void EditingAField_ClearsOnlyItsOwnError()
    {
        var state = new CampFormState
        {
            ValidationErrors = new() { ["Name"] = "Název tábora je povinný", ["Description"] = "Popis je příliš dlouhý" }
        };

        var result = R.ReduceSetCampNameAction(state, new SetCampNameAction("Bobři"));

        Assert.That(result.ValidationErrors.Keys, Is.EqualTo(new[] { "Description" }));
        Assert.That(state.ValidationErrors, Has.Count.EqualTo(2), "the previous state is not mutated");
    }

    [Test]
    public void ChangingTheStartDate_ClearsTheEndDateOrderError()
    {
        var state = new CampFormState { ValidationErrors = new() { ["EndDate"] = "Datum ukončení nesmí být před datem zahájení" } };

        var result = R.ReduceSetCampStartDateAction(state, new SetCampStartDateAction(new DateOnly(2026, 7, 1)));

        Assert.That(result.ValidationErrors, Is.Empty);
    }

    [Test]
    public void ChangingTheMaxAge_ClearsTheAgeRangeError()
    {
        var state = new CampFormState { ValidationErrors = new() { ["MinAge"] = "Minimální věk nesmí být vyšší než maximální věk" } };

        var result = R.ReduceSetCampMaxAgeAction(state, new SetCampMaxAgeAction(15));

        Assert.That(result.ValidationErrors, Is.Empty);
    }

    // ===== Step navigation =====

    private static readonly Dictionary<string, string> AllErrors = new()
    {
        ["Name"] = "e", ["Description"] = "e", ["WebsiteUrl"] = "e", ["TermsText"] = "e", ["StartDate"] = "e", ["EndDate"] = "e",
        ["Location"] = "e", ["Capacity"] = "e", ["MinAge"] = "e", ["MaxAge"] = "e", ["WaitlistOfferDays"] = "e",
        ["CustomFields"] = "e", ["Price"] = "e"
    };

    [TestCase(0, 1)]
    [TestCase(2, 3)]
    [TestCase(CampFormStep.Application, CampFormStep.Pricing)]
    [TestCase(CampFormStep.Last, CampFormStep.Last)]
    public void NextStep_StopsAtTheLastStep_AndClearsErrors(int current, int expected)
    {
        var result = R.ReduceCampFormNextStepAction(new CampFormState { CurrentStep = current, ValidationErrors = AllErrors });

        Assert.Multiple(() =>
        {
            Assert.That(result.CurrentStep, Is.EqualTo(expected));
            Assert.That(result.ValidationErrors, Is.Empty);
        });
    }

    [TestCase(CampFormStep.Pricing, CampFormStep.Application)]
    [TestCase(1, 0)]
    [TestCase(0, 0)]
    public void PreviousStep_StopsAtTheFirstStep_AndClearsErrors(int current, int expected)
    {
        var result = R.ReduceCampFormPreviousStepAction(new CampFormState { CurrentStep = current, ValidationErrors = AllErrors });

        Assert.Multiple(() =>
        {
            Assert.That(result.CurrentStep, Is.EqualTo(expected));
            Assert.That(result.ValidationErrors, Is.Empty);
        });
    }

    [Test]
    public void SetStep_JumpsToTheStep_AndClearsErrors()
    {
        var result = R.ReduceSetCampFormStepAction(new CampFormState { ValidationErrors = AllErrors }, new SetCampFormStepAction(2));

        Assert.Multiple(() =>
        {
            Assert.That(result.CurrentStep, Is.EqualTo(2));
            Assert.That(result.ValidationErrors, Is.Empty);
        });
    }

    // ===== Field setters: the value, and exactly the errors the new value can fix =====

    private static IEnumerable<TestCaseData> Setters()
    {
        yield return Setter("name", s => R.ReduceSetCampNameAction(s, new("Bobři")), s => s with { Name = "Bobři" }, "Name");
        yield return Setter("description", s => R.ReduceSetCampDescriptionAction(s, new("Popis")), s => s with { Description = "Popis" }, "Description");
        yield return Setter("website", s => R.ReduceSetCampWebsiteUrlAction(s, new("https://bobri.cz")), s => s with { WebsiteUrl = "https://bobri.cz" }, "WebsiteUrl");
        yield return Setter("event type", s => R.ReduceSetCampEventTypeAction(s, new(EventType.Training)), s => s with { EventType = EventType.Training });
        yield return Setter("terms mode", s => R.ReduceSetCampConsentModeAction(s, new(ConsentKeys.Terms, ApplicationFieldMode.Optional)), s => s with { TermsMode = ApplicationFieldMode.Optional }, "TermsText");
        yield return Setter("terms text", s => R.ReduceSetCampTermsTextAction(s, new("Podmínky")), s => s with { TermsText = "Podmínky" }, "TermsText");
        yield return Setter("start date", s => R.ReduceSetCampStartDateAction(s, new(new DateOnly(2027, 7, 1))), s => s with { StartDate = new DateOnly(2027, 7, 1) }, "StartDate", "EndDate");
        yield return Setter("end date", s => R.ReduceSetCampEndDateAction(s, new(new DateOnly(2027, 7, 14))), s => s with { EndDate = new DateOnly(2027, 7, 14) }, "EndDate");
        yield return Setter("location", s => R.ReduceSetCampLocationAction(s, new("Sázava")), s => s with { Location = "Sázava" }, "Location");
        yield return Setter("capacity", s => R.ReduceSetCampCapacityAction(s, new(40)), s => s with { Capacity = 40 }, "Capacity");
        yield return Setter("min age", s => R.ReduceSetCampMinAgeAction(s, new(6)), s => s with { MinAge = 6 }, "MinAge", "MaxAge");
        yield return Setter("max age", s => R.ReduceSetCampMaxAgeAction(s, new(15)), s => s with { MaxAge = 15 }, "MinAge", "MaxAge");
        yield return Setter("show capacity", s => R.ReduceSetCampShowCapacityAction(s, new(true)), s => s with { ShowCapacity = true });
        yield return Setter("allow waitlist", s => R.ReduceSetCampAllowWaitlistAction(s, new(false)), s => s with { AllowWaitlist = false }, "WaitlistOfferDays");
        yield return Setter("waitlist offer days", s => R.ReduceSetCampWaitlistOfferDaysAction(s, new(7)), s => s with { WaitlistOfferDays = 7 }, "WaitlistOfferDays");
        yield return Setter("price", s => R.ReduceSetCampPriceAction(s, new(1490.50m)), s => s with { Price = 1490.50m }, "Price");
        yield return Setter("currency", s => R.ReduceSetCampCurrencyAction(s, new("EUR")), s => s with { Currency = "EUR" });
    }

    private static TestCaseData Setter(string name, Func<CampFormState, CampFormState> reduce,
        Func<CampFormState, CampFormState> expectedValue, params string[] clearedErrors) =>
        new TestCaseData(reduce, expectedValue, clearedErrors).SetArgDisplayNames(name);

    [TestCaseSource(nameof(Setters))]
    public void Setter_SetsTheValue_AndClearsOnlyItsErrors(Func<CampFormState, CampFormState> reduce,
        Func<CampFormState, CampFormState> expectedValue, string[] clearedErrors)
    {
        var state = new CampFormState { ValidationErrors = new Dictionary<string, string>(AllErrors) };

        var result = reduce(state);

        Assert.Multiple(() =>
        {
            Assert.That(result with { ValidationErrors = state.ValidationErrors }, Is.EqualTo(expectedValue(state)));
            Assert.That(result.ValidationErrors.Keys, Is.EquivalentTo(AllErrors.Keys.Except(clearedErrors)));
            Assert.That(state.ValidationErrors, Has.Count.EqualTo(AllErrors.Count), "the previous state is not mutated");
        });
    }
}
