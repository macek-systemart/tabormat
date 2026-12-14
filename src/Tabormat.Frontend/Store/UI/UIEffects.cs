using Fluxor;
using Tabormat.Frontend.Services;

namespace Tabormat.Frontend.Store.UI;

public class UIEffects
{
    private const string ThemeStorageKey = "tm-theme";
    private readonly IBrowserStorage _localStorage;
    private readonly IThemeService _themeService;

    public UIEffects(IBrowserStorage localStorage, IThemeService themeService)
    {
        _localStorage = localStorage;
        _themeService = themeService;
    }

    [EffectMethod]
    public async Task HandleSetThemeAction(SetThemeAction action, IDispatcher dispatcher)
    {
        await _localStorage.SetAsync(ThemeStorageKey, action.Theme.ToString());
    }

    // Every layout (AppShell, public pages) needs the stored theme, not only MainLayout – otherwise the toggle
    // shows the wrong icon after a reload and its first click changes nothing.
    [EffectMethod(typeof(StoreInitializedAction))]
    public Task HandleStoreInitializedAction(IDispatcher dispatcher)
    {
        dispatcher.Dispatch(new LoadThemeFromStorageAction());
        return Task.CompletedTask;
    }

    [EffectMethod]
    public async Task HandleLoadThemeFromStorageAction(LoadThemeFromStorageAction action, IDispatcher dispatcher)
    {
        var stored = await _localStorage.GetAsync(ThemeStorageKey);

        // Only a theme name counts: Enum.TryParse would also accept any number ("7") as an undefined ThemeMode.
        var theme = Enum.GetValues<ThemeMode>()
            .Select(mode => (ThemeMode?)mode)
            .FirstOrDefault(mode => string.Equals(mode.ToString(), stored, StringComparison.OrdinalIgnoreCase))
            ?? ThemeMode.System;

        dispatcher.Dispatch(new ThemeLoadedFromStorageAction(theme, await SystemPrefersDarkAsync()));
    }

    // With the System theme the page is dark when the OS is (js/theme-boot.js applies it before the first paint); the toggle
    // must know that, or it shows the moon on a dark page and its first click changes nothing.
    private async Task<bool> SystemPrefersDarkAsync()
    {
        try
        {
            return await _themeService.GetSystemPrefersDarkAsync();
        }
        catch (Exception)
        {
            // JS interop unavailable (prerendering, tests without a browser): assume the light default.
            return false;
        }
    }
}
