using System.Security.Claims;
using Tabormat.Application.Security;
using Tabormat.Shared.Enums;

namespace Tabormat.Api.ApiKeys;

/// <summary>
/// The sign-in with a key of the REST API: where a key is presented (<c>Authorization: Bearer tbm_…</c> or <c>X-Api-Key: tbm_…</c>) and what its principal carries. The scheme is chosen by
/// the prefix of the presented value and only on the paths of the API, so a JWT of the application and a token of the MCP server are read as before and a key means nothing at <c>/mcp</c>.
/// </summary>
public static class ApiKeyAuth
{
    /// <summary>The name of the authentication scheme.</summary>
    public const string Scheme = "ApiKey";

    public const string Header = "X-Api-Key";

    public const string KeyIdClaim = "api_key_id";
    public const string AccessClaim = "api_key_access";
    public const string SensitiveDataClaim = "api_key_sensitive";

    private static readonly PathString ApiPath = new("/api");

    private const string BearerPrefix = "Bearer ";

    /// <summary>The scheme a request belongs to: this one when it presents a key on a path of the API, null (the default, the JWT of the application) otherwise.</summary>
    public static string? SelectScheme(HttpContext context) => IsPresented(context.Request) ? Scheme : null;

    /// <summary>The request is one of the API and presents something with the prefix of a key, whatever else it carries.</summary>
    public static bool IsPresented(HttpRequest request) =>
        request.Path.StartsWithSegments(ApiPath)
        && (request.Headers[Header].Any(HasPrefix) || request.Headers.Authorization.Any(value => HasPrefix(BearerOf(value))));

    /// <summary>
    /// The key of the request; null when it is not exactly one: two different keys, or a key next to another bearer token, are refused and not chosen from. An <c>Authorization</c> of another
    /// scheme (a proxy in front of the instance that wants <c>Basic</c>) and an <c>X-Api-Key</c> that is not a key of ours stay out of it.
    /// </summary>
    public static string? KeyOf(HttpRequest request)
    {
        var presented = request.Headers[Header].Where(HasPrefix).Select(value => value?.Trim())
            .Concat(request.Headers.Authorization.Select(BearerOf).Where(value => value is not null))
            .Distinct(StringComparer.Ordinal)
            .ToList();
        return presented is [{ } key] && HasPrefix(key) ? key : null;
    }

    private static string? BearerOf(string? header) =>
        header is not null && header.StartsWith(BearerPrefix, StringComparison.OrdinalIgnoreCase) ? header[BearerPrefix.Length..].Trim() : null;

    private static bool HasPrefix(string? value) => value is not null && value.TrimStart().StartsWith(OAuthTokens.ApiKeyPrefix, StringComparison.Ordinal);

    /// <summary>The id of the key the request signed in with; null for a person in the application.</summary>
    public static Guid? KeyIdOf(ClaimsPrincipal user) =>
        user.Identity is { IsAuthenticated: true, AuthenticationType: Scheme } && Guid.TryParse(user.FindFirst(KeyIdClaim)?.Value, out var id) ? id : null;

    public static bool MayWrite(ClaimsPrincipal user) => user.HasClaim(AccessClaim, nameof(ApiKeyAccess.Write));

    /// <summary>The request signed in with a key whose owner did not tick the sensitive data: what it reads is redacted (<see cref="ApiKeyRedactionFilter"/>).</summary>
    public static bool HidesSensitiveData(ClaimsPrincipal user) => KeyIdOf(user) is not null && !user.HasClaim(SensitiveDataClaim, bool.TrueString);
}
