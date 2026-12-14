using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Extensions.FileProviders;

namespace Tabormat.Api.Hosting;

/// <summary>
/// The Content-Security-Policy of the pages of the frontend (D-041), the one the API sends with the static files and the fallback to <c>index.html</c>;
/// the responses of the API itself keep their own, stricter one (<see cref="Middleware.SecurityHeadersMiddleware"/>).
/// <para>
/// Scripts only from the own origin (+ <c>'wasm-unsafe-eval'</c> for the .NET WebAssembly runtime and the hash of the inline importmap), no eval and no
/// inline script. <c>style-src</c> has <c>'unsafe-inline'</c> because Blazor components render <c>style="…"</c>. <c>frame-src data:</c> are the previews of
/// PDF files (a data: URL); the preview of an e-mail template is a <c>srcdoc</c>, which <c>frame-src</c> does not cover. The frontend and the API are one
/// origin, so <c>'self'</c> is also where the API images and requests go.
/// </para>
/// <para>
/// The publish of the frontend puts one inline <c>&lt;script type="importmap"&gt;</c> into <c>index.html</c> (the fingerprints of the runtime files). The
/// policy allows it by the hash of its content, which changes with every build. The hash is computed from the <c>index.html</c> that this host serves
/// (the published one, or in Development the one of the static web assets), so it cannot be stale: a stale hash makes the browser block the importmap and the
/// application does not load (a blank page).
/// </para>
/// </summary>
public static partial class FrontendContentSecurityPolicy
{
    public const string IndexFile = "index.html";

    [GeneratedRegex("""<script type="importmap">(?<body>.*?)</script>""", RegexOptions.Singleline)]
    private static partial Regex ImportMap();

    /// <summary>
    /// The CSP source (<c>'sha256-…'</c>) of the inline importmap of <paramref name="indexHtml"/>, null when the page has no non-empty one. The hash is of the
    /// text between the tags, as the browser hashes it: the line ends are LF (the HTML parser turns CRLF and CR into LF).
    /// </summary>
    public static string? ImportMapSource(string indexHtml)
    {
        var match = ImportMap().Match(indexHtml);
        if (!match.Success || match.Groups["body"].Length == 0)
        {
            return null;
        }

        var body = match.Groups["body"].Value.Replace("\r\n", "\n").Replace('\r', '\n');
        return $"'sha256-{Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(body)))}'";
    }

    /// <summary>The policy; <paramref name="importMapSource"/> is what <see cref="ImportMapSource"/> returned, or null for a page without an importmap.</summary>
    public static string Build(string? importMapSource) =>
        "default-src 'self'; " +
        $"script-src 'self' 'wasm-unsafe-eval'{(importMapSource is null ? "" : " " + importMapSource)}; " +
        "style-src 'self' 'unsafe-inline'; img-src 'self' data: blob:; font-src 'self'; connect-src 'self'; frame-src data:; object-src 'none'; " +
        "base-uri 'self'; form-action 'self'; frame-ancestors 'none'; manifest-src 'self'";

    /// <summary>
    /// The policy for the <c>index.html</c> that <paramref name="webRoot"/> serves. A host without the frontend (the tests of the API alone, the generation of the
    /// OpenAPI document) has none, and neither is it a page then; <paramref name="log"/> is told what is wrong when the page is there without the importmap.
    /// </summary>
    public static string ForWebRoot(IFileProvider webRoot, ILogger log)
    {
        var file = webRoot.GetFileInfo(IndexFile);
        if (!file.Exists)
        {
            log.LogWarning("The frontend is not served: {File} is not in the web root. Responses of the static files carry the policy without an importmap hash.", IndexFile);
            return Build(null);
        }

        using var reader = new StreamReader(file.CreateReadStream(), Encoding.UTF8);
        var source = ImportMapSource(reader.ReadToEnd());
        if (source is null)
        {
            log.LogWarning("{File} has no inline importmap (an unpublished frontend?); the application would not load in a browser.", IndexFile);
        }

        return Build(source);
    }
}
