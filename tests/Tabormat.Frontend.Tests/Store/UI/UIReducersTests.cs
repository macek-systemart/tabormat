using Tabormat.Frontend.Store.UI;

namespace Tabormat.Frontend.Tests.Store.UI;

[TestFixture]
public class UIReducersTests
{
    private static readonly UIState Busy = new()
    {
        IsSidebarOpen = true, Theme = ThemeMode.Dark, IsGlobalLoading = true, GlobalLoadingMessage = "Ukládám…"
    };

    [TestCase(false, true)]
    [TestCase(true, false)]
    public void ToggleSidebar_FlipsOnlyTheSidebar(bool open, bool expected)
    {
        var result = UIReducers.ReduceToggleSidebarAction(Busy with { IsSidebarOpen = open }, new ToggleSidebarAction());

        Assert.That(result, Is.EqualTo(Busy with { IsSidebarOpen = expected }));
    }

    [TestCase(false, true)]
    [TestCase(true, true)]
    [TestCase(true, false)]
    public void SetSidebarOpen_SetsOnlyTheSidebar(bool open, bool requested)
    {
        var result = UIReducers.ReduceSetSidebarOpenAction(Busy with { IsSidebarOpen = open }, new SetSidebarOpenAction(requested));

        Assert.That(result, Is.EqualTo(Busy with { IsSidebarOpen = requested }));
    }

    [TestCase(ThemeMode.Light)]
    [TestCase(ThemeMode.Dark)]
    [TestCase(ThemeMode.System)]
    public void SetTheme_SetsOnlyTheTheme(ThemeMode theme)
    {
        var result = UIReducers.ReduceSetThemeAction(Busy, new SetThemeAction(theme));

        Assert.That(result, Is.EqualTo(Busy with { Theme = theme }));
    }

    [TestCase(ThemeMode.System, true, true)]
    [TestCase(ThemeMode.System, false, false)]
    [TestCase(ThemeMode.Light, true, false)]
    [TestCase(ThemeMode.Dark, false, true)]
    public void ThemeLoaded_StoresThemeAndSystemPreference_AndDerivesTheAppliedTheme(ThemeMode theme, bool systemPrefersDark, bool expectedDark)
    {
        var result = UIReducers.ReduceThemeLoadedFromStorageAction(Busy, new ThemeLoadedFromStorageAction(theme, systemPrefersDark));

        Assert.Multiple(() =>
        {
            Assert.That(result, Is.EqualTo(Busy with { Theme = theme, SystemPrefersDark = systemPrefersDark }));
            Assert.That(result.IsDarkApplied, Is.EqualTo(expectedDark));
        });
    }

    [TestCase(true, "Načítání…", "Načítání…")]
    [TestCase(true, null, null)]
    // Stopping the loading drops a message even when one is passed along.
    [TestCase(false, "Načítání…", null)]
    [TestCase(false, null, null)]
    public void SetGlobalLoading_KeepsTheMessageOnlyWhileLoading(bool loading, string? message, string? expectedMessage)
    {
        var result = UIReducers.ReduceSetGlobalLoadingAction(Busy, new SetGlobalLoadingAction(loading, message));

        Assert.That(result, Is.EqualTo(Busy with { IsGlobalLoading = loading, GlobalLoadingMessage = expectedMessage }));
    }
}
