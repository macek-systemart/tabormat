using System.Text.RegularExpressions;

namespace Tabormat.Frontend.Tests.Accessibility;

/// <summary>
/// Every dialog — the Modal component and the pages' own role="dialog" markup — is named by its title
/// (aria-labelledby → the title's id, otherwise a screen reader announces just "dialog") and its "Zavřít" button is a
/// 44 × 44 px touch target like Modal's (h-11 w-11); a 32 px "×" in the corner is hard to hit on a phone.
/// </summary>
[TestFixture]
public class DialogGuardTests
{
    private static readonly Regex DialogRole = new("role=\"dialog\"");
    private static readonly Regex LabelledBy = new("aria-labelledby=\"([^\"]+)\"");
    private static readonly Regex ClassAttribute = new("\\bclass=\"([^\"]*)\"");

    [Test]
    public void EveryDialog_IsNamedByItsTitle()
    {
        var offenders = new List<string>();
        var dialogs = 0;
        foreach (var (file, source) in RazorMarkup.Files())
        {
            foreach (var (line, tag) in RazorMarkup.OpeningTags(source, "div").Where(t => DialogRole.IsMatch(t.Tag)))
            {
                dialogs++;
                var labelledBy = LabelledBy.Match(tag);
                if (!labelledBy.Success || !source.Contains($"id=\"{labelledBy.Groups[1].Value}\"", StringComparison.Ordinal))
                {
                    offenders.Add($"{file}:{line}");
                }
            }
        }

        // 15 since the camp detail's copy of the six invoice dialogs went into the shared InvoiceManagementPanel (audit A2).
        Assert.That(dialogs, Is.GreaterThanOrEqualTo(15), "the guard sees the dialogs of the frontend");
        Assert.That(offenders, Is.Empty, "role=\"dialog\" needs aria-labelledby pointing at the id of its title in the same file");
    }

    [Test]
    public void EveryDialogCloseButton_IsA44PixelTarget()
    {
        var offenders = new List<string>();
        var closeButtons = 0;
        foreach (var (file, source) in RazorMarkup.Files())
        {
            var starts = DialogRole.Matches(source).Select(m => m.Index).ToList();
            for (var i = 0; i < starts.Count; i++)
            {
                var end = i + 1 < starts.Count ? starts[i + 1] : source.Length;
                var dialogLine = source.AsSpan(0, starts[i]).Count('\n') + 1;
                foreach (var (_, tag) in RazorMarkup.OpeningTags(source[starts[i]..end], "button"))
                {
                    if (!tag.Contains("aria-label=\"Zavřít\"", StringComparison.Ordinal) && !tag.Contains("title=\"Zavřít\"", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    closeButtons++;
                    var classes = ClassAttribute.Match(tag).Groups[1].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    var tallEnough = classes.Contains("h-11") || classes.Contains("min-h-11");
                    var wideEnough = classes.Contains("w-11") || classes.Contains("min-w-11");
                    if (!tallEnough || !wideEnough)
                    {
                        offenders.Add($"{file}: dialog at line {dialogLine}");
                    }
                }
            }
        }

        Assert.That(closeButtons, Is.GreaterThanOrEqualTo(11), "the guard sees the close buttons of the dialogs");
        Assert.That(offenders, Is.Empty, "the \"Zavřít\" button of a dialog needs h-11 w-11 (44 × 44 px) like Modal's");
    }
}
