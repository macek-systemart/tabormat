using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using Tabormat.Frontend.Services;

namespace Tabormat.Frontend.Tests.DarkMode;

/// <summary>
/// The pieces of dark mode outside the components: the JS calls of <see cref="ThemeService"/> and the stylesheet's
/// color-scheme. (Applying the theme on state changes is in Layout/MainLayoutTests, the toggle in Components/Layout/HeaderTests.)
/// </summary>
[TestFixture]
public class DarkModeFinalizationTests
{
    private BunitContext _ctx = null!;
    private ThemeService _sut = null!;

    [SetUp]
    public void SetUp()
    {
        _ctx = new BunitContext();
        _sut = new ThemeService(_ctx.Services.GetRequiredService<IJSRuntime>());
    }

    [TearDown]
    public void TearDown() => _ctx.Dispose();

    [TestCase(true)]
    [TestCase(false)]
    public async Task ApplyThemeAsync_CallsTabormatApplyTheme(bool isDark)
    {
        _ctx.JSInterop.SetupVoid("Tabormat.applyTheme", isDark).SetVoidResult();

        await _sut.ApplyThemeAsync(isDark);

        var invocation = _ctx.JSInterop.VerifyInvoke("Tabormat.applyTheme", calledTimes: 1).Single();
        Assert.That(invocation.Arguments, Is.EqualTo(new object?[] { isDark }));
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task GetSystemPrefersDarkAsync_ReturnsTheBrowserAnswer(bool prefersDark)
    {
        _ctx.JSInterop.Setup<bool>("Tabormat.getSystemPrefersDark").SetResult(prefersDark);

        Assert.That(await _sut.GetSystemPrefersDarkAsync(), Is.EqualTo(prefersDark));
    }

    // Regression: .dark did not set color-scheme, so native date pickers, select popups and scrollbars stayed light
    // (the calendar icon was invisible on the dark input). Native controls follow only this CSS property, which no
    // rendered component exposes, so the stylesheet itself is checked.
    [Test]
    public void Styles_DarkTheme_SetsDarkColorScheme_AndLightIsTheDefault()
    {
        var css = Tabormat.Frontend.Tests.Accessibility.FrontendSource.ReadStyles();

        var darkBlock = System.Text.RegularExpressions.Regex.Match(css, @"(?m)^\.dark \{(?<body>[^}]*)\}").Groups["body"].Value;
        Assert.Multiple(() =>
        {
            Assert.That(darkBlock, Does.Contain("color-scheme: dark;"));
            Assert.That(css, Does.Match(@"html \{\s*color-scheme: light;"));
        });
    }
}
