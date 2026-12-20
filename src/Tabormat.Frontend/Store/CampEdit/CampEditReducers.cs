using Tabormat.Frontend.Store.CampForm;
using Fluxor;

namespace Tabormat.Frontend.Store.CampEdit;

public static class CampEditReducers
{
    // Load
    [ReducerMethod]
    public static CampFormState ReduceLoadCampEditAction(CampFormState state, LoadCampEditAction action) =>
        state with { IsLoading = true, LoadFailed = false, ErrorMessage = null, CampId = action.CampId };

    // The form state is shared with the create page: an answer that comes after the organizer left for that page (which
    // reset the form) or for another camp is ignored, so it cannot fill the form with a camp nobody waits for.
    [ReducerMethod]
    public static CampFormState ReduceLoadCampEditSuccessAction(CampFormState state, LoadCampEditSuccessAction action) =>
        !state.IsLoading || state.CampId != action.Camp.Id
            ? state
            : (state.WithCamp(action.Camp) with
            {
                IsLoading = false,
                LoadFailed = false,
                CampId = action.Camp.Id,
                PhotoUrl = action.Camp.PhotoUrl,
                Media = action.Camp.Media,
                ErrorMessage = null
            }).AsSaved();

    [ReducerMethod]
    public static CampFormState ReduceLoadCampEditFailureAction(CampFormState state, LoadCampEditFailureAction action) =>
        !state.IsLoading
            ? state
            : state with { IsLoading = false, LoadFailed = true, ErrorMessage = action.ErrorMessage };

    [ReducerMethod]
    public static CampFormState ReduceSetEditCampPhotoUrlAction(CampFormState state, SetEditCampPhotoUrlAction action) =>
        action.CampId.HasValue && state.CampId != action.CampId ? state : state with { PhotoUrl = action.PhotoUrl, Media = action.Media };

    // Update
    [ReducerMethod(typeof(UpdateCampAction))]
    public static CampFormState ReduceUpdateCampAction(CampFormState state) =>
        state with { IsSubmitting = true, ErrorMessage = null };

    // Nothing is left to lose by leaving the page (CampFormState.HasUnsavedChanges): the form is as the server holds the
    // camp, or the camp is gone.
    private static CampFormState AsSaved(this CampFormState state) => state with { Saved = state.Input() };

    // Only the edit of the same camp that is still saving takes the answer (D-065).
    private static bool IsSaving(CampFormState state, Guid campId) => state.IsSubmitting && state.CampId == campId;

    [ReducerMethod]
    public static CampFormState ReduceUpdateCampSuccessAction(CampFormState state, UpdateCampSuccessAction action) =>
        IsSaving(state, action.CampId) ? (state with { IsSubmitting = false, ErrorMessage = null }).AsSaved() : state;

    // Field errors open the step of the first one and show the messages there (one reducer: a step change on its own
    // would clear them).
    [ReducerMethod]
    public static CampFormState ReduceUpdateCampFailureAction(CampFormState state, UpdateCampFailureAction action) =>
        !IsSaving(state, action.CampId) ? state
        : action.FieldErrors is { } fieldErrors
            ? state with
            {
                IsSubmitting = false,
                ErrorMessage = action.ErrorMessage,
                CurrentStep = action.Step ?? state.CurrentStep,
                ValidationErrors = fieldErrors
            }
            : state with { IsSubmitting = false, ErrorMessage = action.ErrorMessage };

    // Delete
    [ReducerMethod(typeof(DeleteCampAction))]
    public static CampFormState ReduceDeleteCampAction(CampFormState state) =>
        state with { IsDeleting = true, ErrorMessage = null };

    // Only the edit of the same camp that is still deleting takes the answer (D-065).
    private static bool IsDeleting(CampFormState state, Guid campId) => state.IsDeleting && state.CampId == campId;

    [ReducerMethod]
    public static CampFormState ReduceDeleteCampSuccessAction(CampFormState state, DeleteCampSuccessAction action) =>
        IsDeleting(state, action.CampId) ? (state with { IsDeleting = false, ErrorMessage = null }).AsSaved() : state;

    [ReducerMethod]
    public static CampFormState ReduceDeleteCampFailureAction(CampFormState state, DeleteCampFailureAction action) =>
        IsDeleting(state, action.CampId) ? state with { IsDeleting = false, ErrorMessage = action.ErrorMessage } : state;
}
