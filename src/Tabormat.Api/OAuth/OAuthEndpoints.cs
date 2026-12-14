using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Primitives;
using Tabormat.Application.Interfaces;
using Tabormat.Application.Security;
using Tabormat.Infrastructure.OAuth;

namespace Tabormat.Api.OAuth;

/// <summary>
/// The protocol endpoints of the OAuth sign-in of the MCP server (D-108): the metadata (RFC 9728 of the resource, RFC 8414 of the authorization server),
/// the authorization endpoint a browser is sent to, the token, revocation (RFC 7009) and dynamic registration (RFC 7591) endpoints. They are anonymous by
/// design (a client has no credentials yet), rate limited by network, not in the OpenAPI contract (they are a protocol, with the names of its RFCs) and
/// answer through the services of <c>Tabormat.Infrastructure.OAuth</c>, which hold every rule; this class only reads the request and writes the answer.
/// What the user decides is not here but in <c>OAuthRequestsController</c> (the SPA, with the JWT of the signed-in user).
/// </summary>
public static class OAuthEndpoints
{
    /// <summary>A form or a registration of a client is a few hundred bytes; more is not a legitimate request.</summary>
    public const int MaxBodyBytes = 16 * 1024;

    private const int MaxFormFields = 32;

    public static void MapOAuthEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/.well-known/oauth-protected-resource/mcp", ProtectedResourceMetadata).AllowAnonymous().ExcludeFromDescription();
        app.MapGet("/.well-known/oauth-protected-resource", ProtectedResourceMetadata).AllowAnonymous().ExcludeFromDescription();
        app.MapGet("/.well-known/oauth-authorization-server", AuthorizationServerMetadata).AllowAnonymous().ExcludeFromDescription();

