using Microsoft.Extensions.Options;
using Tabormat.Application.Settings;

namespace Tabormat.Infrastructure.OAuth;

/// <summary>
/// The addresses of the MCP server and its OAuth sign-in (D-108). All derive from <c>PublicUrls:Api</c>, which the validator keeps absolute and without a
/// closing slash (D-107): the issuer is that address, the protected resource is <c>{issuer}/mcp</c>. The issuer in the metadata of the protected
/// resource, in the metadata of the authorization server and in <c>iss</c> of an authorization response must be the very same string (RFC 9207, and
/// the clients compare them as strings), so every one of them is read here.
/// </summary>
public sealed class OAuthUrls(IOptions<PublicUrlsSettings> publicUrls, IOptions<FrontendSettings> frontend)
{
    public string Issuer => publicUrls.Value.Api;

    /// <summary>The canonical address of the MCP server: the resource indicator of RFC 8707.</summary>
    public string Resource => Issuer + "/mcp";

    public string ProtectedResourceMetadata => Issuer + "/.well-known/oauth-protected-resource/mcp";

    public string AuthorizationEndpoint => Issuer + "/oauth/authorize";

    public string TokenEndpoint => Issuer + "/oauth/token";

    public string RegistrationEndpoint => Issuer + "/oauth/register";

    public string RevocationEndpoint => Issuer + "/oauth/revoke";

    /// <summary>
    /// The page of the SPA where the signed-in user decides about the request; the id is the only thing that ties it to the authorization. It travels in the
    /// fragment (<c>#request=…</c>), which a browser never sends to a server: the id is not in the access log of the web server that serves the SPA, nor in a
    /// <c>Referer</c> header (D-112). The SPA reads it from there and sends it to the API in the path of the request.
    /// </summary>
    public string ConsentPage(string requestId) =>
        $"{frontend.Value.BaseUrl.TrimEnd('/')}/pripojeni-ai#request={Uri.EscapeDataString(requestId)}";

    /// <summary>The <c>resource</c> parameter names this server: its address, with or without a closing slash.</summary>
    public bool IsOurResource(string resource) =>
        string.Equals(resource, Resource, StringComparison.Ordinal) || string.Equals(resource, Resource + "/", StringComparison.Ordinal);
}
