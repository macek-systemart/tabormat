using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Tabormat.Api.OAuth;
using Tabormat.Application.Interfaces;

namespace Tabormat.Api.Controllers;

/// <summary>
/// The address of a signed document link (D-108, D-113): <c>GET api/mcp/links/{token}</c>. Anonymous on purpose: the link is opened by the user's browser, not by
/// the AI client, and the token (256 random bits, valid 10 minutes, tied to one document, one user and one grant) is the credential. It is not part of the API
/// contract: no client of the SPA calls it. Every failure is the same <c>404</c>, the document is sent as an attachment and never cached, and the token never
/// reaches a log (<c>RequestPathRedaction</c>).
/// </summary>
[ApiController]
[Route("api/mcp/links")]
[AllowAnonymous]
[EnableRateLimiting(OAuthRateLimits.Link)]
[ApiExplorerSettings(IgnoreApi = true)]
public class McpLinksController(IMcpDocumentLinkService links) : ControllerBase
{
    [HttpGet("{token}")]
    public async Task<IActionResult> OpenMcpDocumentLink(string token, CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store";
        Response.Headers.Pragma = "no-cache";
        Response.Headers["Referrer-Policy"] = "no-referrer";
        Response.Headers.XContentTypeOptions = "nosniff";

        var (file, error, _) = await links.OpenAsync(token, cancellationToken);
        return file is null
            ? NotFound(new { error = error ?? "Odkaz neexistuje nebo vypršel." })
            : File(file.Content, file.ContentType, file.FileName);
    }
}
