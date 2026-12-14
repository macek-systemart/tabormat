using System.Text.RegularExpressions;

namespace Tabormat.Frontend.Tests.Accessibility;

/// <summary>
/// Guards the contrast rules of the design system across all frontend markup (axe color-contrast findings of the
/// e2e matrix): the brand colour (<c>primary</c>: the green #13ec5b, or the colour of the organization of the instance) is a background only —
/// text on it uses <c>text-on-primary</c>, coloured text and outlines use <c>text-primary-strong</c> / <c>border-primary-strong</c>
/// (DesignTokenContrastTests checks the values of the green, BrandPaletteTests those derived from any colour). Whatever takes the brand colour takes it from
/// the tokens only, never from a green of the palette or a hex literal, or a brand of another colour would mix with green.
/// </summary>
/// <remarks>
/// The guards read the source one double-quoted run at a time. For text on bg-primary, class lists composed in C# are
/// put back together first (<c>"…" + "…"</c>, <c>$"{baseClass} bg-primary …"</c> with a literal assigned to
/// <c>baseClass</c>). Not resolved: values from method calls, expressions inside a hole and classes passed in as
/// component parameters; components composing bg-primary that way need a rendered bUnit assertion (the bg-primary
/// element has text-on-primary and no text-white).
/// </remarks>
[TestFixture]
public class ColorClassGuardTests
{
    private static readonly HashSet<string> LightTextOnPrimary =
        ["text-white", "dark:text-white", "text-text-primary", "dark:text-text-primary"];

    // Light-mode text shades below 4.5:1 on white (green-600 3.3, yellow-600 2.9, red-500 3.8, blue-500 3.7, ...).
    private static readonly HashSet<string> LowContrastLightText =
        ["text-green-500", "text-green-600", "text-yellow-500", "text-yellow-600", "text-amber-500", "text-red-500", "text-blue-500", "text-gray-400"];

    private static readonly Regex BrandGreenTextOrOutline = new(@"^(?:[a-z0-9-]+:)*(?:text|border)-primary$");

    // A class that puts the brand colour on an element: bg-primary, from-primary, hover:bg-primary/90 (not bg-primary-strong or the text token text-primary).
    private static readonly Regex BrandColourClass = new(@"^(?:[a-z0-9-]+:)*(?:bg|from|via|to)-primary(?:/\d+)?$");

    // A green of the Tailwind palette in any utility and variant: hover:bg-green-600, to-emerald-400, shadow-green-400/20.
    private static readonly Regex PaletteGreen = new(@"^(?:[a-z0-9-]+:)*[a-z-]+-(?:green|emerald)-\d+(?:/\d+)?$");

    // A text colour written as a hex literal (text-[#0d1b12]): the text of the brand is text-on-primary, other text a text-* token.
    private static readonly Regex ArbitraryHexText = new(@"^(?:[a-z0-9-]+:)*text-\[#[0-9a-fA-F]{3,8}\]$");

    // focus:ring-primary/50, focus-visible:ring-primary/40, … (a selected card's ring-primary/30 is decoration, not focus).
    private static readonly Regex FaintFocusRing = new(@"^(?:[a-z0-9-]+:)*focus(?:-visible|-within)?:ring-primary/\d+$");

    // text-text-primary, dark:bg-bg-card/50, hover:bg-bg-input: the token is text-primary, bg-card, bg-input.
    private static readonly Regex ProjectColorClass = new(@"(?<![\w-])(?:text-(?<token>text-[a-z0-9-]+)|bg-(?<token>bg-[a-z0-9-]+))");

    // A literal continued by `+ "…"` (also $"…" / @"…").
    private static readonly Regex Concatenation = new(@"""\s*\+\s*[$@]*""");

    // An interpolation hole naming a local, field or property: {baseClass}.
    private static readonly Regex InterpolatedName = new(@"\{(\w+)\}");

    [Test]
    public void PrimaryBackground_NeverCarriesLightText()
    {
        var offenders = FrontendSource.MarkupFiles()
            .SelectMany(f => LightTextOnPrimaryIn(File.ReadAllText(f)).Select(list => $"{FrontendSource.Relative(f)}: {list}"))
            .ToList();

        Assert.That(offenders, Is.Empty, "text on bg-primary must use text-on-primary (white is 1.59:1)");
    }

