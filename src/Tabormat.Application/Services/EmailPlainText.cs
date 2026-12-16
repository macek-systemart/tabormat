using System.Net;
using System.Text.RegularExpressions;

namespace Tabormat.Application.Services;

/// <summary>
/// The plain text of an e-mail the platform writes as HTML. One converter for the text part of the sent message (the sender) and for the text the history of an
/// application keeps (<see cref="SentEmailLog"/>), so what the organizer reads later is what the parent got.
/// </summary>
public static class EmailPlainText
{
    private const RegexOptions TextOptions =
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    // <a href="…">…</a> with a quoted address; the text may hold other tags (a bold name), never another link (a link in a link is no link).
    private static readonly Regex HtmlLink = new(
        """<a\b[^>]*?\bhref\s*=\s*(?:"(?<url>[^"]*)"|'(?<url>[^']*)')[^>]*>(?<text>(?:(?!</a\s*>).)*)</a\s*>""",
        TextOptions | RegexOptions.Singleline);

    private static readonly Regex AnyHtmlTag = new("<[^>]+>");

    /// <summary>The text of an e-mail with the HTML body <paramref name="html"/>: what the text part of the sent message carries.</summary>
    public static string FromHtml(string? html)
    {
        if (string.IsNullOrEmpty(html)) return string.Empty;

        var text = html;

        // The head (its <title> is the camp name), styles and scripts are not content: without this the title was glued
        // to the first line of the body.
        text = Regex.Replace(text, @"<(head|style|script)\b[^>]*>.*?</\1\s*>", string.Empty,
            RegexOptions.IgnoreCase | RegexOptions.Singleline);

        // A link with an address the reader can use outside the mail reads „text (address)“ (D-107: a signature of links is read in the text part
        // too); where the text is the address (or the same after the scheme, a leading "www." and a closing slash), once. A mail or phone link is its text. Relative
        // and other addresses mean nothing in a text part and stay the text.
        text = HtmlLink.Replace(text, match => LinkAsText(WebUtility.HtmlDecode(match.Groups["url"].Value), match.Groups["text"].Value));

        // Table cells of one row stay on one line, separated by a space („Částka k úhradě 4 500,00 Kč“), not glued together
        text = Regex.Replace(text, @"</t[dh]>", " ", RegexOptions.IgnoreCase);

        // Replace <br> with newlines
        text = Regex.Replace(text, @"<br\s*/?>", "\n", RegexOptions.IgnoreCase);

        // Add newlines after block-level closing tags
        text = Regex.Replace(text, @"</(?:p|div|tr|h[1-6]|li|table)>", "\n", RegexOptions.IgnoreCase);

        // Add separator before <hr> (with attributes too: the divider of the default signature carries a style)
        text = Regex.Replace(text, @"<hr\b[^>]*>", "\n---\n", RegexOptions.IgnoreCase);

        // Strip remaining tags
        text = AnyHtmlTag.Replace(text, string.Empty);

        // Decode HTML entities
        text = WebUtility.HtmlDecode(text);

        // A cell separator at the end of a line (the last cell of a row) is not content
        text = Regex.Replace(text, @"[ \t]+\n", "\n");

        // Collapse multiple blank lines into at most two newlines
        text = Regex.Replace(text, @"\n{3,}", "\n\n");

        return text.Trim();
    }

    // The result goes through the tag stripping that follows, so the text and the address are written as the HTML they were: the address is
    // encoded again, and a "<" in it (it cannot be in a valid address) cannot start a tag.
    private static string LinkAsText(string url, string innerHtml)
    {
        var visible = WebUtility.HtmlDecode(AnyHtmlTag.Replace(innerHtml, string.Empty)).Trim();
        var trimmed = url.Trim();

        if (trimmed.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase) || trimmed.StartsWith("tel:", StringComparison.OrdinalIgnoreCase))
        {
            return visible.Length > 0 ? innerHtml : WebUtility.HtmlEncode(trimmed[(trimmed.IndexOf(':') + 1)..]);
        }

        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            return innerHtml;
        }

        var address = WebUtility.HtmlEncode(trimmed);
        if (visible.Length == 0)
        {
            return address;
        }

        // The text of a link that shows its address is not repeated in brackets, whether it is written with the scheme and "www." or without them:
        // "www.tabor.cz" for "https://www.tabor.cz/" is the address once.
        return string.Equals(BareAddress(visible), BareAddress(trimmed), StringComparison.OrdinalIgnoreCase) ? innerHtml : $"{innerHtml} ({address})";
    }

    // An address without the scheme, a leading "www." and the closing slashes: what the person reads as "the address".
    private static string BareAddress(string value)
    {
        var bare = value.Trim();
        var scheme = bare.IndexOf("://", StringComparison.Ordinal);
        if (scheme >= 0)
        {
            bare = bare[(scheme + 3)..];
        }

        return (bare.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? bare[4..] : bare).TrimEnd('/');
    }
}
