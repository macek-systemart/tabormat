using System.Text.RegularExpressions;

namespace Tabormat.Shared;

/// <summary>
/// The variables of a quick reply and of a bulk e-mail (D-125): <c>{{childName}}</c>, <c>{{guardianName}}</c>, <c>{{campName}}</c>, <c>{{campTerm}}</c>, <c>{{missingItems}}</c> and
/// <c>{{applicationUrl}}</c>. One list for the server that fills them in per recipient and for the editors that warn about a name nobody fills in: a variable that is not in the list is left in
/// the text as it is (the recipient would read it), so the editor names it before the text is sent.
/// </summary>
public static partial class ReplyVariables
{
    public const string ChildName = "childName";
    public const string GuardianName = "guardianName";
    public const string CampName = "campName";
    public const string CampTerm = "campTerm";
    public const string MissingItems = "missingItems";
    public const string ApplicationUrl = "applicationUrl";

    /// <summary>The names, in the order the editors list them.</summary>
    public static readonly IReadOnlyList<string> Names = [ChildName, GuardianName, CampName, CampTerm, MissingItems, ApplicationUrl];

    /// <summary>The longest subject of an e-mail (the limit of the form of a bulk e-mail): a subject with its variables filled in is cut to it.</summary>
    public const int SubjectMaxLength = 200;

    [GeneratedRegex(@"\{\{\s*([A-Za-z][A-Za-z0-9_]*)\s*\}\}", RegexOptions.CultureInvariant)]
    private static partial Regex Placeholder();

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant)]
    private static partial Regex Whitespace();

    // The name of the guardian with the comma that joins it to the sentence: the one before it, or the one after it at the beginning of a line.
    [GeneratedRegex(@"^[ \t]*\{\{\s*guardianName\s*\}\}[ \t]*,?[ \t]*|,?[ \t]*\{\{\s*guardianName\s*\}\}", RegexOptions.CultureInvariant | RegexOptions.Multiline)]
    private static partial Regex JoinedGuardianName();

    /// <summary>Whether <paramref name="text"/> uses at least one of <see cref="Names"/>; a text that does not is the same for every recipient.</summary>
    public static bool Uses(string? text) =>
        !string.IsNullOrEmpty(text) && Placeholder().Matches(text).Any(m => Names.Contains(m.Groups[1].Value, StringComparer.Ordinal));

    /// <summary>The names of <see cref="Names"/> that <paramref name="text"/> uses, each once, in the order of <see cref="Names"/>: what is still in a text after the variables were filled in is what nobody filled in.</summary>
    public static IReadOnlyList<string> Used(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return [];
        }

        var used = Placeholder().Matches(text).Select(m => m.Groups[1].Value).ToHashSet(StringComparer.Ordinal);
        return [.. Names.Where(used.Contains)];
    }

    /// <summary>The names used in <paramref name="text"/> that are not one of <see cref="Names"/>, each once, in the order they appear.</summary>
    public static IReadOnlyList<string> Unknown(string? text) =>
        string.IsNullOrEmpty(text)
            ? []
            : [.. Placeholder().Matches(text).Select(m => m.Groups[1].Value).Where(n => !Names.Contains(n, StringComparer.Ordinal)).Distinct(StringComparer.Ordinal)];

    /// <summary>
    /// The text without the name of the guardian where the application has none (an event need not ask for it): the greeting „Dobrý den, {{guardianName}},“ then reads „Dobrý den,“ and
    /// not „Dobrý den, ,“. A text whose values have a name, or do not say anything about it, stays as it is.
    /// </summary>
    public static string DropEmptyGuardianName(string text, IReadOnlyDictionary<string, string> values) =>
        values.TryGetValue(GuardianName, out var name) && string.IsNullOrWhiteSpace(name) ? JoinedGuardianName().Replace(text, string.Empty) : text;

    /// <summary>
    /// The text with every known variable replaced by its value; a known variable without a value is replaced by nothing (or, with <paramref name="keepUnfilled"/>, stays), an unknown one
    /// stays. A value that itself contains a variable is not filled in again (the values are text of parents).
    /// </summary>
    public static string Render(string? text, IReadOnlyDictionary<string, string> values, bool keepUnfilled = false) =>
        string.IsNullOrEmpty(text)
            ? string.Empty
            : Placeholder().Replace(DropEmptyGuardianName(text, values), m =>
            {
                var name = m.Groups[1].Value;
                if (!Names.Contains(name, StringComparer.Ordinal))
                {
                    return m.Value;
                }

                return values.TryGetValue(name, out var value) ? value : keepUnfilled ? m.Value : string.Empty;
            });

    /// <summary>
    /// A subject with its variables filled in, as one line of at most <see cref="SubjectMaxLength"/> characters: a value that has several lines (the list of what is missing, a name a parent typed) would
    /// otherwise break the header of the e-mail, and a long one would make a subject the form itself refuses.
    /// </summary>
    public static string RenderSubject(string? text, IReadOnlyDictionary<string, string> values)
    {
        var line = Whitespace().Replace(Render(text, values), " ").Trim();
        if (line.Length <= SubjectMaxLength)
        {
            return line;
        }

        var end = char.IsHighSurrogate(line[SubjectMaxLength - 1]) ? SubjectMaxLength - 1 : SubjectMaxLength;
        return line[..end].TrimEnd();
    }
}
