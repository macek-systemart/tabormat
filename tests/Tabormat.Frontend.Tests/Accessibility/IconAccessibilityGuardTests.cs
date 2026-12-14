using System.Text.RegularExpressions;

namespace Tabormat.Frontend.Tests.Accessibility;

/// <summary>
/// Material Symbols are ligature fonts: the icon name ("check_circle") is real text that leaked into accessible names
/// ("check_circle Uložit", axe label-content-name-mismatch). Every icon span in the markup is therefore hidden from
/// assistive technology, or — when it carries meaning on its own — exposed as role="img" with a Czech aria-label.
/// Hiding icons must not leave icon-only buttons or links without a name.
/// </summary>
[TestFixture]
public class IconAccessibilityGuardTests
{
    private static readonly Regex RazorComment = new(@"@\*.*?\*@", RegexOptions.Singleline);
    private static readonly Regex IconSpan = new(@"<span\b[^>]*material-symbols[^>]*>.*?</span>", RegexOptions.Singleline);
    private static readonly Regex AnyTag = new(@"<[^>]+>");

    [Test]
    public void MaterialSymbolsIcons_AreHiddenOrLabelledImages()
    {
        var offenders = new List<string>();
        foreach (var (file, source) in RazorMarkup.Files())
        {
            foreach (var (line, tag) in RazorMarkup.OpeningTags(source, "span"))
            {
                if (!tag.Contains("material-symbols", StringComparison.Ordinal))
                {
                    continue;
                }

                var hidden = tag.Contains("aria-hidden=\"true\"", StringComparison.Ordinal);
                var labelledImage = tag.Contains("role=\"img\"", StringComparison.Ordinal) && tag.Contains("aria-label=", StringComparison.Ordinal);
                if (!hidden && !labelledImage)
                {
                    offenders.Add($"{file}:{line}");
                }
            }
        }

        Assert.That(offenders, Is.Empty, "Material Symbols span needs aria-hidden=\"true\" (or role=\"img\" + aria-label)");
    }

    [Test]
    public void IconOnlyButtonsAndLinks_HaveAccessibleName()
    {
        var offenders = new List<string>();
        foreach (var (file, source) in RazorMarkup.Files())
        {
            foreach (var element in new[] { "button", "a" })
            {
                foreach (var (line, tag, inner) in RazorMarkup.Elements(source, element))
                {
                    if (tag.Contains("aria-label", StringComparison.Ordinal) || tag.Contains("title=", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    if (HasNoTextBesideIcons(inner))
                    {
                        offenders.Add($"{file}:{line}");
                    }
                }
            }
        }

        Assert.That(offenders, Is.Empty, "icon-only button/link needs aria-label (its icon is aria-hidden)");
    }

    private static bool HasNoTextBesideIcons(string inner)
    {
        var rest = IconSpan.Replace(RazorComment.Replace(inner, string.Empty), string.Empty);
        rest = Regex.Replace(rest, @"<Icon\b[^>]*/>", string.Empty);

        // Another component may render text we cannot see here (e.g. <StatCard Title=... />).
        if (Regex.IsMatch(rest, "<[A-Z]"))
        {
            return false;
        }

        return string.IsNullOrWhiteSpace(AnyTag.Replace(rest, string.Empty));
    }
}
