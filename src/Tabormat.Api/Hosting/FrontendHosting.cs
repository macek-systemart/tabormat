using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Net.Http.Headers;

namespace Tabormat.Api.Hosting;

/// <summary>
/// The API serves the Blazor WebAssembly frontend: one origin, one process, no CORS and no second web server. The files come from <c>wwwroot</c> (the
/// published frontend, which <c>dotnet publish</c> of the API puts there; in Development the static web assets of the referenced frontend project) and
/// <c>index.html</c> answers every route of the application. The frontend calls the API on the address of its own page.
/// </summary>
public static class FrontendHosting
{
    /// <summary>
    /// The first segments of the paths the API owns: its controllers, the health checks, the MCP server, the OAuth endpoints and the metadata next to them
    /// (<c>/.well-known/…</c>), the OpenAPI document and its page (Development). A path that starts like this is never the page of the application, mapped or
    /// not: an unknown <c>/api/x</c> must not answer 200 with HTML. A test (<c>FrontendHostingTests</c>) checks that every mapped route is here, because a route
    /// outside these prefixes would be taken by the page.
    /// </summary>
    public static readonly string[] ApiPathPrefixes = ["api", "health", "alive", "mcp", "oauth", ".well-known", "openapi", "scalar"];

    /// <summary>
    /// The static files and <c>index.html</c> for every route of the application. Their responses carry the policy of the frontend
    /// (<see cref="FrontendContentSecurityPolicy"/>); the headers the API sets for everything are in <see cref="Middleware.SecurityHeadersMiddleware"/>.
    /// Call it early (before the exception handler and the request log): a file of the frontend needs neither, and the log would drown in the downloads of
    /// the runtime.
    /// </summary>
    /// <remarks>
    /// The page is a branch of the pipeline, not a fallback endpoint. A catch-all endpoint is a candidate of every request, so the router would log the route
    /// values it rejects for a path of the API (the id of a consent request among them) at its most verbose level, and a fallback limited to GET would answer
    /// 405 to a write on a path nobody serves. A request the branch does not take goes on to the router as before: an unknown path of the API is a 404, or
    /// a 401 for an anonymous caller (the fallback policy).
    /// </remarks>
    public static void UseFrontendFiles(this WebApplication app)
    {
        var policy = FrontendContentSecurityPolicy.ForWebRoot(
            app.Environment.WebRootFileProvider, app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("FrontendHosting"));

        // The .NET runtime ships its ICU data as a .dat file, which the default table does not know (and the middleware answers 404 to an unknown type).
        var contentTypes = new FileExtensionContentTypeProvider();
        contentTypes.Mappings[".dat"] = "application/octet-stream";

        var options = new StaticFileOptions
        {
            ContentTypeProvider = contentTypes,
            OnPrepareResponse = context =>
            {
                var headers = context.Context.Response.Headers;
                headers.ContentSecurityPolicy = policy;
                if (!context.Context.Request.Path.StartsWithSegments("/_framework"))
                {
                    // Only the files of the runtime carry a fingerprint in their name. The page, the scripts and the styles keep theirs from version to version:
                    // the browser asks again (a cheap 304), because without this it guesses from Last-Modified how long its copy is good, and an old script
                    // under the new application breaks its pages.
                    headers.CacheControl = "no-cache";
                }
            }
        };

        app.UseStaticFiles(options);
        app.MapWhen(IsPageRequest, page =>
        {
            page.Use(next => context =>
            {
                context.Request.Path = "/" + FrontendContentSecurityPolicy.IndexFile;
                return next(context);
            });
            page.UseStaticFiles(options);
        });
    }

    /// <summary>
    /// A GET or HEAD of a path that is neither one of the API nor a file: a route of the application, which index.html answers. What merely looks like a
    /// path of the API (<c>//api/x</c>, <c>/api;x</c>, <c>/%61pi/x</c>, <c>/api%2Fx</c>: a proxy or the router may read these as <c>/api/…</c>) gets no page
    /// either, and neither does a path that has no first segment.
    /// </summary>
    public static bool IsPageRequest(HttpContext context)
    {
        var request = context.Request;
        if (!HttpMethods.IsGet(request.Method) && !HttpMethods.IsHead(request.Method))
        {
            return false;
        }

        var path = request.Path.Value ?? "/";
        if (path.StartsWith("//", StringComparison.Ordinal) || StartsLikeAnApiPath(path))
        {
            return false;
        }

        // A last segment with a dot names a file; a missing one is a 404, not the page.
        return path.IndexOf('.', path.LastIndexOf('/') + 1) < 0;
    }

    /// <summary>The first segment as it reads after the percent-decoding and without what follows a semicolon or a (decoded) slash.</summary>
    private static bool StartsLikeAnApiPath(string path)
    {
        var rest = path.Length > 1 ? Uri.UnescapeDataString(path[1..]) : "";
        var end = rest.AsSpan().IndexOfAny('/', ';');
        var first = end < 0 ? rest : rest[..end];
        return ApiPathPrefixes.Any(prefix => first.Equals(prefix, StringComparison.OrdinalIgnoreCase));
    }
}
