using Fluxor;

namespace Tabormat.Frontend.Store.UI;

public enum ThemeMode
{
    Light,
    Dark,
    System
}

[FeatureState]
public record UIState
{
    public bool IsSidebarOpen { get; init; }
    public ThemeMode Theme { get; init; } = ThemeMode.System;

    /// <summary>The operating system's preference, resolved when the theme is loaded (used when <see cref="Theme"/> is System).</summary>
    public bool SystemPrefersDark { get; init; }

    /// <summary>The theme actually applied to the page: what the theme toggle shows and switches away from.</summary>
    public bool IsDarkApplied => Theme == ThemeMode.Dark || (Theme == ThemeMode.System && SystemPrefersDark);
    public bool IsGlobalLoading { get; init; }
    public string? GlobalLoadingMessage { get; init; }
}
