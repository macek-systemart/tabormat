using System.Globalization;
using System.Text;

namespace Tabormat.Shared.Branding;

/// <summary>
/// The colours of the application derived from the one brand colour of the organization (<c>Organizer.BrandColor</c>), light and dark: the background of
/// the buttons (<c>primary</c>), its tints (<c>primary-5/10/20</c>), the text on it (<c>on-primary</c>), the coloured text and outlines
/// (<c>primary-strong</c>) and the links (<c>link</c>). They keep the contrast pairs of <c>DesignTokenContrastTests</c> for any colour: the text on the
/// button is #0d1b12, white or black, the coloured text is darkened (light) or lightened (dark) until it reads on every surface and tint, and a colour so
/// light that the secondary text would not read on its tint in the dark theme is darkened there. The neutral surfaces and the status colours never change.
/// <see cref="ToCss"/> is the stylesheet of the brand (<c>GET api/system/branding.css</c>, the preview in the profile).
/// </summary>
public sealed class BrandPalette
{
    /// <summary>The brand green of the software; an organization with this colour has the neutral palette of <c>Styles/app.css</c>.</summary>
    public const string DefaultColor = "#13EC5B";

    /// <summary>The minimum contrast of a derived colour: the 4.5:1 of WCAG AA for normal text, with a margin for the rounding of the browser.</summary>
    public const double TargetContrast = 4.6;

    /// <summary>Below this contrast against white a brand colour is so light that its buttons barely stand out of a white page (the profile warns).</summary>
    public const double VeryLightContrast = 1.5;

    /// <summary>The names of the tokens the stylesheet sets, the same in both themes (<c>--color-{name}</c> of <c>Styles/app.css</c>).</summary>
    public static readonly IReadOnlyList<string> TokenNames = ["primary", "primary-5", "primary-10", "primary-20", "on-primary", "primary-strong", "link"];

    /// <summary>The opacities of the tints <c>primary-5</c>, <c>primary-10</c> and <c>primary-20</c>.</summary>
    public static readonly IReadOnlyDictionary<string, double> Tints = new Dictionary<string, double>
    {
        ["primary-5"] = 0.05,
        ["primary-10"] = 0.1,
        ["primary-20"] = 0.2,
    };

    /// <summary>The surfaces of the light theme (<c>@theme</c> of <c>Styles/app.css</c>; <c>BrandPaletteSurfacesTests</c> holds them equal).</summary>
    public static readonly IReadOnlyDictionary<string, string> LightSurfaces = new Dictionary<string, string>
    {
        ["bg-page"] = "#f6f8f6",
        ["bg-card"] = "#ffffff",
        ["bg-sidebar"] = "#ffffff",
        ["bg-header"] = "#ffffff",
        ["bg-input"] = "#f8fcf9",
    };

    /// <summary>The surfaces of the dark theme (<c>.dark</c> of <c>Styles/app.css</c>).</summary>
    public static readonly IReadOnlyDictionary<string, string> DarkSurfaces = new Dictionary<string, string>
    {
        ["bg-page"] = "#102216",
        ["bg-card"] = "#152a1d",
        ["bg-sidebar"] = "#0d1b12",
        ["bg-header"] = "#0b170f",
        ["bg-input"] = "#1a2c22",
    };

    /// <summary>The secondary text of the light theme, which stands on the tints of a selected card or row.</summary>
    public const string LightTextSecondary = "#4b5563";

    /// <summary>The secondary text of the dark theme.</summary>
    public const string DarkTextSecondary = "#9ca3af";

    /// <summary>The surfaces under a tint that carries the secondary text (a selected card, row or step).</summary>
    private static readonly string[] TintedSurfaces = ["bg-page", "bg-card", "bg-sidebar"];

    /// <summary>The text on the button: the dark text of the design first, then white, black as the last resort (one of black and white always reaches 4.58).</summary>
    private const string DarkText = "#0d1b12";

    /// <summary>The 4.5:1 of WCAG AA for normal text; the text on the button is one of three exact colours, nothing is composited or rounded.</summary>
    private const double TextContrast = 4.5;

    /// <summary>The palette of the software, exactly the tokens of <c>Styles/app.css</c> (<c>BrandPaletteSurfacesTests</c>).</summary>
    public static BrandPalette Neutral { get; } = new(
        new Dictionary<string, string>
        {
            ["primary"] = "#13ec5b",
            ["primary-5"] = "rgba(19, 236, 91, 0.05)",
            ["primary-10"] = "rgba(19, 236, 91, 0.1)",
            ["primary-20"] = "rgba(19, 236, 91, 0.2)",
            ["on-primary"] = "#0d1b12",
            ["primary-strong"] = "#137333",
            ["link"] = "#15803d",
        },
        new Dictionary<string, string>
        {
            ["primary"] = "#13ec5b",
            ["primary-5"] = "rgba(19, 236, 91, 0.05)",
            ["primary-10"] = "rgba(19, 236, 91, 0.1)",
            ["primary-20"] = "rgba(19, 236, 91, 0.2)",
            ["on-primary"] = "#0d1b12",
            ["primary-strong"] = "#13ec5b",
            ["link"] = "#4ade80",
        });

