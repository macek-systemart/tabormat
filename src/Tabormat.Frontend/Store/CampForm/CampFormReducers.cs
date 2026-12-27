using Tabormat.Shared.DTOs;
using Tabormat.Shared.Enums;
using Fluxor;

namespace Tabormat.Frontend.Store.CampForm;

public static class CampFormReducers
{
    // Step navigation
    [ReducerMethod]
    public static CampFormState ReduceSetCampFormStepAction(CampFormState state, SetCampFormStepAction action) =>
        state with { CurrentStep = action.Step, ValidationErrors = new() };

    [ReducerMethod(typeof(CampFormNextStepAction))]
    public static CampFormState ReduceCampFormNextStepAction(CampFormState state) =>
        state with { CurrentStep = Math.Min(state.CurrentStep + 1, CampFormStep.Last), ValidationErrors = new() };

    [ReducerMethod(typeof(CampFormPreviousStepAction))]
    public static CampFormState ReduceCampFormPreviousStepAction(CampFormState state) =>
        state with { CurrentStep = Math.Max(state.CurrentStep - 1, 0), ValidationErrors = new() };

    // Step 1: Basic Info
    [ReducerMethod]
    public static CampFormState ReduceSetCampNameAction(CampFormState state, SetCampNameAction action) =>
        state with { Name = action.Name, ValidationErrors = state.ValidationErrors.Without("Name") };

    [ReducerMethod]
    public static CampFormState ReduceSetCampDescriptionAction(CampFormState state, SetCampDescriptionAction action) =>
        state with { Description = action.Description, ValidationErrors = state.ValidationErrors.Without("Description") };

    [ReducerMethod]
    public static CampFormState ReduceSetCampWebsiteUrlAction(CampFormState state, SetCampWebsiteUrlAction action) =>
        state with { WebsiteUrl = action.WebsiteUrl, ValidationErrors = state.ValidationErrors.Without("WebsiteUrl") };

    [ReducerMethod]
    public static CampFormState ReduceSetCampEventTypeAction(CampFormState state, SetCampEventTypeAction action) =>
        state with { EventType = action.EventType };

    // Step 2: Dates & Logistics
    [ReducerMethod]
    public static CampFormState ReduceSetCampStartDateAction(CampFormState state, SetCampStartDateAction action) =>
        state with { StartDate = action.StartDate, ValidationErrors = state.ValidationErrors.Without("StartDate", "EndDate") };

    [ReducerMethod]
    public static CampFormState ReduceSetCampEndDateAction(CampFormState state, SetCampEndDateAction action) =>
        state with { EndDate = action.EndDate, ValidationErrors = state.ValidationErrors.Without("EndDate") };

    [ReducerMethod]
    public static CampFormState ReduceSetCampLocationAction(CampFormState state, SetCampLocationAction action) =>
        state with { Location = action.Location, ValidationErrors = state.ValidationErrors.Without("Location") };

    // The two times are checked against each other: a change clears the errors of both.
    [ReducerMethod]
    public static CampFormState ReduceSetCampRegistrationOpenFromAction(CampFormState state, SetCampRegistrationOpenFromAction action) =>
        state with
        {
            RegistrationOpenFrom = action.RegistrationOpenFrom,
            ValidationErrors = state.ValidationErrors.Without("RegistrationOpenFrom", "RegistrationOpenTo")
        };

    [ReducerMethod]
    public static CampFormState ReduceSetCampRegistrationOpenToAction(CampFormState state, SetCampRegistrationOpenToAction action) =>
        state with
        {
            RegistrationOpenTo = action.RegistrationOpenTo,
            ValidationErrors = state.ValidationErrors.Without("RegistrationOpenTo", "RegistrationOpenFrom")
        };

    // Step 3: Audience & Capacity
    [ReducerMethod]
    public static CampFormState ReduceSetCampCapacityAction(CampFormState state, SetCampCapacityAction action) =>
        state with { Capacity = action.Capacity, ValidationErrors = state.ValidationErrors.Without("Capacity") };

    [ReducerMethod]
    public static CampFormState ReduceSetCampMinAgeAction(CampFormState state, SetCampMinAgeAction action) =>
        state with { MinAge = action.MinAge, ValidationErrors = state.ValidationErrors.Without("MinAge", "MaxAge") };

    [ReducerMethod]
    public static CampFormState ReduceSetCampMaxAgeAction(CampFormState state, SetCampMaxAgeAction action) =>
        state with { MaxAge = action.MaxAge, ValidationErrors = state.ValidationErrors.Without("MaxAge", "MinAge") };

    [ReducerMethod]
    public static CampFormState ReduceSetCampShowCapacityAction(CampFormState state, SetCampShowCapacityAction action) =>
        state with { ShowCapacity = action.ShowCapacity };

    [ReducerMethod]
    public static CampFormState ReduceSetCampAllowWaitlistAction(CampFormState state, SetCampAllowWaitlistAction action) =>
        state with { AllowWaitlist = action.AllowWaitlist, ValidationErrors = state.ValidationErrors.Without("WaitlistOfferDays") };