    // UX review W2: text-text-on-primary (for text-on-primary) generated no CSS, so the buttons on the brand green inherited
    // the white text of the dark theme (1.59:1). A text-text-… or bg-bg-… class names a token of Styles/app.css.
    [Test]
    public void ProjectTextAndBackgroundClasses_NameATokenOfAppCss()
    {
        var tokens = Regex.Matches(FrontendSource.ReadStyles(), @"--color-((?:text|bg)-[a-z0-9-]+)\s*:")
            .Select(m => m.Groups[1].Value)
            .ToHashSet();
        var offenders = FrontendSource.MarkupFiles()
            .SelectMany(f => ProjectColorClass.Matches(File.ReadAllText(f))
                .Select(m => m.Groups["token"].Value)
                .Where(token => !tokens.Contains(token))
                .Distinct()
                .Select(token => $"{FrontendSource.Relative(f)}: {token}"))
            .ToList();

        Assert.That(offenders, Is.Empty, "a class without its --color-… token in Styles/app.css generates no CSS and the color is inherited");
    }

    [Test]
    public void LightTextOnPrimaryIn_ClassListInterpolatingAVariable_ChecksTheComposedList()
    {
        // ConfirmDialog before the contrast fix: the white text came from the base class literal.
        const string source = """
            var baseClass = "px-4 py-2 text-sm text-white rounded-lg";
            return $"{baseClass} bg-primary hover:bg-green-600";
            """;

        Assert.That(LightTextOnPrimaryIn(source), Is.EqualTo(new[] { "px-4 py-2 text-sm text-white rounded-lg bg-primary hover:bg-green-600" }));
    }

    [Test]
    public void LightTextOnPrimaryIn_ConcatenatedLiterals_ChecksThemAsOneList()
    {
        const string source = """
            private string SubmitButtonCssClass =>
                "w-full h-12 rounded-lg bg-primary font-semibold " +
                "text-white transition-all";
            """;

        Assert.That(LightTextOnPrimaryIn(source), Is.EqualTo(new[] { "w-full h-12 rounded-lg bg-primary font-semibold text-white transition-all" }));
    }

    [Test]
    public void LightTextOnPrimaryIn_SameNamedLocals_UsesTheClosestPrecedingAssignment()
    {
        // Pagination style: every method declares its own baseClasses.
        const string source = """
            var baseClasses = "h-10 rounded-md text-white";
            return $"{baseClasses} bg-gray-700";

            var baseClasses = "h-10 rounded-md font-medium";
            return $"{baseClasses} bg-primary text-on-primary";
            """;

        Assert.That(LightTextOnPrimaryIn(source), Is.Empty);
    }

    [Test]
    public void BrandGreen_IsNeverUsedForTextOrOutlines()
    {
        var offenders = ClassLists()
            .SelectMany(c => c.Classes.Where(cls => BrandGreenTextOrOutline.IsMatch(cls)).Select(cls => $"{c.File}: {cls}"))
            .ToList();

        Assert.That(offenders, Is.Empty, "use text-primary-strong / border-primary-strong (#13ec5b on white is 1.59:1)");
    }

    // B-017 (1): a half-transparent brand-green ring is far below the 3:1 a focus indicator needs (1.4.11). The token
    // focus ring is the one of TextInput/Select: focus:ring-primary with focus:border-primary-strong.
    [Test]
    public void FocusRing_IsNeverTheFaintBrandGreen()
    {
        var offenders = ClassLists()
            .SelectMany(c => c.Classes.Where(cls => FaintFocusRing.IsMatch(cls)).Select(cls => $"{c.File}: {cls}"))
            .ToList();

        Assert.That(offenders, Is.Empty, "use focus:ring-primary focus:border-primary-strong (as TextInput does)");
    }

