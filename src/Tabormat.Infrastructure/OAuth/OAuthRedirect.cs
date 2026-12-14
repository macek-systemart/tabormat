using Microsoft.AspNetCore.WebUtilities;

namespace Tabormat.Infrastructure.OAuth;

/// <summary>
/// The redirect to the client at the end of an authorization (RFC 6749 §4.1.2). Every response carries <c>iss</c> (RFC 9207), the issuer of the metadata,
/// so the client can tell a response of this server from one of another (mix-up attack), and <c>state</c> when the client sent one. The redirect
/// address was matched to the allowlist and the registration of the client, so it has no query and no fragment to merge with.
/// </summary>
public static class OAuthRedirect
{
    public static string Build(string redirectUri, string issuer, string? state, params (string Key, string Value)[] parameters)
    {
        var query = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var (key, value) in parameters)
        {
            query[key] = value;
        }

        if (state is not null)
        {
            query["state"] = state;
        }

        query["iss"] = issuer;
        return QueryHelpers.AddQueryString(redirectUri, query);
    }
}
