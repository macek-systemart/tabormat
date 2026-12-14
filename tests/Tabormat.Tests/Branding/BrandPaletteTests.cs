using System.Globalization;
using System.Text.RegularExpressions;
using Tabormat.Shared;
using Tabormat.Shared.Branding;

namespace Tabormat.Tests.Branding;

/// <summary>
/// Any brand colour of an organization keeps the contrast pairs of the design system (<c>DesignTokenContrastTests</c>, WCAG 2.1 AA 1.4.3) in both themes:
/// the derived tokens are measured here with an arithmetic of their own, on the surfaces of <c>Styles/app.css</c> (<c>BrandPaletteSurfacesTests</c> holds the
/// constants equal to it) and on the tints of the colour composited over them.
/// </summary>
[TestFixture]
public class BrandPaletteTests
{
    private const double NormalTextMinimum = 4.5;

    private static readonly string[] TintedSurfaces = ["bg-page", "bg-card", "bg-sidebar"];

    /// <summary>Every colour whose channels are multiples of 0x11: 16 × 16 × 16 = 4 096 colours over the whole cube, greys and the extremes included.</summary>
    private static IEnumerable<string> ColourCube()
    {
        for (var r = 0; r <= 0xff; r += 0x11)
        {
            for (var g = 0; g <= 0xff; g += 0x11)
            {
                for (var b = 0; b <= 0xff; b += 0x11)
                {
                    yield return $"#{r:X2}{g:X2}{b:X2}";
                }
            }
        }
    }

    [Test]
    public void EveryColourOfTheCube_KeepsEveryContrastPair_InBothThemes()
    {
        var failures = new List<string>();
        var colours = 0;
        foreach (var colour in ColourCube().Append(BrandPalette.DefaultColor).Append("#1D4ED8").Append("#FDE047").Append("#111827"))
        {
            colours++;
            var palette = BrandPalette.From(colour);
            if (palette.Light["primary"] != colour.ToLowerInvariant())
            {
                failures.Add($"{colour} light: the button is {palette.Light["primary"]}, not the brand colour");
            }

            failures.AddRange(Failures(colour, "light", palette.Light, BrandPalette.LightSurfaces, BrandPalette.LightTextSecondary));
            failures.AddRange(Failures(colour, "dark", palette.Dark, BrandPalette.DarkSurfaces, BrandPalette.DarkTextSecondary));
        }

        Assert.That(colours, Is.EqualTo(4100));
        Assert.That(failures, Is.Empty, $"{failures.Count} pairs below {NormalTextMinimum}:1, e.g. {string.Join("; ", failures.Take(10))}");
    }

    [Test]
    public void TheNeutralPalette_KeepsEveryContrastPair() =>
        Assert.Multiple(() =>
        {
            Assert.That(Failures("neutral", "light", BrandPalette.Neutral.Light, BrandPalette.LightSurfaces, BrandPalette.LightTextSecondary), Is.Empty);
            Assert.That(Failures("neutral", "dark", BrandPalette.Neutral.Dark, BrandPalette.DarkSurfaces, BrandPalette.DarkTextSecondary), Is.Empty);
        });

    /// <summary>The pairs of <c>DesignTokenContrastTests</c> in which a token of the brand takes part, as the text or as the tint under it.</summary>
    private static IEnumerable<string> Failures(
        string colour, string theme, IReadOnlyDictionary<string, string> tokens, IReadOnlyDictionary<string, string> surfaces, string textSecondary)
    {
        var pairs = new List<(string Text, string TextValue, string Background, Rgba BackgroundValue)>
        {
            ("on-primary", tokens["on-primary"], "primary", Rgba.Parse(tokens["primary"])),
        };
        foreach (var (surface, value) in surfaces)
        {
            pairs.Add(("primary-strong", tokens["primary-strong"], surface, Rgba.Parse(value)));
            pairs.Add(("link", tokens["link"], surface, Rgba.Parse(value)));
            foreach (var tint in new[] { "primary-5", "primary-10", "primary-20" })
            {
                pairs.Add(("primary-strong", tokens["primary-strong"], $"{tint} over {surface}", Rgba.Parse(tokens[tint]).Over(Rgba.Parse(value))));
            }
        }

        foreach (var surface in TintedSurfaces)
        {
            foreach (var tint in new[] { "primary-5", "primary-10" })
            {
                pairs.Add(("text-secondary", textSecondary, $"{tint} over {surface}", Rgba.Parse(tokens[tint]).Over(Rgba.Parse(surfaces[surface]))));
            }
        }

        foreach (var (text, textValue, background, backgroundValue) in pairs)
        {
            var ratio = Rgba.ContrastRatio(Rgba.Parse(textValue).Over(backgroundValue), backgroundValue);
            if (ratio < NormalTextMinimum)
            {
                yield return $"{colour} {theme}: {text} ({textValue}) on {background} {ratio:0.00}:1";
            }
        }
    }