        app.MapGet("/oauth/authorize", AuthorizeAsync).AllowAnonymous().RequireRateLimiting(OAuthRateLimits.Authorize).ExcludeFromDescription();
        app.MapPost("/oauth/token", TokenAsync).AllowAnonymous().DisableAntiforgery().RequireRateLimiting(OAuthRateLimits.Token).ExcludeFromDescription();
        app.MapPost("/oauth/revoke", RevokeAsync).AllowAnonymous().DisableAntiforgery().RequireRateLimiting(OAuthRateLimits.Revoke).ExcludeFromDescription();
        app.MapPost("/oauth/register", RegisterAsync).AllowAnonymous().DisableAntiforgery().RequireRateLimiting(OAuthRateLimits.Register).ExcludeFromDescription();
    }

    // --- metadata -------------------------------------------------------------------------------------------------------------

    // The issuer is the one string OAuthUrls.Issuer in every document and in the iss of every authorization response: clients compare them as strings (RFC 9207).
    // The name of the resource a client shows is the name the instance goes by (its brand, the name of the connector in the page AI asistent), not the software.
    private static async Task<IResult> ProtectedResourceMetadata(HttpContext http, OAuthUrls urls, IBrandingService branding, CancellationToken cancellationToken)
    {
        http.Response.Headers.CacheControl = "public, max-age=300";
        var brand = await branding.GetAsync(cancellationToken);
        return Results.Json(new ProtectedResourceMetadataDocument(urls.Resource, [urls.Issuer], McpScopes.Resource, ["header"], brand.AppName));
    }

    private static IResult AuthorizationServerMetadata(HttpContext http, OAuthUrls urls)
    {
        http.Response.Headers.CacheControl = "public, max-age=300";
        return Results.Json(new AuthorizationServerMetadataDocument(
            urls.Issuer, urls.AuthorizationEndpoint, urls.TokenEndpoint, urls.RegistrationEndpoint, urls.RevocationEndpoint,
            McpScopes.Supported, ["code"], ["query"], ["authorization_code", "refresh_token"], ["none"], ["none"], ["S256"],
            AuthorizationResponseIssParameterSupported: true, ClientIdMetadataDocumentSupported: true));
    }

    // --- authorize ------------------------------------------------------------------------------------------------------------

    private static async Task<IResult> AuthorizeAsync(
        HttpContext http, OAuthAuthorizationService service, OAuthUrls urls, IBrandingService branding, CancellationToken cancellationToken)
    {
        http.Response.Headers.CacheControl = "no-store";
        var query = http.Request.Query;
        var repeated = false;

        // A parameter that came twice is not understood the same way by everybody: it counts as missing, and the request as wrong.
        string? One(string name)
        {
            if (!query.TryGetValue(name, out var values))
            {
                return null;
            }

            if (values.Count > 1)
            {
                repeated = true;
                return null;
            }

            return values[0];
        }

        var input = new AuthorizeInput(
            One("client_id"), One("redirect_uri"), One("response_type"), One("code_challenge"), One("code_challenge_method"), One("scope"), One("state"),
            query.TryGetValue("resource", out var resources) ? [.. resources.OfType<string>()] : [],
            repeated,
            http.Connection.RemoteIpAddress);
        var result = await service.AuthorizeAsync(input, cancellationToken);
        return result.Outcome switch
        {
            AuthorizeOutcome.ConsentRequired => Results.Redirect(urls.ConsentPage(result.RequestId!)),
            AuthorizeOutcome.ErrorRedirect => Results.Redirect(OAuthRedirect.Build(
                result.RedirectUri!, urls.Issuer, result.State, ("error", result.Error!), ("error_description", result.Description!))),
            _ => ErrorPage(result.Description!, (await branding.GetAsync(cancellationToken)).AppName),
        };
    }

    /// <summary>
    /// The page for a request that cannot be answered by a redirect (the client or its address is not trusted): a person reads it, so Czech and plain, with the
    /// name of the instance in its title, as every page of the instance has.
    /// </summary>
    private static IResult ErrorPage(string description, string instanceName) =>
        Results.Content(
            $"""
            <!doctype html>
            <html lang="cs">
            <head><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1"><title>Připojení aplikace – {HtmlEncoder.Default.Encode(instanceName)}</title></head>
            <body>
            <h1>Aplikaci se nepodařilo připojit</h1>
            <p>{HtmlEncoder.Default.Encode(description)}</p>
            <p>Vraťte se do AI aplikace a zkuste připojení spustit znovu.</p>
            </body>
            </html>
            """,
            "text/html; charset=utf-8",
            statusCode: StatusCodes.Status400BadRequest);

    // --- token ----------------------------------------------------------------------------------------------------------------

    private static async Task<IResult> TokenAsync(HttpContext http, OAuthTokenService tokens, CancellationToken cancellationToken)
    {
        NoStore(http);
        var form = await ReadFormAsync(http, cancellationToken);
        if (form is null)
        {
            return Error("invalid_request", "The body must be application/x-www-form-urlencoded and at most 16 KB.");
        }

        var parameters = new FormParameters(form);
        var grantType = parameters.One("grant_type");
        var code = parameters.One("code");
        var clientId = parameters.One("client_id");
        var redirectUri = parameters.One("redirect_uri");
        var codeVerifier = parameters.One("code_verifier");
        var refreshToken = parameters.One("refresh_token");
        var resource = parameters.One("resource");
        if (parameters.Repeated)
        {
            return Error("invalid_request", "A parameter was sent more than once.");
        }

        var result = grantType switch
        {
            "authorization_code" => await tokens.ExchangeCodeAsync(code, clientId, redirectUri, codeVerifier, resource, cancellationToken),
            "refresh_token" => await tokens.RefreshAsync(refreshToken, clientId, resource, cancellationToken),
            _ => TokenResult.Fail("unsupported_grant_type", "grant_type must be authorization_code or refresh_token."),
        };
        return result.Response is { } ok
            ? Results.Json(new TokenResponseDocument(ok.AccessToken, "Bearer", ok.ExpiresIn, ok.RefreshToken, ok.Scope))
            : Error(result.Error!.Error, result.Error.Description);
    }

    // --- revoke ---------------------------------------------------------------------------------------------------------------

    // RFC 7009 §2.2: the answer is 200 whether or not the token existed, so it tells a caller nothing. A body that is not a form at all is a malformed request.
    private static async Task<IResult> RevokeAsync(HttpContext http, OAuthTokenService tokens, CancellationToken cancellationToken)
    {
        NoStore(http);
        var form = await ReadFormAsync(http, cancellationToken);
        if (form is null)
        {
            return Error("invalid_request", "The body must be application/x-www-form-urlencoded and at most 16 KB.");
        }

        var parameters = new FormParameters(form);
        var token = parameters.One("token");
        var clientId = parameters.One("client_id");
        if (!parameters.Repeated)
        {
            await tokens.RevokeAsync(token, clientId, cancellationToken);
        }

        return Results.Ok();
    }

    // --- dynamic client registration (RFC 7591) -------------------------------------------------------------------------------

    private static async Task<IResult> RegisterAsync(
        HttpContext http, OAuthClientRegistry registry, OAuthRedirectUriPolicy redirects, TimeProvider time, CancellationToken cancellationToken)
    {
        NoStore(http);
        if (!http.Request.HasJsonContentType() || await ReadBoundedBodyAsync(http, cancellationToken) is not { } body)
        {
            return Error("invalid_client_metadata", "The body must be a JSON object of at most 16 KB.");
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(body);
        }
        catch (JsonException)
        {
            return Error("invalid_client_metadata", "The body must be a JSON object of at most 16 KB.");
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return Error("invalid_client_metadata", "The body must be a JSON object.");
            }

            var redirectUris = root.TryGetProperty("redirect_uris", out var uris) && uris.ValueKind == JsonValueKind.Array
                ? uris.EnumerateArray().Select(uri => uri.ValueKind == JsonValueKind.String ? uri.GetString() : null).ToList()
                : [];
            if (redirectUris.Count is 0 or > OAuthRedirectUriPolicy.MaxRedirectUris || redirectUris.Any(uri => !redirects.IsAllowed(uri)))
            {
                return Error("invalid_redirect_uri", "redirect_uris must hold 1 to 10 addresses of the applications this server allows.");
            }

            // The C# SDK asks for client_secret_post even for a public client. RFC 7591 §3.2.1 lets the server answer with another value than the requested
            // one: every client here is public (no secret exists), and the answer says "none".
            var name = root.TryGetProperty("client_name", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString() : null;
            var clientUri = root.TryGetProperty("client_uri", out var u) && u.ValueKind == JsonValueKind.String ? u.GetString() : null;
            var registration = await registry.RegisterAsync(name, clientUri, redirectUris!, http.Connection.RemoteIpAddress, cancellationToken);
            if (registration.Status == ClientLookupStatus.NetworkLimited)
            {
                http.Response.Headers.RetryAfter = Math.Ceiling((registration.RetryAfter ?? TimeSpan.FromHours(1)).TotalSeconds).ToString(CultureInfo.InvariantCulture);
                return Results.Json(
                    new OAuthErrorDocument("rate_limited", "Too many applications were registered from this network. Try again later."),
                    statusCode: StatusCodes.Status429TooManyRequests);
            }

            if (registration.Client is not { } client)
            {
                return Results.Json(
                    new OAuthErrorDocument("temporarily_unavailable", "Tabormat cannot register another application right now."),
                    statusCode: StatusCodes.Status503ServiceUnavailable);
            }

            return Results.Json(
                new ClientRegistrationDocument(
                    client.ClientId, time.GetUtcNow().ToUnixTimeSeconds(), client.Name, client.ClientUri, client.RedirectUris, "none",
                    ["authorization_code", "refresh_token"], ["code"]),
                statusCode: StatusCodes.Status201Created);
        }
    }

    // --- helpers --------------------------------------------------------------------------------------------------------------

    private static void NoStore(HttpContext http)
    {
        http.Response.Headers.CacheControl = "no-store";
        http.Response.Headers.Pragma = "no-cache";
    }

    private static IResult Error(string error, string description) =>
        Results.Json(new OAuthErrorDocument(error, description), statusCode: StatusCodes.Status400BadRequest);

    /// <summary>
    /// The body of the request, or null when it is bigger than <see cref="MaxBodyBytes"/>. The size is counted while reading, not trusted from the header or from
    /// a limit of the server: a chunked body has no length, and a limit that only some hosts enforce is not a guarantee.
    /// </summary>
    private static async Task<byte[]?> ReadBoundedBodyAsync(HttpContext http, CancellationToken cancellationToken)
    {
        if (http.Request.ContentLength > MaxBodyBytes)
        {
            return null;
        }

        try
        {
            return await BoundedBody.ReadAsync(http.Request.Body, MaxBodyBytes, cancellationToken);
        }
        catch (BadHttpRequestException)
        {
            return null;
        }
    }

    /// <summary>The form of the request, or null when the body is not a form, is bigger than <see cref="MaxBodyBytes"/> or has too many fields.</summary>
    private static async Task<IFormCollection?> ReadFormAsync(HttpContext http, CancellationToken cancellationToken)
    {
        if (!http.Request.HasFormContentType || await ReadBoundedBodyAsync(http, cancellationToken) is not { } body)
        {
            return null;
        }

        try
        {
            using var reader = new FormReader(new MemoryStream(body), Encoding.UTF8)
            {
                ValueCountLimit = MaxFormFields,
                ValueLengthLimit = MaxBodyBytes,
                KeyLengthLimit = 256,
            };
            return new FormCollection(await reader.ReadFormAsync(cancellationToken));
        }
        catch (InvalidDataException)
        {
            return null;
        }
    }

    /// <summary>The single value of a form parameter; a parameter that was sent more than once reads as missing and sets <see cref="Repeated"/>.</summary>
    private sealed class FormParameters(IFormCollection form)
    {
        public bool Repeated { get; private set; }

        public string? One(string name)
        {
            if (!form.TryGetValue(name, out StringValues values))
            {
                return null;
            }

            if (values.Count > 1)
            {
                Repeated = true;
                return null;
            }

            return values[0];
        }
    }
}
