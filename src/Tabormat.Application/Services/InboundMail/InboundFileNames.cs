using System.Globalization;
using System.Text;
using MimeKit;

namespace Tabormat.Application.Services.InboundMail;

/// <summary>
/// The name an attachment of an inbound message is shown and downloaded under (D-096). The sender chose the name freely: a path
/// (<c>..\..\x.exe</c>), control characters, a right-to-left override that turns <c>invoice-fdp.exe</c> into
/// <c>invoice-exe.pdf</c> on the screen, a name of 4 000 characters, no name at all. What comes out has no path, no control or
/// invisible formatting character, none of the characters Windows refuses, is at most 255 characters and is never empty. The part
/// is not stored under this name anywhere (it is read from the raw message), so this is about what the organizer sees and the
/// browser saves.
/// </summary>
public static class InboundFileNames
{
    public const int MaxLength = 255;

    private const int MaxExtensionLength = 20;

    private static readonly HashSet<string> ReservedDeviceNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    /// <param name="name">The name the sender gave (decoded by MimeKit), or null / empty / unusable.</param>
    /// <param name="ordinal">The place of the attachment among the attachments of the message from 1; the name of a nameless one is <c>priloha-{ordinal}</c>.</param>
    /// <param name="mimeType">The type of the part; gives the extension of a nameless one when it is a known type (<c>priloha-2.eml</c>).</param>
    public static string Sanitize(string? name, int ordinal, string? mimeType)
    {
        var clean = Clean(name);
        if (clean.Length == 0)
        {
            var extension = mimeType is not null && MimeTypes.TryGetExtension(mimeType, out var known) ? known : string.Empty;
            return $"priloha-{ordinal.ToString(CultureInfo.InvariantCulture)}{extension}";
        }

        // Windows reserves the device names with any extension: CON.txt and LPT3.tar.gz are devices, so it is what is before the first dot.
        var firstDot = clean.IndexOf('.');
        var stem = (firstDot < 0 ? clean : clean[..firstDot]).TrimEnd(' ');
        if (ReservedDeviceNames.Contains(stem))
        {
            clean = "_" + clean;
        }

        return Shorten(clean);
    }

    private static string Clean(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return string.Empty;
        }

        // Only the last segment: a path of either kind is the sender's wish, not a name.
        var lastSegment = name[(name.LastIndexOfAny(['/', '\\']) + 1)..];

        var clean = new StringBuilder(lastSegment.Length);
        foreach (var rune in lastSegment.EnumerateRunes())
        {
            switch (Rune.GetUnicodeCategory(rune))
            {
                // Control, format (a right-to-left override, a zero-width joiner), separators of lines and paragraphs,
                // a surrogate that is no character and a code point nobody has given a meaning.
                case UnicodeCategory.Control:
                case UnicodeCategory.Format:
                case UnicodeCategory.LineSeparator:
                case UnicodeCategory.ParagraphSeparator:
                case UnicodeCategory.Surrogate:
                case UnicodeCategory.OtherNotAssigned:
                    break;
                default:
                    clean.Append(rune.Value is '<' or '>' or ':' or '"' or '|' or '?' or '*' ? "_" : rune.ToString());
                    break;
            }
        }

        // No dots or spaces at the ends (Windows drops them), so the name cannot end up as ".." or as a hidden file.
        return clean.ToString().Trim(' ', '.');
    }

    // At most 255 characters, the extension (what follows the last dot, if it is short) kept.
    private static string Shorten(string name)
    {
        if (name.Length <= MaxLength)
        {
            return name;
        }

        var dot = name.LastIndexOf('.');
        var hasExtension = dot > 0 && name.Length - dot <= MaxExtensionLength;
        var extension = hasExtension ? name[dot..] : string.Empty;
        var stem = hasExtension ? name[..dot] : name;
        return InboundText.Truncate(stem, MaxLength - extension.Length) + extension;
    }
}
