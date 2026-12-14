using System.Text.RegularExpressions;

namespace Tabormat.Frontend.Tests.Accessibility;

/// <summary>Minimal reader of the frontend .razor markup for source-wide accessibility guards.</summary>
internal static class RazorMarkup
{
    public static IEnumerable<(string File, string Source)> Files() =>
        FrontendSource.MarkupFiles()
            .Where(f => f.EndsWith(".razor", StringComparison.Ordinal))
            .Select(f => (FrontendSource.Relative(f), File.ReadAllText(f)));

    public static IEnumerable<(int Line, string Tag)> OpeningTags(string source, string element)
    {
        foreach (Match m in Regex.Matches(source, $@"<{element}\b"))
        {
            var end = TagEnd(source, m.Index);
            yield return (LineOf(source, m.Index), source[m.Index..(end + 1)]);
        }
    }

    public static IEnumerable<(int Line, string Tag, string Inner)> Elements(string source, string element)
    {
        foreach (Match m in Regex.Matches(source, $@"<{element}\b"))
        {
            var end = TagEnd(source, m.Index);
            var close = source.IndexOf($"</{element}>", end, StringComparison.Ordinal);
            if (close < 0)
            {
                continue;
            }

            var inner = source[(end + 1)..close];
            if (!Regex.IsMatch(inner, $@"<{element}\b"))
            {
                yield return (LineOf(source, m.Index), source[m.Index..(end + 1)], inner);
            }
        }
    }

    /// <summary>Index of the '>' that closes the tag starting at <paramref name="start"/>, skipping quoted values and Razor parentheses.</summary>
    private static int TagEnd(string source, int start)
    {
        char? quote = null;
        var depth = 0;
        for (var i = start + 1; i < source.Length; i++)
        {
            var c = source[i];
            if (quote is not null)
            {
                if (c == quote)
                {
                    quote = null;
                }
            }
            else if (c is '"' or '\'')
            {
                quote = c;
            }
            else if (c == '(')
            {
                depth++;
            }
            else if (c == ')')
            {
                depth--;
            }
            else if (c == '>' && depth <= 0)
            {
                return i;
            }
        }

        throw new InvalidOperationException($"Unterminated tag at line {LineOf(source, start)}.");
    }

    private static int LineOf(string source, int index) => source.AsSpan(0, index).Count('\n') + 1;
}
