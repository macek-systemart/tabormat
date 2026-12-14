using Microsoft.Extensions.Options;
using Tabormat.Application.Settings;

namespace Tabormat.Api.Mcp;

/// <summary>
/// Protection of <c>/mcp</c> against a web page that talks to it from a browser (DNS rebinding, a page of another site using the token of a user's own
/// browser, D-108): the SDK does not look at <c>Origin</c>, so a request that carries one that is not on the list <c>Mcp:AllowedOrigins</c> is refused.
/// A request without <c>Origin</c> (a native client, the servers of a connector) always passes: the origin header is something a browser sets and a web page
/// cannot forge or drop. It runs before the authentication, so a refused origin costs no lookup.
/// </summary>
public sealed class McpOriginMiddleware(RequestDelegate next, IOptions<McpSettings> settings)
{
    public const string Error = "Požadavek z tohoto původu není povolený.";

    private readonly HashSet<string> _allowed = new(settings.Value.AllowedOrigins, StringComparer.OrdinalIgnoreCase);

    public async Task InvokeAsync(HttpContext context)
    {
        if (context.Request.Path.StartsWithSegments(McpEndpoints.Path) && context.Request.Headers.TryGetValue("Origin", out var origin)
            && (origin.Count != 1 || !_allowed.Contains(origin[0] ?? string.Empty)))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            await context.Response.WriteAsJsonAsync(new { error = Error }, context.RequestAborted);
            return;
        }

        await next(context);
    }
}
