using System.Globalization;
using System.Text.RegularExpressions;

namespace Tabormat.Frontend.Tests.Accessibility;

/// <summary>
/// WCAG 2.1 AA (1.4.3) contrast of the Tailwind design tokens in Styles/app.css, light (@theme) and dark (.dark) mode.
/// Every text token must reach 4.5:1 on every surface it is used on, including the translucent primary tints
/// (bg-primary/5, /10, /20) composited over cards and the page.
/// </summary>
[TestFixture]
public class DesignTokenContrastTests
{
    private const double NormalTextMinimum = 4.5;

    private static readonly string[] Surfaces = ["bg-page", "bg-card", "bg-sidebar", "bg-header", "bg-input"];

    private static readonly Lazy<IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>> Themes = new(ParseThemes);

    public static IEnumerable<TestCaseData> TextOnSurfaceCases()
    {
        foreach (var theme in new[] { "light", "dark" })
        {
            foreach (var text in new[] { "text-primary", "text-secondary", "text-muted", "link", "primary-strong" })
            {
                foreach (var surface in Surfaces)
                {
                    yield return new TestCaseData(theme, text, surface, null)
                        .SetName($"{theme}: {text} on {surface}");
                }
            }

            // Active nav items, selected chips and tab highlights put green text on a primary tint.
            foreach (var tint in new[] { "primary-5", "primary-10", "primary-20" })
            {
                foreach (var surface in new[] { "bg-page", "bg-card", "bg-sidebar" })
                {
                    yield return new TestCaseData(theme, "primary-strong", tint, surface)
                        .SetName($"{theme}: primary-strong on {tint} over {surface}");
                }
            }

            // Secondary text on a tinted card (selected tier, selected row, active step) is text-secondary: text-muted
            // drops below 4.5:1 there (light: 4.40 on primary-5 over the page, 4.28 on primary-10; axe on the tier card).
            foreach (var tint in new[] { "primary-5", "primary-10" })
            {
                foreach (var surface in new[] { "bg-page", "bg-card", "bg-sidebar" })
                {
                    yield return new TestCaseData(theme, "text-secondary", tint, surface)
                        .SetName($"{theme}: text-secondary on {tint} over {surface}");
                }
            }

            yield return new TestCaseData(theme, "on-primary", "primary", null)
                .SetName($"{theme}: on-primary on primary");

            // B-074: the solid destructive button (account deletion, a dangerous confirmation) and its hover.
            foreach (var fill in new[] { "danger", "danger-strong" })
            {
                yield return new TestCaseData(theme, "on-danger", fill, null)
                    .SetName($"{theme}: on-danger on {fill}");
            }

            foreach (var status in new[] { "success", "warning", "error", "info", "neutral" })
            {
                foreach (var surface in new[] { "bg-page", "bg-card" })
                {
                    yield return new TestCaseData(theme, $"status-{status}-text", $"status-{status}-bg", surface)
                        .SetName($"{theme}: status-{status}-text on status-{status}-bg over {surface}");
                }
            }
        }
    }

    [TestCaseSource(nameof(TextOnSurfaceCases))]
    public void TextToken_OnBackground_MeetsWcagAaContrast(string theme, string text, string background, string? underlay)
    {
        var tokens = Themes.Value[theme];
        Assert.That(tokens.Keys, Does.Contain(text).And.Contain(background), $"tokens --color-{text} and --color-{background} are defined");
        Rgba? backdrop = underlay is null ? null : Rgba.Parse(tokens[underlay]);
        var bg = Rgba.Parse(tokens[background]).Over(backdrop);
        var fg = Rgba.Parse(tokens[text]).Over(bg);

        var ratio = Rgba.ContrastRatio(fg, bg);

        Assert.That(ratio, Is.GreaterThanOrEqualTo(NormalTextMinimum),
            $"--color-{text} ({tokens[text]}) on --color-{background} ({tokens[background]}) in {theme} mode: {ratio:0.00}:1");
    }

    [Test]
    public void ContrastRatio_MatchesWcagReferenceValues()
    {
        Assert.Multiple(() =>
        {
            Assert.That(Rgba.ContrastRatio(Rgba.Parse("#ffffff"), Rgba.Parse("#000000")), Is.EqualTo(21.0).Within(0.01));
            // The audit finding: white text on the brand green #13ec5b reaches only 1.59:1.
            Assert.That(Rgba.ContrastRatio(Rgba.Parse("#ffffff"), Rgba.Parse("#13ec5b")), Is.EqualTo(1.59).Within(0.01));
            Assert.That(Rgba.ContrastRatio(Rgba.Parse("#767676"), Rgba.Parse("#ffffff")), Is.EqualTo(4.54).Within(0.01));
        });
    }

    private static IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> ParseThemes()
    {
        var css = FrontendSource.ReadStyles();
        var light = ParseBlock(css, @"@theme\s*\{(?<body>[^}]*)\}");
        var dark = new Dictionary<string, string>(light);
        foreach (var (name, value) in ParseBlock(css, @"(?m)^\.dark\s*\{(?<body>[^}]*)\}"))
        {
            dark[name] = value;
        }

        return new Dictionary<string, IReadOnlyDictionary<string, string>> { ["light"] = light, ["dark"] = dark };
    }

    private static Dictionary<string, string> ParseBlock(string css, string blockPattern)
    {
        var block = Regex.Match(css, blockPattern);
        Assert.That(block.Success, Is.True, $"block {blockPattern} not found in Styles/app.css");
        return Regex.Matches(block.Groups["body"].Value, @"--color-(?<name>[a-z0-9-]+)\s*:\s*(?<value>[^;]+);")
            .ToDictionary(m => m.Groups["name"].Value, m => m.Groups["value"].Value.Trim());
    }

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

        /// <summary>Source-over compositing; an opaque color (or no backdrop) stays as it is.</summary>
        public Rgba Over(Rgba? backdrop)
        {
            if (A >= 1)
            {
                return this;
            }

            if (backdrop is not { } under)
            {
                throw new InvalidOperationException("A translucent color needs an opaque backdrop to be measured.");
            }

            return new Rgba(
                (R * A) + (under.R * (1 - A)),
                (G * A) + (under.G * (1 - A)),
                (B * A) + (under.B * (1 - A)),
                1);
        }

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
