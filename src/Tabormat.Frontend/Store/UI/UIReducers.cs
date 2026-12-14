using Fluxor;

namespace Tabormat.Frontend.Store.UI;

public static class UIReducers
{
    [ReducerMethod]
    public static UIState ReduceToggleSidebarAction(UIState state, ToggleSidebarAction action) =>
        state with { IsSidebarOpen = !state.IsSidebarOpen };

    [ReducerMethod]
    public static UIState ReduceSetSidebarOpenAction(UIState state, SetSidebarOpenAction action) =>
        state with { IsSidebarOpen = action.IsOpen };

    [ReducerMethod]
    public static UIState ReduceSetThemeAction(UIState state, SetThemeAction action) =>
        state with { Theme = action.Theme };

    [ReducerMethod]
    public static UIState ReduceThemeLoadedFromStorageAction(UIState state, ThemeLoadedFromStorageAction action) =>
        state with { Theme = action.Theme, SystemPrefersDark = action.SystemPrefersDark };

    [ReducerMethod]
    public static UIState ReduceSetGlobalLoadingAction(UIState state, SetGlobalLoadingAction action) =>
        state with { IsGlobalLoading = action.IsLoading, GlobalLoadingMessage = action.IsLoading ? action.Message : null };
}
