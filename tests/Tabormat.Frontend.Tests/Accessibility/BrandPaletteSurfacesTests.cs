using System.Text.RegularExpressions;
using Tabormat.Shared.Branding;

namespace Tabormat.Frontend.Tests.Accessibility;

/// <summary>
/// <see cref="BrandPalette"/> derives the colours of a brand against the surfaces and the secondary text of <c>Styles/app.css</c> and its neutral palette is the
/// tokens of app.css: both are copies that must not drift from the stylesheet (a new surface colour would leave the derived text unchecked against it).
/// </summary>
[TestFixture]
public class BrandPaletteSurfacesTests
{
    private static readonly Lazy<(Dictionary<string, string> Light, Dictionary<string, string> Dark)> Themes = new(ParseThemes);

    [Test]
    public void TheSurfacesOfThePalette_AreThoseOfAppCss() =>
        Assert.Multiple(() =>
        {
            foreach (var (name, value) in BrandPalette.LightSurfaces)
            {
                Assert.That(value, Is.EqualTo(Themes.Value.Light[name]), $"light {name}");
            }

            foreach (var (name, value) in BrandPalette.DarkSurfaces)
            {
                Assert.That(value, Is.EqualTo(Themes.Value.Dark[name]), $"dark {name}");
            }

            Assert.That(BrandPalette.LightSurfaces.Keys, Is.EquivalentTo(Themes.Value.Light.Keys.Where(k => k.StartsWith("bg-", StringComparison.Ordinal))),
                "every surface of app.css is one the palette checks its colours against");
            Assert.That(Themes.Value.Light["text-secondary"], Is.EqualTo(BrandPalette.LightTextSecondary));
            Assert.That(Themes.Value.Dark["text-secondary"], Is.EqualTo(BrandPalette.DarkTextSecondary));
        });

    [Test]
    public void TheNeutralPalette_IsTheTokensOfAppCss() =>
        Assert.Multiple(() =>
        {
            foreach (var name in BrandPalette.TokenNames)
            {
                Assert.That(BrandPalette.Neutral.Light[name], Is.EqualTo(Themes.Value.Light[name]), $"light {name}");
                Assert.That(BrandPalette.Neutral.Dark[name], Is.EqualTo(Themes.Value.Dark[name]), $"dark {name}");
            }

            Assert.That(BrandPalette.Neutral.Light["primary"], Is.EqualTo(BrandPalette.DefaultColor.ToLowerInvariant()));
        });

    private static (Dictionary<string, string> Light, Dictionary<string, string> Dark) ParseThemes()
    {
        var css = FrontendSource.ReadStyles();
        var light = ParseBlock(css, @"@theme\s*\{(?<body>[^}]*)\}");
        var dark = new Dictionary<string, string>(light);
        foreach (var (name, value) in ParseBlock(css, @"(?m)^\.dark\s*\{(?<body>[^}]*)\}"))
        {
            dark[name] = value;
        }

        return (light, dark);
    }

    private static Dictionary<string, string> ParseBlock(string css, string blockPattern)
    {
        var block = Regex.Match(css, blockPattern);
        Assert.That(block.Success, Is.True, $"block {blockPattern} not found in Styles/app.css");
        return Regex.Matches(block.Groups["body"].Value, @"--color-(?<name>[a-z0-9-]+)\s*:\s*(?<value>[^;]+);")
            .ToDictionary(m => m.Groups["name"].Value, m => m.Groups["value"].Value.Trim());
    }
}
