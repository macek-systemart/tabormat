using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Net.Http.Headers;
using Tabormat.Application.Interfaces;
using Tabormat.Shared.Branding;

namespace Tabormat.Api.Controllers;

/// <summary>
/// The brand of the instance as the browser loads it, not as the SPA reads it, so it is not part of the API contract (no client of the SPA calls it):
/// <c>branding.css</c>, the colours of the brand, linked by <c>index.html</c> right after <c>css/app.css</c> (render-blocking, so the default green never
/// flashes; empty without a brand), and <c>manifest.webmanifest</c>, the manifest of the installed application with the name of the organization. Anonymous on
/// purpose: both are public (the brand is on every public page) and the sign-in page needs them. Both are revalidated on every load (<c>no-cache</c> with an
/// ETag of the content), so a changed brand is there with the next page load.
/// </summary>
[ApiController]
[Route("api/system")]
[AllowAnonymous]
[ApiExplorerSettings(IgnoreApi = true)]
public class BrandingController(IBrandingService branding) : ControllerBase
{
    /// <summary>The name of the software, the name of an instance without a brand.</summary>
    public const string SoftwareName = "Tabormat";

    /// <summary>The longest <c>short_name</c> of the manifest made from the name of the organization (the label under the icon of the installed app).</summary>
    public const int ShortNameLength = 12;

    [HttpGet("branding.css")]
    public async Task<IActionResult> GetBrandingCss(CancellationToken cancellationToken)
    {
        var brand = await branding.GetAsync(cancellationToken);
        var css = brand.BrandColor is null ? string.Empty : BrandPalette.From(brand.BrandColor).ToCss();
        return Revalidated(css, "text/css; charset=utf-8");
    }

    [HttpGet("manifest.webmanifest")]
    public async Task<IActionResult> GetManifest(CancellationToken cancellationToken)
    {
        var brand = await branding.GetAsync(cancellationToken);
        var name = brand.Name ?? SoftwareName;
        var manifest = new Dictionary<string, object>
        {
            ["name"] = name,
            ["short_name"] = brand.ShortName ?? (name.Length > ShortNameLength ? name[..ShortNameLength].TrimEnd() : name),
            // The manifest is served from /api/system/: its icons and its start are absolute paths of the application.
            ["icons"] = new[]
            {
                new Dictionary<string, string> { ["src"] = "/android-chrome-192x192.png", ["sizes"] = "192x192", ["type"] = "image/png" },
                new Dictionary<string, string> { ["src"] = "/android-chrome-512x512.png", ["sizes"] = "512x512", ["type"] = "image/png" },
            },
            ["start_url"] = "/",
            ["theme_color"] = (brand.BrandColor ?? BrandPalette.DefaultColor).ToLowerInvariant(),
            ["background_color"] = "#0d1b12",
            ["display"] = "standalone",
        };
        return Revalidated(JsonSerializer.Serialize(manifest), "application/manifest+json; charset=utf-8");
    }

    /// <summary>The content with an ETag of its hash and <c>Cache-Control: no-cache</c>; a request that has it already gets 304 without the content.</summary>
    private IActionResult Revalidated(string content, string contentType)
    {
        var etag = new EntityTagHeaderValue($"\"{Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(content)))[..32]}\"");
        var headers = Response.GetTypedHeaders();
        headers.ETag = etag;
        headers.CacheControl = new CacheControlHeaderValue { NoCache = true };

        if (Request.GetTypedHeaders().IfNoneMatch.Any(tag => tag.Equals(EntityTagHeaderValue.Any) || tag.Compare(etag, useStrongComparison: false)))
        {
            return StatusCode(StatusCodes.Status304NotModified);
        }

        return Content(content, contentType);
    }
}
