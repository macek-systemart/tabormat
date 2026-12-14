using System.Text.RegularExpressions;

namespace Tabormat.Infrastructure.MailSending;

/// <summary>
/// The id an SMTP server names in its answer to the end of the message (D-089, D-095): Amazon SES answers <c>Ok 0102018e…-000000</c> and
/// replaces the <c>Message-ID</c> of the message with its own, so a reply that names that id in <c>In-Reply-To</c> can only be matched with
/// this one. Postfix and most others answer <c>queued as 4B8F1A1234</c>. The answer of a server the organizer named is not trusted, so
/// only a short id of safe characters is taken, anything else gives null. The id has no <c>@</c>: a server that echoes the recipient
/// in its answer must not get an address into an event and the database through here.
/// </summary>
internal static partial class ProviderMessageIdParser
{
    // "Ok 01000189…" (SES, with an optional "250" and enhanced status in front) or "queued as ABC123" (Postfix and the like); an id has a digit,
    // so a word after "Ok" is not taken for one.
    [GeneratedRegex(@"(?:queued\s+as|^\s*(?:250\s+)?(?:2\.0\.0\s+)?ok:?)\s+<?(?<id>(?=\S*\d)[A-Za-z0-9][A-Za-z0-9._=+\-]{7,127})>?\s*$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex IdPattern();

    internal static string? Parse(string? responseText)
    {
        if (string.IsNullOrWhiteSpace(responseText) || responseText.Length > 512)
        {
            return null;
        }

        var match = IdPattern().Match(responseText.Trim());
        return match.Success ? match.Groups["id"].Value : null;
    }
}
