using System.Text;
using System.Text.RegularExpressions;

namespace Tabormat.Application.Services.InboundMail;

/// <summary>
/// The preview the list of the mailbox shows under the subject (B-280, D-103): the start of the text body, made once when the message is processed
/// so the list never reads the bodies. It is plain text and is shown as plain text (the body of a message is whatever the sender put there).
/// <list type="bullet">
/// <item>Quoted lines (<c>&gt;</c>) and the line that introduces a quotation (<c>Dne … napsal(a):</c>, <c>On … wrote:</c>) are skipped, so a reply
/// that quotes the whole thread still starts with what the sender wrote, whether he wrote above the quotation or below it.</item>
/// <item>The signature (<c>-- </c> on a line of its own) and a quoted original of Outlook (<c>-----Original Message-----</c>,
/// <c>-----Původní zpráva-----</c>) end the preview: nothing after them is the sender's new text.</item>
/// <item>Not recognised, so left as written: other signature styles (a line of underscores, "S pozdravem" …), the header block that follows an
/// Outlook "Od:/Odesláno:" separator without the "Original Message" line, a quotation without <c>&gt;</c>.</item>
/// <item>White space is collapsed to single spaces; the text is cut at <see cref="MaxLength"/> characters without splitting a surrogate pair and
/// an ellipsis is added when something was cut.</item>
/// </list>
/// </summary>
public static partial class InboundPreview
{
    /// <summary>The characters of the text the preview keeps (the ellipsis of a cut preview comes on top).</summary>
    public const int MaxLength = 140;

    public const string Ellipsis = "…";

    // "Dne 2. 12. 2026 10:00, Jan Novák <jan@x.cz> napsal(a):", "On Wed, Dec 2, 2026 at 10:00 AM Jan <jan@x.cz> wrote:"; "Am 02.12.2026 schrieb Jan:" is not
    // recognised. The sentence ends with a colon and is not too long (a line of the sender's own text rarely does both).
    [GeneratedRegex(@"^(On\s.{1,250}\swrote|.{1,250}\snapsal(\(a\)|a|o)?)\s*:$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AttributionLine();

    [GeneratedRegex(@"^\s*-{2,}\s*(Original Message|Původní (zpráva|e-mail))\s*-{2,}\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex OriginalMessageSeparator();

    /// <summary>The preview of a text body; empty when nothing of it is left (an empty body, only quotations, a body that starts with the signature).</summary>
    public static string Of(string? textBody) => Of(textBody, MaxLength);

    /// <summary>The same reading of a text body (quotations, the signature, white space) cut at <paramref name="maxLength"/> characters instead of <see cref="MaxLength"/>.</summary>
    public static string Of(string? textBody, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(textBody))
        {
            return string.Empty;
        }

        // Lines are read one by one and the reading stops as soon as enough text is there: a body can be hundreds of kilobytes.
        var text = new StringBuilder();
        var needed = maxLength + 1;
        foreach (var lineSpan in textBody.AsSpan().EnumerateLines())
        {
            var line = lineSpan.TrimEnd();
            if (IsSignatureDelimiter(line) || OriginalMessageSeparator().IsMatch(line))
            {
                break;
            }

            var trimmed = line.TrimStart();
            if (trimmed.IsEmpty || trimmed[0] == '>' || AttributionLine().IsMatch(trimmed))
            {
                continue;
            }

            AppendCollapsed(text, trimmed, needed);
            if (text.Length >= needed)
            {
                break;
            }
        }

        var collapsed = text.ToString().Trim();
        if (collapsed.Length <= maxLength)
        {
            return collapsed;
        }

        return InboundText.Truncate(collapsed, maxLength).TrimEnd() + Ellipsis;
    }

    // RFC 3676: "-- " on a line of its own; many clients drop the trailing space, so "--" counts too.
    private static bool IsSignatureDelimiter(ReadOnlySpan<char> line) => line is "--";

    // Every run of white space (the non-breaking space and the other Unicode spaces too) is one space, and a line is separated from the previous one by
    // one. Stops at <paramref name="limit"/> characters: the rest of a very long line is not read.
    private static void AppendCollapsed(StringBuilder text, ReadOnlySpan<char> line, int limit)
    {
        var pendingSpace = text.Length > 0;
        foreach (var c in line)
        {
            if (char.IsWhiteSpace(c))
            {
                pendingSpace = text.Length > 0;
                continue;
            }

            if (pendingSpace)
            {
                text.Append(' ');
                pendingSpace = false;
            }

            text.Append(c);
            if (text.Length >= limit)
            {
                return;
            }
        }
    }
}
