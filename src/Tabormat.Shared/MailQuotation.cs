using System.Text;
using System.Text.RegularExpressions;

namespace Tabormat.Shared;

/// <summary>A part of the plain text of an e-mail: what its sender wrote, or the older message he quoted.</summary>
public sealed record MailTextPart(string Text, bool IsQuoted);

/// <summary>
/// The quotations in the plain text of an e-mail, for the preview of the mailbox (which skips them) and for the page of a conversation (which collapses them, because the quoted message stands above).
/// Recognised are quoted lines (<c>&gt;</c>) with the line that introduces them (<c>Dne … napsal(a):</c>, <c>On … wrote:</c>), and the original a client puts under the answer without a mark
/// of its lines: after <c>-----Original Message-----</c> or <c>-----Původní zpráva-----</c> and after the header block of Outlook (<c>Od: … Odesláno: … Předmět: …</c>). Everything else is the sender's.
/// </summary>
public static partial class MailQuotation
{
    /// <summary>The most parts a text is divided into: one with more (a hostile e-mail of lines in turn) is left whole, the page would draw an element for each.</summary>
    public const int MaxParts = 200;

    // The header block of Outlook has From, Sent, To, Cc and Subject; the date and the subject have to come within these lines after the sender.
    private const int HeaderBlockLines = 8;

    // A client wraps the line that introduces a quotation ("On Wed, … <jan@x.cz>" / "wrote:").
    private const int AttributionLines = 3;

    // "Dne 2. 12. 2026 10:00, Jan Novák <jan@x.cz> napsal(a):", "On Wed, Dec 2, 2026 at 10:00 AM Jan <jan@x.cz> wrote:"; "Am 02.12.2026 schrieb Jan:" is not
    // recognised. The sentence ends with a colon and is not too long (a line of the sender's own text rarely does both).
    [GeneratedRegex(@"^(On\s.{1,250}\swrote|.{1,250}\snapsal(\(a\)|a|o)?)\s*:$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AttributionLine();

    [GeneratedRegex(@"^\s*-{2,}\s*(Original Message|Původní (zpráva|e-mail))\s*-{2,}\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex OriginalMessageSeparator();

    [GeneratedRegex(@"^\s*\*?(From|Od)\s*:\*?\s*\S", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex HeaderFrom();

    [GeneratedRegex(@"^\s*\*?(Sent|Date|Odesláno|Datum)\s*:\*?\s*\S", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex HeaderDate();

    [GeneratedRegex(@"^\s*\*?(Subject|Předmět)\s*:", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex HeaderSubject();

    [GeneratedRegex(@"^\s*_{5,}\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex Rule();

    /// <summary>The line (without white space around it) introduces a quotation.</summary>
    public static bool IsAttribution(ReadOnlySpan<char> line) => AttributionLine().IsMatch(line);

    /// <summary>The line starts the original message a client put under the answer.</summary>
    public static bool IsOriginalMessageSeparator(ReadOnlySpan<char> line) => OriginalMessageSeparator().IsMatch(line);

    /// <summary>
    /// The text in the order it was written, own and quoted parts in turn, so an answer written between the quoted lines stays where it belongs. Empty lines around a part are left out;
    /// a text without a quotation is one part, exactly as it came, and so is a text of more than <see cref="MaxParts"/> parts. Empty for a text with nothing in it.
    /// </summary>
    public static IReadOnlyList<MailTextPart> Split(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return [];
        }

        var lines = text.ReplaceLineEndings("\n").Split('\n');
        var quoted = new bool[lines.Length];
        for (var i = 0; i < lines.Length; i++)
        {
            if (IsOriginalMessageSeparator(lines[i]) || IsHeaderBlock(lines, i))
            {
                Array.Fill(quoted, true, i, lines.Length - i);
                break;
            }

            quoted[i] = IsMarked(lines[i]);
            if (quoted[i] && (i == 0 || !quoted[i - 1]))
            {
                MarkIntroduction(lines, quoted, i);
            }
        }

        if (!quoted.Contains(true))
        {
            return [new MailTextPart(text, false)];
        }

        var parts = new List<(StringBuilder Text, bool IsQuoted)>();
        for (var start = 0; start < lines.Length;)
        {
            var end = start;
            while (end < lines.Length && quoted[end] == quoted[start])
            {
                end++;
            }

            Add(parts, string.Join('\n', lines[start..end]).Trim('\n'), quoted[start]);
            if (parts.Count > MaxParts)
            {
                return [new MailTextPart(text, false)];
            }

            start = end;
        }

        return [.. parts.Select(part => new MailTextPart(part.Text.ToString(), part.IsQuoted))];
    }

    private static bool IsMarked(string line) => line.AsSpan().TrimStart() is ['>', ..];

    // Back from the first quoted line over empty lines: the line before it, possibly wrapped, can be the introduction.
    private static void MarkIntroduction(string[] lines, bool[] quoted, int first)
    {
        var last = first - 1;
        while (last >= 0 && !quoted[last] && string.IsNullOrWhiteSpace(lines[last]))
        {
            last--;
        }

        var sentence = string.Empty;
        for (var start = last; start >= 0 && start > last - AttributionLines && !quoted[start] && !string.IsNullOrWhiteSpace(lines[start]); start--)
        {
            sentence = $"{lines[start].Trim()} {sentence}".TrimEnd();
            if (IsAttribution(sentence))
            {
                Array.Fill(quoted, true, start, first - start);
                return;
            }
        }
    }

    private static bool IsHeaderBlock(string[] lines, int index)
    {
        // The rule Outlook draws above the block goes with it.
        var from = Rule().IsMatch(lines[index]) ? index + 1 : index;
        if (from >= lines.Length || !HeaderFrom().IsMatch(lines[from]))
        {
            return false;
        }

        var block = lines.AsSpan(from + 1, Math.Min(HeaderBlockLines, lines.Length - from - 1));
        bool date = false, subject = false;
        foreach (var line in block)
        {
            date |= HeaderDate().IsMatch(line);
            subject |= HeaderSubject().IsMatch(line);
        }

        return date && subject;
    }

    // Two quotations with nothing but empty lines between them are one. Appended to what is there: a hostile text has a hundred thousand of them.
    private static void Add(List<(StringBuilder Text, bool IsQuoted)> parts, string text, bool isQuoted)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        if (parts is [.., var last] && last.IsQuoted == isQuoted)
        {
            last.Text.Append("\n\n").Append(text);
            return;
        }

        parts.Add((new StringBuilder(text), isQuoted));
    }
}