    private BrandPalette(IReadOnlyDictionary<string, string> light, IReadOnlyDictionary<string, string> dark)
    {
        Light = light;
        Dark = dark;
    }

    /// <summary>The tokens of the light theme by name (<see cref="TokenNames"/>): <c>#rrggbb</c>, the tints <c>rgba(r, g, b, a)</c>.</summary>
    public IReadOnlyDictionary<string, string> Light { get; }

    /// <summary>The tokens of the dark theme by name, the same names as <see cref="Light"/>.</summary>
    public IReadOnlyDictionary<string, string> Dark { get; }

    /// <summary>The palette of <paramref name="brandColor"/> (<c>#RRGGBB</c>, any case, trimmed); the default green gives <see cref="Neutral"/>.</summary>
    /// <exception cref="ArgumentException">The value is not a colour of the form <c>#RRGGBB</c>.</exception>
    public static BrandPalette From(string brandColor)
    {
        var normalized = BrandColor.IsValid(brandColor)
            ? brandColor.Trim().ToUpperInvariant()
            : throw new ArgumentException(BrandColor.InvalidMessage, nameof(brandColor));
        if (normalized == DefaultColor)
        {
            return Neutral;
        }

        var brand = Rgb.Parse(normalized);
        return new BrandPalette(Theme(brand, LightSurfaces, LightTextSecondary, darkTheme: false), Theme(brand, DarkSurfaces, DarkTextSecondary, darkTheme: true));
    }

    /// <summary>Whether the buttons of <paramref name="brandColor"/> barely stand out of a white page (contrast below <see cref="VeryLightContrast"/>); false for an invalid colour.</summary>
    public static bool IsVeryLight(string? brandColor) =>
        BrandColor.IsValid(brandColor) && Rgb.Contrast(Rgb.Parse(brandColor!.Trim()), Rgb.White) < VeryLightContrast;

    /// <summary>
    /// The stylesheet: <c>:root{…}</c> with the light tokens and <c>:root.dark{…}</c> with the dark ones, the same names in both. It comes after
    /// <c>css/app.css</c>: unlayered, it overrides the <c>@theme</c> layer, and <c>:root.dark</c> (0,2,0) wins over the <c>.dark</c> block of app.css
    /// whatever the order; the dark block sets every token the light one does, otherwise the later <c>:root</c> would override the dark values of app.css.
    /// </summary>
    public string ToCss() => $":root{{{Declarations(Light)}}}:root.dark{{{Declarations(Dark)}}}";

    private static string Declarations(IReadOnlyDictionary<string, string> tokens)
    {
        var css = new StringBuilder();
        foreach (var name in TokenNames)
        {
            css.Append("--color-").Append(name).Append(':').Append(tokens[name]).Append(';');
        }

        return css.ToString();
    }

    private static Dictionary<string, string> Theme(Rgb brand, IReadOnlyDictionary<string, string> surfaces, string textSecondary, bool darkTheme)
    {
        var allSurfaces = surfaces.Values.Select(Rgb.Parse).ToArray();
        var tintedSurfaces = TintedSurfaces.Select(name => Rgb.Parse(surfaces[name])).ToArray();
        var secondary = Rgb.Parse(textSecondary);

        // The button colour itself stays, unless its tints would hide the secondary text of a selected card (only a near-white colour in the dark theme):
        // then it is darkened just enough, so bg-primary/10 of the markup (a color-mix of the variable) reads as well as the token primary-10.
        var primary = Adjust(brand, darken: darkTheme, color =>
            Tints.Values.Where(alpha => alpha <= 0.1).All(alpha =>
                tintedSurfaces.All(surface => Rgb.Contrast(secondary, color.WithAlpha(alpha).Over(surface)) >= TargetContrast)));

        var tintBackgrounds = Tints.Values.SelectMany(alpha => allSurfaces.Select(surface => primary.WithAlpha(alpha).Over(surface))).ToArray();
        var textBackgrounds = allSurfaces.Concat(tintBackgrounds).ToArray();

        // Coloured text and outlines: darker in the light theme, lighter in the dark one, until they read on every surface and on every tint over it.
        var strong = Adjust(primary, darken: !darkTheme, color => textBackgrounds.All(background => Rgb.Contrast(color, background) >= TargetContrast));

        var tokens = new Dictionary<string, string>
        {
            ["primary"] = primary.ToHex(),
            ["on-primary"] = OnPrimary(primary),
            ["primary-strong"] = strong.ToHex(),
            ["link"] = strong.ToHex(),
        };
        foreach (var (name, alpha) in Tints)
        {
            tokens[name] = primary.ToRgba(alpha);
        }

        return tokens;
    }

    private static string OnPrimary(Rgb primary)
    {
        var dark = Rgb.Contrast(Rgb.Parse(DarkText), primary);
        var white = Rgb.Contrast(Rgb.White, primary);
        if (Math.Max(dark, white) >= TextContrast)
        {
            return dark >= white ? DarkText : "#ffffff";
        }

        return "#000000";
    }

