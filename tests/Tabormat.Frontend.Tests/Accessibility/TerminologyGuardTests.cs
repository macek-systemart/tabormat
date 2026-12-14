using System.Text.RegularExpressions;

namespace Tabormat.Frontend.Tests.Accessibility;

/// <summary>
/// One vocabulary across the frontend markup (M0 UX baseline): "Přehled" not "Dashboard", "Stav" not "Status",
/// "Místo" not "Lokace", "pořadatel" not "organizátor". Checks the visible text of .razor markup only (element
/// text, labels, placeholders, page titles), not identifiers, routes or CSS classes.
/// </summary>
[TestFixture]
public class TerminologyGuardTests
{
    private static readonly (Regex Pattern, string Use)[] Rules =
    [
        (new Regex(@">\s*Dashboard\s*<|<PageTitle>[^<]*Dashboard|<AppPageTitle\s+Text=""[^""]*Dashboard"), "Přehled"),
        (new Regex(@">\s*Status(:[^<]*)?\s*<|Label=""Status"""), "Stav"),
        (new Regex(@">\s*Lokace\s*<|placeholder=""Lokace"""), "Místo"),
        (new Regex(@"organizátor", RegexOptions.IgnoreCase), "pořadatel"),
    ];

    [Test]
    public void Markup_UsesTheProductVocabulary()
    {
        var offenders = FrontendSource.MarkupFiles()
            .Where(f => f.EndsWith(".razor", StringComparison.Ordinal))
            .SelectMany(f => File.ReadAllLines(f).Select((line, i) => (File: f, Line: i + 1, Text: line)))
            .SelectMany(l => Rules.Where(r => r.Pattern.IsMatch(l.Text))
                .Select(r => $"{FrontendSource.Relative(l.File)}:{l.Line}: use \"{r.Use}\" – {l.Text.Trim()}"))
            .ToList();

        Assert.That(offenders, Is.Empty);
    }
}
