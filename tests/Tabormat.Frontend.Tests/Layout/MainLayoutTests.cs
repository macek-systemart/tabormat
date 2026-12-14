using Bunit;
using Fluxor;
using Microsoft.Extensions.DependencyInjection;
using Tabormat.Frontend.Components.Feedback;
using Tabormat.Frontend.Layout;
using Tabormat.Frontend.Services;
using Tabormat.Frontend.Store.UI;
using Tabormat.Frontend.Tests.TestDoubles;

namespace Tabormat.Frontend.Tests.Layout;

[TestFixture]
public class MainLayoutTests
{
    private BunitContext _ctx = null!;
    private FakeState<UIState> _uiState = null!;
    private RecordingDispatcher _dispatcher = null!;
    private FakeThemeService _themeService = null!;

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _uiState = new FakeState<UIState>();
        _dispatcher = new RecordingDispatcher();
        _themeService = new FakeThemeService();
        _ctx.Services.AddSingleton<IState<UIState>>(_uiState);
        _ctx.Services.AddSingleton<IDispatcher>(_dispatcher);
        _ctx.Services.AddSingleton<IThemeService>(_themeService);
    }

    [TearDown]
    public void TearDown() => _ctx.Dispose();

    // ToastHost and OfflineBanner live once in App.razor (outside all layouts). A second copy here
    // would show every toast / offline banner twice on pages that use MainLayout.
    [Test]
    public void Render_HasNoSecondToastHostOrOfflineBanner()
    {
        var cut = _ctx.Render<MainLayout>();

        Assert.Multiple(() =>
        {
            Assert.That(cut.FindComponents<ToastHost>(), Is.Empty);
            Assert.That(cut.FindComponents<OfflineBanner>(), Is.Empty);
        });
    }

    // wwwroot/js/theme-boot.js applies the stored theme before the first paint; the layout only loads it into the store.
    [Test]
    public void FirstRender_LoadsTheStoredTheme_WithoutApplyingOne()
    {
        _uiState.Value = new UIState { Theme = ThemeMode.Dark };

        _ctx.Render<MainLayout>();

        Assert.Multiple(() =>
        {
            Assert.That(_dispatcher.Actions, Is.EqualTo(new object[] { new LoadThemeFromStorageAction() }));
            Assert.That(_themeService.Applied, Is.Empty);
        });
    }

    [TestCase(ThemeMode.Light, false, false)]
    [TestCase(ThemeMode.Light, true, false)]
    [TestCase(ThemeMode.Dark, false, true)]
    [TestCase(ThemeMode.System, false, false)]
    [TestCase(ThemeMode.System, true, true)]
    public void ThemeChange_AppliesTheResultingTheme(ThemeMode theme, bool systemPrefersDark, bool expectedDark)
    {
        _themeService.SystemPrefersDark = systemPrefersDark;
        _ctx.Render<MainLayout>();

        _uiState.SetState(new UIState { Theme = theme });

        Assert.That(_themeService.Applied, Is.EqualTo(new[] { expectedDark }));
    }

    // JS interop is missing while prerendering: the change is skipped instead of crashing the layout.
    [Test]
    public void ThemeChange_JsInteropUnavailable_AppliesNothing()
    {
        _themeService.JsUnavailable = true;
        _ctx.Render<MainLayout>();

        Assert.DoesNotThrow(() => _uiState.SetState(new UIState { Theme = ThemeMode.System }));
        Assert.That(_themeService.Applied, Is.Empty);
    }

    [Test]
    public async Task Dispose_UnsubscribesFromThemeChanges()
    {
        _ctx.Render<MainLayout>();

        await _ctx.DisposeComponentsAsync();
        _uiState.SetState(new UIState { Theme = ThemeMode.Dark });

        Assert.Multiple(() =>
        {
            Assert.That(_uiState.SubscriberCount, Is.EqualTo(0));
            Assert.That(_themeService.Applied, Is.Empty);
        });
    }
}
