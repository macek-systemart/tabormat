using System.Globalization;
using Microsoft.Net.Http.Headers;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.ApiKeys;

/// <summary>
/// What a key of the REST API may reach, right after the authentication and before anything of the endpoint runs. A request that presents a key:
/// <list type="bullet">
/// <item>that does not work (unknown, revoked, expired, its account gone, two keys at once) is <c>401</c> everywhere, at the anonymous endpoints too: a program learns that its key ended and does not go on as a stranger;</item>
/// <item>over the limit of its minute is <c>429</c> with <c>Retry-After</c> (<see cref="ApiKeyRateLimiter"/>);</item>
/// <item>at an endpoint without <see cref="ApiKeyAllowedAttribute"/> is <c>403</c>, whoever owns the key (default deny);</item>
/// <item>at an endpoint that writes with a key that only reads, or at a sensitive one (<see cref="ApiKeySensitiveAttribute"/>) with a key without the sensitive data, is <c>403</c>.</item>
/// </list>
/// The rest (the role, the ownership, the validation) is the same code as for a person in the application. Every other request passes untouched.
/// </summary>
public sealed class ApiKeyGuardMiddleware(RequestDelegate next, ApiKeyRateLimiter limiter)
{
    public const string InvalidKeyError = "Klíč API neplatí: neexistuje, vypršel nebo byl odvolán.";
    public const string NotAllowedError = "Tuto operaci přes klíč API volat nelze.";
    public const string ReadOnlyError = "Klíč API smí jen číst.";
    public const string SensitiveDataError = "Klíč API nemá povolené citlivé údaje.";
    public const string TooManyRequestsError = "Klíč API posílá příliš mnoho požadavků. Zkuste to znovu za chvíli.";

    public async Task InvokeAsync(HttpContext context)
    {
        if (!ApiKeyAuth.IsPresented(context.Request))
        {
            await next(context);
            return;
        }

        if (ApiKeyAuth.KeyIdOf(context.User) is not { } keyId)
        {
            context.Response.Headers.Append(HeaderNames.WWWAuthenticate, "Bearer error=\"invalid_token\"");
            await RefuseAsync(context, StatusCodes.Status401Unauthorized, InvalidKeyError);
            return;
        }

        if (!limiter.TryAcquire(keyId, out var retryAfter))
        {
            if (retryAfter is { } after)
            {
                context.Response.Headers.RetryAfter = Math.Ceiling(after.TotalSeconds).ToString(CultureInfo.InvariantCulture);
            }

            await RefuseAsync(context, StatusCodes.Status429TooManyRequests, TooManyRequestsError);
            return;
        }

        // No route (404), or the router's own answer to a wrong method or content type (405, 415): nothing to protect, the router answers.
        if (context.GetEndpoint() is RouteEndpoint endpoint)
        {
            var refusal = Refusal(endpoint.Metadata, context);
            if (refusal is not null)
            {
                await RefuseAsync(context, StatusCodes.Status403Forbidden, refusal);
                return;
            }
        }

        await next(context);
    }

    private static string? Refusal(EndpointMetadataCollection metadata, HttpContext context)
    {
        if (metadata.GetMetadata<ApiKeyAllowedAttribute>() is not { } allowed)
        {
            return NotAllowedError;
        }

        if (allowed.Access != ApiKeyAccess.Read && !ApiKeyAuth.MayWrite(context.User))
        {
            return ReadOnlyError;
        }

        return metadata.GetMetadata<ApiKeySensitiveAttribute>() is not null && ApiKeyAuth.HidesSensitiveData(context.User) ? SensitiveDataError : null;
    }

    private static Task RefuseAsync(HttpContext context, int statusCode, string error)
    {
        context.Response.StatusCode = statusCode;
        return context.Response.WriteAsJsonAsync(new { error }, context.RequestAborted);
    }
}