    [ReducerMethod]
    public static CampFormState ReduceSetCampWaitlistOfferDaysAction(CampFormState state, SetCampWaitlistOfferDaysAction action) =>
        state with { WaitlistOfferDays = action.WaitlistOfferDays, ValidationErrors = state.ValidationErrors.Without("WaitlistOfferDays") };

    // Step 4: Application
    [ReducerMethod]
    public static CampFormState ReduceSetCampConsentModeAction(CampFormState state, SetCampConsentModeAction action) =>
        action.Key switch
        {
            ConsentKeys.DataProcessing => state with { DataProcessingMode = action.Mode },
            ConsentKeys.PrivacyPolicy => state with { PrivacyPolicyMode = action.Mode },
            ConsentKeys.Terms => state with { TermsMode = action.Mode, ValidationErrors = state.ValidationErrors.Without("TermsText") },
            _ => state
        };

    [ReducerMethod]
    public static CampFormState ReduceSetCampTermsTextAction(CampFormState state, SetCampTermsTextAction action) =>
        state with { TermsText = action.TermsText, ValidationErrors = state.ValidationErrors.Without("TermsText") };

    [ReducerMethod]
    public static CampFormState ReduceSetCampCustomConsentsAction(CampFormState state, SetCampCustomConsentsAction action) =>
        state with { CustomConsents = action.Consents, ValidationErrors = state.ValidationErrors.Without("ConsentSettings") };

    [ReducerMethod]
    public static CampFormState ReduceSetCampConsentTextsAction(CampFormState state, SetCampConsentTextsAction action) =>
        state.CampId == action.CampId ? state with { ConsentTexts = action.Texts } : state;

    [ReducerMethod]
    public static CampFormState ReduceSetCampFieldModeAction(CampFormState state, SetCampFieldModeAction action) =>
        state with
        {
            FieldModes = new Dictionary<string, ApplicationFieldMode>(state.FieldModes) { [action.Key] = action.Mode }
        };

    [ReducerMethod]
    public static CampFormState ReduceAddCampCustomFieldAction(CampFormState state, AddCampCustomFieldAction action) =>
        state.WithCustomFields([.. state.CustomFields, action.Question]);

    [ReducerMethod]
    public static CampFormState ReduceChangeCampCustomFieldAction(CampFormState state, ChangeCampCustomFieldAction action) =>
        state.WithCustomFields(state.CustomFields.Select((question, index) => index == action.Index ? action.Question : question));

    [ReducerMethod]
    public static CampFormState ReduceRemoveCampCustomFieldAction(CampFormState state, RemoveCampCustomFieldAction action) =>
        state.WithCustomFields(state.CustomFields.Where((_, index) => index != action.Index));

    [ReducerMethod]
    public static CampFormState ReduceMoveCampCustomFieldAction(CampFormState state, MoveCampCustomFieldAction action)
    {
        if (action.Index < 0 || action.Index >= state.CustomFields.Count || action.To < 0 || action.To >= state.CustomFields.Count)
        {
            return state;
        }

        var questions = state.CustomFields.ToList();
        var question = questions[action.Index];
        questions.RemoveAt(action.Index);
        questions.Insert(action.To, question);
        return state.WithCustomFields(questions);
    }

    private static CampFormState WithCustomFields(this CampFormState state, IEnumerable<CreateCustomFieldRequest> questions) =>
        state with
        {
            CustomFields = questions.ToList(),
            ValidationErrors = state.ValidationErrors.Without(CampFormServerErrors.CustomFields)
        };

    // Step 5: Pricing
    [ReducerMethod]
    public static CampFormState ReduceSetCampPriceAction(CampFormState state, SetCampPriceAction action) =>
        state with { Price = action.Price, ValidationErrors = state.ValidationErrors.Without("Price") };

    [ReducerMethod]
    public static CampFormState ReduceSetCampCurrencyAction(CampFormState state, SetCampCurrencyAction action) =>
        state with { Currency = action.Currency };

    // Validation
    [ReducerMethod]
    public static CampFormState ReduceSetValidationErrorsAction(CampFormState state, SetValidationErrorsAction action) =>
        state with { ValidationErrors = action.Errors };

    [ReducerMethod(typeof(ClearValidationErrorsAction))]
    public static CampFormState ReduceClearValidationErrorsAction(CampFormState state) =>
        state with { ValidationErrors = new() };

    // Readiness (B-027): only the form it was asked for (create: no camp, edit: the same camp) takes the answer.
    [ReducerMethod]
    public static CampFormState ReduceLoadCampFormReadinessSuccessAction(CampFormState state, LoadCampFormReadinessSuccessAction action) =>
        state.CampId == action.CampId ? state with { Readiness = action.Readiness } : state;

    // Reset
    [ReducerMethod(typeof(ResetCampFormAction))]
    public static CampFormState ReduceResetCampFormAction(CampFormState state) =>
        new CampFormState();
}
