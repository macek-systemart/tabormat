using System.Text.RegularExpressions;

namespace Tabormat.Application.Services;

/// <summary>
/// The <c>{{name}}</c> placeholders of an e-mail template. One definition for the renderer (which replaces them when an
/// e-mail is sent) and for saving a camp template (which refuses names the e-mail could not fill in).
/// </summary>
public static partial class EmailTemplatePlaceholders
{
    [GeneratedRegex(@"\{\{(\w+)\}\}")]
    public static partial Regex Pattern();

    /// <summary>The distinct names of the placeholders in the texts (<c>{{campName}}</c> → <c>campName</c>).</summary>
    public static IEnumerable<string> Names(params string[] texts) =>
        texts.SelectMany(text => Pattern().Matches(text).Select(match => match.Groups[1].Value)).Distinct();

    /// <summary>The distinct placeholders of the texts, as written (<c>{{name}}</c>), whose name is not in <paramref name="allowed"/>.</summary>
    public static List<string> Unknown(IEnumerable<string> allowed, params string[] texts)
    {
        var known = new HashSet<string>(allowed, StringComparer.Ordinal);
        return texts
            .SelectMany(text => Pattern().Matches(text))
            .Where(match => !known.Contains(match.Groups[1].Value))
            .Select(match => match.Value)
            .Distinct()
            .ToList();
    }
}
