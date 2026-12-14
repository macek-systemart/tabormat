using System.Globalization;
using System.Text;

namespace Tabormat.Application.Security;

/// <summary>
/// The text an anonymous OAuth client supplies about itself (name, home page) and the consent screen shows to a user (D-108). It is cleaned before it
/// is stored: a name with control or format characters (a right-to-left override, a zero-width space, a line break) could make the consent screen
/// show something else than it holds, or hide the end of a longer name.
/// </summary>
public static class OAuthClientText
{
    public const string UnknownName = "Neznámá aplikace";

    /// <summary>
    /// A character that draws as nothing whatever its category (the Unicode property <c>Default_Ignorable_Code_Point</c>): the fillers of Hangul (they are letters),
    /// the Mongolian and the ordinary variation selectors, the tag characters, the combining grapheme joiner. A name with one in it reads like the name without,
    /// so it could hide a vendor's name from a comparison. The format characters among them are removed by their category as well.
    /// </summary>
    public static bool IsDefaultIgnorable(Rune rune) => rune.Value is
        0x00AD or 0x034F or 0x061C or 0x115F or 0x1160 or (>= 0x17B4 and <= 0x17B5) or (>= 0x180B and <= 0x180F) or (>= 0x200B and <= 0x200F) or (>= 0x202A and <= 0x202E)
        or (>= 0x2060 and <= 0x206F) or 0x3164 or (>= 0xFE00 and <= 0xFE0F) or 0xFEFF or 0xFFA0 or (>= 0xFFF0 and <= 0xFFF8) or (>= 0x1BCA0 and <= 0x1BCA3)
        or (>= 0x1D173 and <= 0x1D17A) or (>= 0xE0000 and <= 0xE0FFF);

    /// <summary>The name without control, format, default-ignorable and separator characters, runs of spaces collapsed, at most <paramref name="maxLength"/> characters; <see cref="UnknownName"/> when nothing remains.</summary>
    public static string CleanName(string? value, int maxLength = 100)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return UnknownName;
        }

        var text = new StringBuilder(value.Length);
        var lastWasSpace = true;
        foreach (var rune in value.EnumerateRunes())
        {
            var category = Rune.GetUnicodeCategory(rune);
            if (category is UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator
                or UnicodeCategory.PrivateUse or UnicodeCategory.OtherNotAssigned or UnicodeCategory.Surrogate
                || IsDefaultIgnorable(rune))
            {
                continue;
            }

            if (category == UnicodeCategory.SpaceSeparator)
            {
                if (!lastWasSpace)
                {
                    text.Append(' ');
                    lastWasSpace = true;
                }

                continue;
            }

            text.Append(rune.ToString());
            lastWasSpace = false;
        }

        var cleaned = text.ToString().TrimEnd();
        if (cleaned.Length > maxLength)
        {
            // Never cut a surrogate pair in half.
            var cut = char.IsHighSurrogate(cleaned[maxLength - 1]) ? maxLength - 1 : maxLength;
            cleaned = cleaned[..cut].TrimEnd();
        }

        return cleaned.Length == 0 ? UnknownName : cleaned;
    }

    /// <summary>The home page of a client when it is a plain absolute https address of at most <paramref name="maxLength"/> characters (no user name); else null. It is only shown, never requested.</summary>
    public static string? CleanClientUri(string? value, int maxLength = 512) =>
        value is { Length: > 0 } && value.Length <= maxLength
        && value.All(c => c > ' ' && c <= '~')
        && Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps && uri.UserInfo.Length == 0
            ? value
            : null;
}