    /// <summary>
    /// <paramref name="color"/> when it <paramref name="passes"/>, otherwise the closest colour of the same hue and saturation that does: the lightest
    /// darker one (<paramref name="darken"/>) or the darkest lighter one. Black and white are the ends of the search; when even they fail (never for the
    /// surfaces of the application), the end is returned.
    /// </summary>
    private static Rgb Adjust(Rgb color, bool darken, Func<Rgb, bool> passes)
    {
        if (passes(color))
        {
            return color;
        }

        var (hue, saturation, lightness) = color.ToHsl();
        // Invariant: the lightness `good` passes, `bad` does not; the search narrows them to the passing lightness closest to the colour.
        double good = darken ? 0 : 1;
        var bad = lightness;
        if (!passes(Rgb.FromHsl(hue, saturation, good)))
        {
            return Rgb.FromHsl(hue, saturation, good);
        }

        for (var step = 0; step < 24; step++)
        {
            var middle = (good + bad) / 2;
            if (passes(Rgb.FromHsl(hue, saturation, middle)))
            {
                good = middle;
            }
            else
            {
                bad = middle;
            }
        }

        return Rgb.FromHsl(hue, saturation, good);
    }

    /// <summary>A colour of 8-bit channels, with the arithmetic of WCAG 2.1 (relative luminance, contrast ratio) and source-over compositing.</summary>
    private readonly record struct Rgb(int R, int G, int B)
    {
        public static readonly Rgb White = new(255, 255, 255);

        public static Rgb Parse(string hex)
        {
            var value = hex.Trim().TrimStart('#');
            return new Rgb(
                int.Parse(value.AsSpan(0, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture),
                int.Parse(value.AsSpan(2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture),
                int.Parse(value.AsSpan(4, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
        }

        public string ToHex() => string.Create(CultureInfo.InvariantCulture, $"#{R:x2}{G:x2}{B:x2}");

        public string ToRgba(double alpha) => string.Create(CultureInfo.InvariantCulture, $"rgba({R}, {G}, {B}, {alpha})");

        public Translucent WithAlpha(double alpha) => new(this, alpha);

        public static double Contrast(Rgb a, Rgb b)
        {
            var la = a.Luminance();
            var lb = b.Luminance();
            return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
        }

        private double Luminance() => (0.2126 * Channel(R)) + (0.7152 * Channel(G)) + (0.0722 * Channel(B));

        private static double Channel(int value)
        {
            var c = value / 255.0;
            return c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        }

        public (double Hue, double Saturation, double Lightness) ToHsl()
        {
            var r = R / 255.0;
            var g = G / 255.0;
            var b = B / 255.0;
            var max = Math.Max(r, Math.Max(g, b));
            var min = Math.Min(r, Math.Min(g, b));
            var lightness = (max + min) / 2;
            var delta = max - min;
            if (delta == 0)
            {
                return (0, 0, lightness);
            }

            var saturation = delta / (1 - Math.Abs((2 * lightness) - 1));
            double hue;
            if (max == r)
            {
                hue = (g - b) / delta % 6;
            }
            else if (max == g)
            {
                hue = ((b - r) / delta) + 2;
            }
            else
            {
                hue = ((r - g) / delta) + 4;
            }

            hue *= 60;
            return (hue < 0 ? hue + 360 : hue, saturation, lightness);
        }

        public static Rgb FromHsl(double hue, double saturation, double lightness)
        {
            var chroma = (1 - Math.Abs((2 * lightness) - 1)) * saturation;
            var x = chroma * (1 - Math.Abs((hue / 60 % 2) - 1));
            var m = lightness - (chroma / 2);
            var (r, g, b) = (hue / 60) switch
            {
                < 1 => (chroma, x, 0.0),
                < 2 => (x, chroma, 0.0),
                < 3 => (0.0, chroma, x),
                < 4 => (0.0, x, chroma),
                < 5 => (x, 0.0, chroma),
                _ => (chroma, 0.0, x),
            };
            return new Rgb(Byte(r + m), Byte(g + m), Byte(b + m));
        }

        private static int Byte(double value) => (int)Math.Round(Math.Clamp(value, 0, 1) * 255, MidpointRounding.AwayFromZero);
    }

    /// <summary>A colour with an opacity, as the tints are drawn.</summary>
    private readonly record struct Translucent(Rgb Color, double Alpha)
    {
        /// <summary>The opaque colour the browser shows over <paramref name="backdrop"/> (source-over).</summary>
        public Rgb Over(Rgb backdrop) => new(
            Mix(Color.R, backdrop.R),
            Mix(Color.G, backdrop.G),
            Mix(Color.B, backdrop.B));

        private int Mix(int top, int bottom) => (int)Math.Round((top * Alpha) + (bottom * (1 - Alpha)), MidpointRounding.AwayFromZero);
    }
}
