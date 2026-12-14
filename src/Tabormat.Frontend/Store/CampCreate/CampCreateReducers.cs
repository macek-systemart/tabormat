using Tabormat.Frontend.Store.CampForm;
using Fluxor;

namespace Tabormat.Frontend.Store.CampCreate;

public static class CampCreateReducers
{
    // Submit
    [ReducerMethod(typeof(SubmitCampAction))]
    public static CampFormState ReduceSubmitCampAction(CampFormState state) =>
        state with { IsSubmitting = true, ErrorMessage = null };

    // The create form is the one submitting: a camp form with a camp is an edit, one not submitting was reset (D-065).
    private static bool IsCreating(CampFormState state) => state.IsSubmitting && state.CampId is null;

    [ReducerMethod]
    public static CampFormState ReduceSubmitCampSuccessAction(CampFormState state, SubmitCampSuccessAction action) =>
        IsCreating(state) ? state with { IsSubmitting = false, ErrorMessage = null } : state;

    // Field errors open the step of the first one and show the messages there (one reducer: a step change on its own
    // would clear them).
    [ReducerMethod]
    public static CampFormState ReduceSubmitCampFailureAction(CampFormState state, SubmitCampFailureAction action) =>
        !IsCreating(state) ? state
        : action.FieldErrors is { } fieldErrors
            ? state with
            {
                IsSubmitting = false,
                ErrorMessage = action.ErrorMessage,
                CurrentStep = action.Step ?? state.CurrentStep,
                ValidationErrors = fieldErrors
            }
            : state with { IsSubmitting = false, ErrorMessage = action.ErrorMessage };
}
