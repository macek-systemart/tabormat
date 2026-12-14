using System.Globalization;
using System.Text;

namespace Tabormat.Application.Services.InboundMail;

/// <summary>
/// What a string from a received message must go through before it is stored (D-096). The text of a message is whatever the sender
/// put there, and PostgreSQL refuses some of it: <c>text</c> and <c>jsonb</c> cannot hold NUL, and an unpaired surrogate (a
/// decoder that stopped in the middle of a character) cannot be written as UTF-8. EF InMemory accepts both, so only a test against
/// PostgreSQL shows the failure.
/// </summary>
public static class InboundText
{
    /// <summary>
    /// NUL removed, an unpaired surrogate replaced by U+FFFD. With <paramref name="singleLine"/> every control character
    /// (a line break included) becomes a space and the ends are trimmed: a subject or a name is one line.
    /// </summary>
    public static string Clean(string? value, bool singleLine)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        var clean = new StringBuilder(value.Length);
        for (var i = 0; i < value.Length; i++)
        {
            var c = value[i];
            if (c == '\0')
            {
                continue;
            }

            if (char.IsHighSurrogate(c))
            {
                if (i + 1 < value.Length && char.IsLowSurrogate(value[i + 1]))
                {
                    clean.Append(c).Append(value[++i]);
                }
                else
                {
                    clean.Append('�');
                }
            }
            else if (char.IsLowSurrogate(c))
            {
                clean.Append('�');
            }
            else if (singleLine && (char.IsControl(c) || char.GetUnicodeCategory(c) is UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator))
            {
                clean.Append(' ');
            }
            else
            {
                clean.Append(c);
            }
        }

        return singleLine ? clean.ToString().Trim() : clean.ToString();
    }

    /// <summary>The first <paramref name="maxLength"/> characters, not splitting a surrogate pair.</summary>
    public static string Truncate(string value, int maxLength)
    {
        if (value.Length <= maxLength)
        {
            return value;
        }

        var cut = maxLength;
        if (cut > 0 && char.IsHighSurrogate(value[cut - 1]))
        {
            cut--;
        }

        return value[..cut];
    }
}
