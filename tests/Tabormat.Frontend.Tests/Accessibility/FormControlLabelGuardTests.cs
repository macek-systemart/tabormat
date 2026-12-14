using System.Text.RegularExpressions;

namespace Tabormat.Frontend.Tests.Accessibility;

/// <summary>
/// axe "label"/"select-name" (critical): every hand-written select, textarea and text-like input in the markup has a
/// programmatic name — aria-label/aria-labelledby, a &lt;label for&gt; pointing at its id, a title, or (text inputs
/// only) a placeholder. A visible &lt;label&gt; without <c>for</c> next to the control does not count.
/// Checkboxes and radios are left out: they are labelled by wrapping &lt;label&gt; elements.
/// </summary>
[TestFixture]
public class FormControlLabelGuardTests
{
    private static readonly HashSet<string> UnlabelledInputTypes = ["checkbox", "radio", "hidden", "submit", "button", "reset", "image"];
    private static readonly HashSet<string> PlaceholderlessTypes = ["date", "datetime-local", "time", "month", "week", "file"];

    [Test]
    public void FormControls_HaveAccessibleName()
    {
        var offenders = new List<string>();
        foreach (var (file, source) in RazorMarkup.Files())
        {
            var labelledIds = RazorMarkup.OpeningTags(source, "label")
                .Select(l => Regex.Match(l.Tag, "\\bfor=\"(?<id>[^\"]+)\""))
                .Where(m => m.Success)
                .Select(m => m.Groups["id"].Value)
                .ToHashSet(StringComparer.Ordinal);

            foreach (var element in new[] { "select", "textarea", "input" })
            {
                foreach (var (line, tag) in RazorMarkup.OpeningTags(source, element))
                {
                    var type = Regex.Match(tag, "\\btype=\"(?<type>[^\"]+)\"") is { Success: true } t ? t.Groups["type"].Value : "text";
                    if (element == "input" && UnlabelledInputTypes.Contains(type))
                    {
                        continue;
                    }

                    if (!HasName(tag, element == "input" && PlaceholderlessTypes.Contains(type), labelledIds))
                    {
                        offenders.Add($"{file}:{line} <{element} type={type}>");
                    }
                }
            }
        }

        Assert.That(offenders, Is.Empty, "form control needs aria-label, aria-labelledby or <label for> (axe label/select-name)");
    }

    private static bool HasName(string tag, bool placeholderIsNotAName, HashSet<string> labelledIds)
    {
        if (Regex.IsMatch(tag, "\\b(aria-label|aria-labelledby|title)=\""))
        {
            return true;
        }

        if (!placeholderIsNotAName && Regex.IsMatch(tag, "\\bplaceholder=\""))
        {
            return true;
        }

        var id = Regex.Match(tag, "\\bid=\"(?<id>[^\"]+)\"");
        return id.Success && labelledIds.Contains(id.Groups["id"].Value);
    }
}
