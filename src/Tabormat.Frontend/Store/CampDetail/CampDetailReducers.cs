using System.Text.Json;
using Tabormat.Shared.DTOs;
using Fluxor;

namespace Tabormat.Frontend.Store.CampDetail;

public static class CampDetailReducers
{
    [ReducerMethod]
    public static CampDetailState ReduceLoadCampDetailAction(CampDetailState state, LoadCampDetailAction action) =>
        state with { IsLoading = true, ErrorMessage = null };

    [ReducerMethod]
    public static CampDetailState ReduceLoadCampDetailSuccessAction(CampDetailState state, LoadCampDetailSuccessAction action) =>
        state with { IsLoading = false, Camp = action.Camp, ErrorMessage = null };

    [ReducerMethod]
    public static CampDetailState ReduceLoadCampDetailFailureAction(CampDetailState state, LoadCampDetailFailureAction action) =>
        state with { IsLoading = false, ErrorMessage = action.ErrorMessage };

    // Only the camp shown now takes the refreshed data: a late answer for a camp the page has left is dropped.
    [ReducerMethod]
    public static CampDetailState ReduceRefreshCampDetailSuccessAction(CampDetailState state, RefreshCampDetailSuccessAction action) =>
        state.Camp is not null && state.Camp.Id == action.Camp.Id ? state with { Camp = action.Camp } : state;

    [ReducerMethod]
    public static CampDetailState ReduceSetCampDetailTabAction(CampDetailState state, SetCampDetailTabAction action) =>
        state with { ActiveTab = action.Tab };

    [ReducerMethod(typeof(ToggleCampRegistrationAction))]
    public static CampDetailState ReduceToggleCampRegistrationAction(CampDetailState state) =>
        state with { IsTogglingRegistration = true };

    [ReducerMethod]
    public static CampDetailState ReduceToggleCampRegistrationSuccessAction(CampDetailState state, ToggleCampRegistrationSuccessAction action)
    {
        // The toggle of another camp (the page moved on before it completed) must not touch the camp shown now.
        if (state.Camp is null || action.CampId != state.Camp.Id) return state with { IsTogglingRegistration = false };

        // The reloaded camp carries the schedule the server may have cleared (passed RegistrationOpenTo on a manual
        // open, passed RegistrationOpenFrom on a close).
        if (action.ReloadedCamp is { } reloaded && reloaded.Id == state.Camp.Id)
            return state with { IsTogglingRegistration = false, Camp = reloaded };

        // Clone the whole DTO instead of copying properties by hand, so no field (EventType, GenderBreakdown,
        // terms, …) is lost now or when the DTO grows.
        var updatedCamp = JsonSerializer.Deserialize<CampDetailResponse>(JsonSerializer.Serialize(state.Camp))!;
        updatedCamp.IsRegistrationOpen = action.IsRegistrationOpen;
        return state with { IsTogglingRegistration = false, Camp = updatedCamp };
    }

    // The page-level ErrorMessage is reserved for a failed load: a failed toggle must not replace the whole page.
    // A refused opening brings the unmet conditions (B-027), which the header lists and announces; any other failure is a
    // toast from CampDetailEffects.
    [ReducerMethod]
    public static CampDetailState ReduceToggleCampRegistrationFailureAction(CampDetailState state, ToggleCampRegistrationFailureAction action) =>
        action.Readiness is { } readiness && state.Camp is not null && action.CampId == state.Camp.Id
            ? state with { IsTogglingRegistration = false, Readiness = readiness, ReadinessAnnounced = true }
            : state with { IsTogglingRegistration = false };

    // Only the camp shown now takes its readiness: an answer for a camp the page has left is dropped. A quiet reload is
    // not announced again.
    [ReducerMethod]
    public static CampDetailState ReduceLoadCampRegistrationReadinessSuccessAction(CampDetailState state, LoadCampRegistrationReadinessSuccessAction action) =>
        state.Camp is not null && state.Camp.Id == action.CampId
            ? state with { Readiness = action.Readiness, ReadinessAnnounced = false }
            : state;

    [ReducerMethod(typeof(ResetCampDetailAction))]
    public static CampDetailState ReduceResetCampDetailAction(CampDetailState state) =>
        new CampDetailState();
}