    // Phase 6: the brand colour is the organization's. The avatar (from-primary to-emerald-400, text-[#0d1b12]), the confirmation button (hover:bg-green-600)
    // and the next button of the wizard (shadow-green-400/20) mixed the green into any brand; index.html drew its spinner in #13ec5b.
    [Test]
    public void TheBrandColour_ComesFromTheTokens_NeverFromAGreenOfThePalette()
    {
        var offenders = ClassLists()
            .Where(c => c.Classes.Any(cls => BrandColourClass.IsMatch(cls)))
            .SelectMany(c => c.Classes.Where(cls => PaletteGreen.IsMatch(cls)).Select(cls => $"{c.File}: {cls} next to the brand colour"))
            .Concat(ClassLists().SelectMany(c => c.Classes.Where(cls => ArbitraryHexText.IsMatch(cls)).Select(cls => $"{c.File}: {cls}")))
            .Concat(FrontendSource.MarkupFiles().Append(Path.Combine(FrontendSource.Directory, "wwwroot", "index.html"))
                .Where(f => File.ReadAllText(f).Contains("#13ec5b", StringComparison.OrdinalIgnoreCase))
                .Select(f => $"{FrontendSource.Relative(f)}: #13ec5b"))
            .Distinct()
            .ToList();

        Assert.That(offenders, Is.Empty, "the brand colour, the text on it and its shades are tokens (bg-primary, text-on-primary, shadow-primary/20, hover:brightness-90)");
    }

    [Test]
    public void LightModeText_AvoidsPaletteShadesBelowAaContrast()
    {
        var offenders = ClassLists()
            .SelectMany(c => c.Classes.Where(cls => LowContrastLightText.Contains(cls)).Select(cls => $"{c.File}: {cls}"))
            .ToList();

        Assert.That(offenders, Is.Empty, "use a status-*-text token or a darker shade (e.g. text-green-700) for text and icons");
    }

    /// <summary>Class lists of <paramref name="source"/> that put light text on bg-primary.</summary>
    private static IEnumerable<string> LightTextOnPrimaryIn(string source) =>
        ComposedClassLists(source)
            .Where(classes => classes.Contains("bg-primary") && classes.Any(LightTextOnPrimary.Contains))
            .Select(classes => string.Join(' ', classes));

    /// <summary>
    /// The double-quoted runs of <paramref name="source"/> with class lists composed in C# put back together: literals
    /// joined with <c>+</c> form one run and an interpolated <c>{name}</c> takes the literal assigned to that name.
    /// </summary>
    private static IEnumerable<string[]> ComposedClassLists(string source)
    {
        var joined = Concatenation.Replace(source, " ");
        var start = 0;
        foreach (var run in joined.Split('"'))
        {
            var use = start;
            start += run.Length + 1;
            var composed = InterpolatedName.Replace(run, hole => AssignedLiteral(joined, hole.Groups[1].Value, use) ?? hole.Value);
            yield return composed.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        }
    }

    /// <summary>
    /// The literal assigned to <paramref name="name"/> (<c>= "…"</c> or <c>=> "…"</c>): the closest assignment before
    /// the use (a local of the same method), otherwise the first one in the file (e.g. a field below the markup).
    /// </summary>
    private static string? AssignedLiteral(string source, string name, int use)
    {
        var assignments = Regex.Matches(source, $@"\b{Regex.Escape(name)}\s*=>?\s*[$@]*""([^""]*)""");
        var assignment = assignments.LastOrDefault(a => a.Index < use) ?? assignments.FirstOrDefault();
        return assignment?.Groups[1].Value;
    }

    /// <summary>
    /// Every double-quoted run of a .razor/.cs file (attribute values and C# string literals; a class list never
    /// contains a quote, so nested Razor expressions still yield each class list as one run).
    /// </summary>
    private static IEnumerable<(string File, string Text, HashSet<string> Classes)> ClassLists()
    {
        foreach (var file in FrontendSource.MarkupFiles())
        {
            var relative = FrontendSource.Relative(file);
            foreach (var run in File.ReadAllText(file).Split('"'))
            {
                var classes = run.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.Ordinal);
                yield return (relative, run.Trim(), classes);
            }
        }
    }
}
