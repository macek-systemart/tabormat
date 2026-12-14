using Tabormat.Frontend.Store.UI;
using Tabormat.Frontend.Tests.TestDoubles;

namespace Tabormat.Frontend.Tests.Store.UI;

[TestFixture]
public class UIEffectsTests
{
    private FakeBrowserStorage _localStorage = null!;
    private RecordingDispatcher _dispatcher = null!;
    private FakeThemeService _themeService = null!;
    private UIEffects _sut = null!;

    [SetUp]
    public void SetUp()
    {
        _localStorage = new FakeBrowserStorage();
        _dispatcher = new RecordingDispatcher();
        _themeService = new FakeThemeService();
        _sut = new UIEffects(_localStorage, _themeService);
    }

    // Every layout (AppShell, public pages) needs the stored theme, not only MainLayout.
    [Test]
    public async Task StoreInitialized_LoadsThemeFromStorage()
    {
        await _sut.HandleStoreInitializedAction(_dispatcher);

        Assert.That(_dispatcher.Actions, Is.EqualTo(new object[] { new LoadThemeFromStorageAction() }));
    }

    [TestCase(ThemeMode.Light, "Light")]
    [TestCase(ThemeMode.Dark, "Dark")]
    [TestCase(ThemeMode.System, "System")]
    public async Task SetTheme_PersistsTheThemeName_WithoutDispatching(ThemeMode theme, string expected)
    {
        _localStorage.Seed("tm-theme", "Dark");

        await _sut.HandleSetThemeAction(new SetThemeAction(theme), _dispatcher);

        var stored = await _localStorage.GetAsync("tm-theme");
        Assert.Multiple(() =>
        {
            Assert.That(stored, Is.EqualTo(expected));
            Assert.That(_dispatcher.Actions, Is.Empty);
        });
    }

    [TestCase("Light", ThemeMode.Light)]
    [TestCase("Dark", ThemeMode.Dark)]
    [TestCase("System", ThemeMode.System)]
    [TestCase("light", ThemeMode.Light)]
    [TestCase("DARK", ThemeMode.Dark)]
    [TestCase(null, ThemeMode.System)]
    [TestCase("", ThemeMode.System)]
    [TestCase("InvalidTheme", ThemeMode.System)]
    // Regression: Enum.TryParse accepts any number, so a stored "7" became an undefined ThemeMode.
    [TestCase("7", ThemeMode.System)]
    [TestCase("1", ThemeMode.System)]
    public async Task LoadTheme_DispatchesTheStoredTheme_OrSystemForAnythingElse(string? stored, ThemeMode expected)
    {
        _localStorage.Seed("tm-theme", stored);

        await _sut.HandleLoadThemeFromStorageAction(new LoadThemeFromStorageAction(), _dispatcher);

        Assert.That(_dispatcher.Actions, Is.EqualTo(new object[] { new ThemeLoadedFromStorageAction(expected, false) }));
    }

    // With the System theme the page is dark when the OS is; the toggle must know that.
    [TestCase(true)]
    [TestCase(false)]
    public async Task LoadTheme_ReportsTheSystemPreference(bool systemPrefersDark)
    {
        _themeService.SystemPrefersDark = systemPrefersDark;

        await _sut.HandleLoadThemeFromStorageAction(new LoadThemeFromStorageAction(), _dispatcher);

        Assert.That(_dispatcher.Actions, Is.EqualTo(new object[] { new ThemeLoadedFromStorageAction(ThemeMode.System, systemPrefersDark) }));
    }

    [Test]
    public async Task LoadTheme_JsInteropUnavailable_AssumesLightSystem()
    {
        _localStorage.Seed("tm-theme", "Dark");
        _themeService.JsUnavailable = true;

        await _sut.HandleLoadThemeFromStorageAction(new LoadThemeFromStorageAction(), _dispatcher);

        Assert.That(_dispatcher.Actions, Is.EqualTo(new object[] { new ThemeLoadedFromStorageAction(ThemeMode.Dark, false) }));
    }
}
