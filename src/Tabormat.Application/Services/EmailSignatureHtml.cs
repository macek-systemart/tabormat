using Tabormat.Application.Interfaces;

namespace Tabormat.Application.Services;

/// <summary>Where the signature of an organizer's e-mail goes when the e-mail has no <c>{{signature}}</c> of its own (D-107).</summary>
public static class EmailSignatureHtml
{
    public const string TemplateVariable = "signature";

    /// <summary>
    /// <paramref name="bodyHtml"/> with <paramref name="signatureHtml"/> (already sanitized) at its end; a body that is a whole document gets it before the
    /// last <c>&lt;/body&gt;</c>. <paramref name="separate"/> puts a blank line between a body that is plain text (a text template, a fallback text, a
    /// reply) and the signature. No signature (null or empty) leaves the body as it is.
    /// </summary>
    public static string Append(string bodyHtml, string? signatureHtml, bool separate)
    {
        if (string.IsNullOrEmpty(signatureHtml))
        {
            return bodyHtml;
        }

        var addition = separate ? $"<br>\n<br>\n{signatureHtml}" : signatureHtml;
        var close = bodyHtml.LastIndexOf("</body>", StringComparison.OrdinalIgnoreCase);
        return close < 0 ? bodyHtml + addition : bodyHtml.Insert(close, addition);
    }

    /// <summary>
    /// The plain fallback text of an e-mail whose template could not be rendered, with the signature of the camp's organizer below it. The fallback is
    /// sent as HTML (its values are encoded), and the signature goes after a blank line.
    /// </summary>
    public static async Task<string> AppendSignatureAsync(
        this IEmailTemplateRenderer renderer, string fallbackBodyHtml, Guid campId, CancellationToken cancellationToken = default) =>
        Append(fallbackBodyHtml, await renderer.GetSignatureHtmlAsync(campId, cancellationToken), separate: true);
}
