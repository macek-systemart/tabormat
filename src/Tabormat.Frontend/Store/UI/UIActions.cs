namespace Tabormat.Frontend.Store.UI;

public record ToggleSidebarAction;

public record SetSidebarOpenAction(bool IsOpen);

public record SetThemeAction(ThemeMode Theme);

public record LoadThemeFromStorageAction;

public record ThemeLoadedFromStorageAction(ThemeMode Theme, bool SystemPrefersDark = false);

public record SetGlobalLoadingAction(bool IsLoading, string? Message = null);
