namespace Tabormat.Api.Mcp;

/// <summary>
/// The gate of the AI assistant: when the instance does not offer MCP (<see cref="McpInstanceSnapshot.Available"/>: the operator turned it off, the public demo, or the
/// owner turned it off in the application), every way in for an AI application answers 404 with a Czech sentence, before CORS, the origin check and the authentication:
/// no token is looked up and no client metadata document is fetched. A 404 and not a 401 or a 503, so a client neither signs in again nor retries. The connections stay
/// and work again once MCP is on. What the user does with them in the application (the list, the disconnection, the audit, the proposals) is not behind the gate:
/// disconnecting or throwing a proposal away is always safe.
/// </summary>
public sealed class McpAvailabilityMiddleware(RequestDelegate next, McpInstanceState state)
{
    public const string Error = "AI asistent je na této instanci vypnutý.";

    /// <summary>The paths of the AI assistant behind the gate: the MCP server, the OAuth sign-in of AI clients, its metadata, the consent and the signed links.</summary>
    public static readonly PathString[] Paths =
    [
        McpEndpoints.Path,
        new("/oauth"),
        new("/.well-known/oauth-protected-resource"),
        new("/.well-known/oauth-authorization-server"),
        new("/api/oauth/requests"),
        new("/api/mcp/links"),
    ];

    public static bool IsBehindTheGate(PathString path) => Paths.Any(gated => path.StartsWithSegments(gated, StringComparison.OrdinalIgnoreCase));

    public async Task InvokeAsync(HttpContext context)
    {
        if (IsBehindTheGate(context.Request.Path) && !(await state.GetAsync(context.RequestAborted)).Available)
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            await context.Response.WriteAsJsonAsync(new { error = Error }, context.RequestAborted);
            return;
        }

        await next(context);
    }
}
