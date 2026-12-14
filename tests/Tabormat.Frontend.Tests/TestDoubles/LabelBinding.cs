using AngleSharp.Dom;

namespace Tabormat.Frontend.Tests.TestDoubles;

/// <summary>
/// Whether the visible labels of a dialog really belong to their controls. A <c>&lt;label&gt;</c> without <c>for</c> next
/// to an input (or an input that has only a placeholder) gives a screen reader nothing but an example text and a click on
/// the label does not focus the field (WCAG 1.3.1 / 3.3.2); the placeholder does not count as a name here.
/// </summary>
public static class LabelBinding
{
    /// <summary>Visible labels in <paramref name="scope"/> that name no control: no <c>for</c> pointing at an id there, nothing wrapped.</summary>
    public static IReadOnlyList<string> UnboundLabels(IElement scope)
    {
        var ids = scope.QuerySelectorAll("[id]").Select(e => e.Id).ToHashSet(StringComparer.Ordinal);

        return scope.QuerySelectorAll("label")
            .Where(label =>
            {
                var target = label.GetAttribute("for");
                var pointsAtAControl = !string.IsNullOrEmpty(target) && ids.Contains(target);
                var wrapsAControl = label.QuerySelector("input, select, textarea") is not null;
                return !pointsAtAControl && !wrapsAControl;
            })
            .Select(label => label.TextContent.Trim())
            .ToList();
    }

    /// <summary>Controls in <paramref name="scope"/> with no accessible name from a label, aria-label or aria-labelledby.</summary>
    public static IReadOnlyList<string> UnnamedControls(IElement scope)
    {
        var labelled = scope.QuerySelectorAll("label[for]").Select(l => l.GetAttribute("for")!).ToHashSet(StringComparer.Ordinal);

        return scope.QuerySelectorAll("input, select, textarea")
            .Where(control => control.GetAttribute("type") is not ("hidden" or "file"))
            .Where(control =>
            {
                var hasName = !string.IsNullOrWhiteSpace(control.GetAttribute("aria-label"))
                              || !string.IsNullOrWhiteSpace(control.GetAttribute("aria-labelledby"))
                              || (!string.IsNullOrEmpty(control.Id) && labelled.Contains(control.Id))
                              || control.Closest("label") is not null;
                return !hasName;
            })
            .Select(control => control.OuterHtml.Length > 120 ? control.OuterHtml[..120] : control.OuterHtml)
            .ToList();
    }
}
