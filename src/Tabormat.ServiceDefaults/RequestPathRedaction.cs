using System.Text;

namespace Tabormat.ServiceDefaults;

/// <summary>
/// The paths of requests that carry a secret as a segment, as they may be written to a log or a trace (D-108). The id of an OAuth authorization request is in the
/// path of the SPA endpoints (<c>/api/oauth/requests/{id}</c>): whoever reads it while the request is open and is signed in could decide it, so it never reaches
/// a log line, an exception log or a span. What follows the id (<c>/approve</c>, <c>/deny</c>) stays, it tells what happened. The same goes for the token
/// of a signed document link (<c>/api/mcp/links/{token}</c>, D-113): while it lives it opens a document, so it is never written down, and for the token of a
/// one-time link to a backup of the instance (<c>/api/backups/download/{token}</c>), which opens all of its data.
/// </summary>
public static class RequestPathRedaction
{
    public const string Placeholder = "{redacted}";

    private static readonly string[] SecretSegmentAfter = ["/api/oauth/requests/", "/api/mcp/links/", "/api/backups/download/"];

    /// <summary>
    /// Where an id can stand in a text: the path of the SPA endpoints and the fragment of the consent page (<c>/pripojeni-ai#request={id}</c>), which the redirect
    /// to it carries and ASP.NET Core writes to the log at Debug (<c>Executing RedirectResult, redirecting to …</c>), and the ticket of a sign-in with Google in
    /// the fragment of the page the callback redirects to (<c>/auth/google#ticket={ticket}</c>).
    /// </summary>
    private static readonly string[] SecretTextAfter = [.. SecretSegmentAfter, "#request=", "#ticket="];

    /// <summary>
    /// The text with the id replaced wherever such a request is named in it, whatever stands around it: a whole URL (<c>http://host/api/oauth/requests/…</c>),
    /// the address of the consent page, a message that quotes the path, a path with a query. The id ends at <c>/</c>, <c>?</c>, <c>#</c>, <c>&amp;</c>, a space, a
    /// quote or the end of the text. For the values of log properties, where the hosting of ASP.NET Core and the libraries put the path under names that nobody
    /// can list.
    /// </summary>
    public static string RedactText(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return text ?? string.Empty;
        }

        var result = text;
        foreach (var prefix in SecretTextAfter)
        {
            var builder = new StringBuilder(result.Length);
            var position = 0;
            while (result.IndexOf(prefix, position, StringComparison.OrdinalIgnoreCase) is var at and >= 0)
            {
                var segmentStart = at + prefix.Length;
                var segmentEnd = segmentStart;
                while (segmentEnd < result.Length && result[segmentEnd] is not ('/' or '?' or '#' or '&' or ' ' or '"' or '\'' or '\r' or '\n' or '\t'))
                {
                    segmentEnd++;
                }

                builder.Append(result, position, segmentStart - position);
                builder.Append(Placeholder);
                position = segmentEnd;
            }

            builder.Append(result, position, result.Length - position);
            result = builder.ToString();
        }

        return result;
    }

    public static string Redact(string? path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return path ?? string.Empty;
        }

        foreach (var prefix in SecretSegmentAfter)
        {
            if (path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                var rest = path[prefix.Length..];
                var slash = rest.IndexOf('/');
                return path[..prefix.Length] + Placeholder + (slash >= 0 ? rest[slash..] : string.Empty);
            }
        }

        return path;
    }
}
