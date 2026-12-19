using Microsoft.AspNetCore.RateLimiting;
using Tabormat.Infrastructure.GoogleSignIn;

namespace Tabormat.Api.GoogleSignIn;

/// <summary>
/// The redirect URI of the sign-in with Google: the browser comes back from Google with the code and the state in the query (the only way Google answers a web
/// application) and leaves with a redirect to a page of the SPA, the ticket or the code of the reason in the fragment. Anonymous by design (the state is the
/// credential, spent on the first call), limited per network, not in the OpenAPI contract. The request log writes the path without the query.
/// </summary>
public static class GoogleSignInEndpoints
{
    public static void MapGoogleSignInEndpoints(this IEndpointRouteBuilder app) =>
        app.MapGet(GoogleSignInUrls.CallbackPath, CallbackAsync).AllowAnonymous().RequireRateLimiting("auth").ExcludeFromDescription();

    private static async Task<IResult> CallbackAsync(HttpContext http, IGoogleSignInCallback google, CancellationToken cancellationToken)
    {
        http.Response.Headers.CacheControl = "no-store";
        // The page that receives the ticket must not pass the address of the callback (with the code) on to anybody.
        http.Response.Headers["Referrer-Policy"] = "no-referrer";
        var query = http.Request.Query;
        string? One(string name) => query.TryGetValue(name, out var values) && values.Count == 1 ? values[0] : null;
        var target = await google.CallbackAsync(One("state"), One("code"), One("error"), cancellationToken);
        return Results.Redirect(target);
    }
}