    [Test]
    public void TheTints_AreTheButtonColourAtFivePercentTenAndTwenty()
    {
        var palette = BrandPalette.From("#1d4ed8");

        Assert.Multiple(() =>
        {
            foreach (var tokens in new[] { palette.Light, palette.Dark })
            {
                Assert.That(tokens["primary"], Is.EqualTo("#1d4ed8"));
                Assert.That(tokens["primary-5"], Is.EqualTo("rgba(29, 78, 216, 0.05)"));
                Assert.That(tokens["primary-10"], Is.EqualTo("rgba(29, 78, 216, 0.1)"));
                Assert.That(tokens["primary-20"], Is.EqualTo("rgba(29, 78, 216, 0.2)"));
            }
        });
    }

    // A blue that reads on white: the button keeps it, white text goes on it, the coloured text of the light theme is the colour itself and the dark theme
    // lightens it (the blue is 2.3:1 on the dark card).
    [Test]
    public void ADarkBlue_KeepsItsColour_WithWhiteTextOnIt_AndALighterTextInTheDarkTheme()
    {
        var palette = BrandPalette.From("#1D4ED8");

        Assert.Multiple(() =>
        {
            Assert.That(palette.Light["on-primary"], Is.EqualTo("#ffffff"));
            Assert.That(palette.Light["primary-strong"], Is.EqualTo("#1d4ed8"));
            Assert.That(palette.Light["link"], Is.EqualTo(palette.Light["primary-strong"]));
            Assert.That(palette.Dark["primary-strong"], Is.Not.EqualTo("#1d4ed8"));
            Assert.That(Rgba.ContrastRatio(Rgba.Parse(palette.Dark["primary-strong"]), Rgba.Parse(BrandPalette.DarkSurfaces["bg-card"])), Is.GreaterThanOrEqualTo(NormalTextMinimum));
        });
    }

    // A light yellow: dark text on the button, the coloured text of the light theme is a darker yellow (the colour itself is 1.3:1 on white).
    [Test]
    public void ALightYellow_TakesTheDarkText_AndADarkerTextOnWhite()
    {
        var palette = BrandPalette.From("#FDE047");

        Assert.Multiple(() =>
        {
            Assert.That(palette.Light["primary"], Is.EqualTo("#fde047"));
            Assert.That(palette.Light["on-primary"], Is.EqualTo("#0d1b12"));
            Assert.That(palette.Light["primary-strong"], Is.Not.EqualTo("#fde047"));
            Assert.That(palette.Dark["primary-strong"], Is.EqualTo("#fde047"), "the yellow reads on the dark surfaces as it is");
        });
    }

    // White would hide the secondary text of a selected card in the dark theme (its 10 % tint over the dark card leaves 4.4:1): the button of the dark theme is a
    // little darker, the light theme keeps white.
    [Test]
    public void White_IsDarkenedOnlyInTheDarkTheme_WhereItsTintWouldHideTheSecondaryText()
    {
        var palette = BrandPalette.From("#FFFFFF");

        Assert.Multiple(() =>
        {
            Assert.That(palette.Light["primary"], Is.EqualTo("#ffffff"));
            Assert.That(palette.Dark["primary"], Is.Not.EqualTo("#ffffff"));
            Assert.That(palette.Dark["primary-10"], Does.StartWith($"rgba({string.Join(", ", Channels(palette.Dark["primary"]))}, "));
        });
    }

    [Test]
    public void TheDefaultGreen_IsTheNeutralPalette_InAnyCase()
    {
        Assert.Multiple(() =>
        {
            Assert.That(BrandPalette.From("#13ec5b"), Is.SameAs(BrandPalette.Neutral));
            Assert.That(BrandPalette.From(" #13EC5B "), Is.SameAs(BrandPalette.Neutral));
        });
    }

    [TestCase("")]
    [TestCase("13EC5B")]
    [TestCase("#13EC5")]
    [TestCase("#GGGGGG")]
    [TestCase("red")]
    [TestCase("#13EC5B;}body{display:none")]
    public void AValueThatIsNotAHexColour_IsRefused(string value) =>
        Assert.That(() => BrandPalette.From(value), Throws.ArgumentException.With.Message.StartsWith(BrandColor.InvalidMessage));

    // Both blocks set the same tokens: a later :root would otherwise override the dark values of the .dark block of app.css with light ones.
    [TestCase("#1D4ED8")]
    [TestCase("#FFFFFF")]
    [TestCase(BrandPalette.DefaultColor)]
    public void TheStylesheet_SetsTheSameTokens_InTheLightAndTheDarkBlock(string colour)
    {
        var css = BrandPalette.From(colour).ToCss();

        var match = Regex.Match(css, @"^:root\{(?<light>[^{}]*)\}:root\.dark\{(?<dark>[^{}]*)\}$");
        Assert.That(match.Success, Is.True, css);
        var light = Declarations(match.Groups["light"].Value);
        var dark = Declarations(match.Groups["dark"].Value);
        Assert.Multiple(() =>
        {
            Assert.That(light.Keys, Is.EquivalentTo(BrandPalette.TokenNames.Select(name => $"--color-{name}")));
            Assert.That(dark.Keys, Is.EquivalentTo(light.Keys));
            Assert.That(light["--color-primary"], Is.EqualTo(BrandPalette.From(colour).Light["primary"]));
            Assert.That(dark["--color-primary-strong"], Is.EqualTo(BrandPalette.From(colour).Dark["primary-strong"]));
        });
    }

    [TestCase("#FFFFFF", true)]
    [TestCase("#FDE047", true)]
    [TestCase("#13EC5B", false)]
    [TestCase("#1D4ED8", false)]
    [TestCase("#111827", false)]
    [TestCase("bila", false)]
    [TestCase(null, false)]
    public void AVeryLightColour_IsOneBelowOneAndAHalfToOneOnWhite(string? colour, bool veryLight) =>
        Assert.That(BrandPalette.IsVeryLight(colour), Is.EqualTo(veryLight));

    [Test]
    public void TheArithmeticOfTheTest_MatchesTheWcagReferenceValues() =>
        Assert.Multiple(() =>
        {
            Assert.That(Rgba.ContrastRatio(Rgba.Parse("#ffffff"), Rgba.Parse("#000000")), Is.EqualTo(21.0).Within(0.01));
            Assert.That(Rgba.ContrastRatio(Rgba.Parse("#ffffff"), Rgba.Parse("#13ec5b")), Is.EqualTo(1.59).Within(0.01));
            Assert.That(Rgba.ContrastRatio(Rgba.Parse("#767676"), Rgba.Parse("#ffffff")), Is.EqualTo(4.54).Within(0.01));
        });

    private static Dictionary<string, string> Declarations(string block) =>
        Regex.Matches(block, @"(?<name>--[a-z0-9-]+):(?<value>[^;]+);").ToDictionary(m => m.Groups["name"].Value, m => m.Groups["value"].Value);

    private static IEnumerable<int> Channels(string hex) =>
        new[] { 1, 3, 5 }.Select(i => int.Parse(hex.AsSpan(i, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture));

    /// <summary>The arithmetic of WCAG 2.1 in doubles (not the one of BrandPalette): relative luminance, contrast ratio and source-over compositing.</summary>
    private readonly record struct Rgba(double R, double G, double B, double A)
    {
        public static Rgba Parse(string value)
        {
            var hex = Regex.Match(value, "^#(?<r>[0-9a-fA-F]{2})(?<g>[0-9a-fA-F]{2})(?<b>[0-9a-fA-F]{2})$");
            if (hex.Success)
            {
                return new Rgba(Hex(hex, "r"), Hex(hex, "g"), Hex(hex, "b"), 1);
            }

            var rgba = Regex.Match(value, @"^rgba\((?<r>\d+),\s*(?<g>\d+),\s*(?<b>\d+),\s*(?<a>[0-9.]+)\)$");
            if (rgba.Success)
            {
                return new Rgba(Num(rgba, "r"), Num(rgba, "g"), Num(rgba, "b"), Num(rgba, "a"));
            }

            throw new FormatException($"Unsupported color value '{value}'.");
        }

        public Rgba Over(Rgba backdrop) => A >= 1
            ? this
            : new Rgba((R * A) + (backdrop.R * (1 - A)), (G * A) + (backdrop.G * (1 - A)), (B * A) + (backdrop.B * (1 - A)), 1);

        public static double ContrastRatio(Rgba a, Rgba b)
        {
            var la = a.Luminance();
            var lb = b.Luminance();
            return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
        }

        private double Luminance() => (0.2126 * Channel(R)) + (0.7152 * Channel(G)) + (0.0722 * Channel(B));

        private static double Channel(double value)
        {
            var c = value / 255;
            return c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        }

        private static double Hex(Match m, string group) => int.Parse(m.Groups[group].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture);

        private static double Num(Match m, string group) => double.Parse(m.Groups[group].Value, CultureInfo.InvariantCulture);
    }
}
