using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;

namespace Tabormat.Application.Security;

/// <summary>
/// The credentials of the OAuth sign-in of the MCP server (D-108): generation, the hash that is stored, and PKCE. Every secret is 256 random bits
/// (base64url, 43 characters) behind a prefix that tells the kind (and lets a scanner of leaked secrets find it); the database keeps only the
/// SHA-256 of the whole value, which is enough for a value with that much entropy (no salt, no slow hash).
/// </summary>
public static class OAuthTokens
{
    public const string AccessPrefix = "tmat_";
    public const string RefreshPrefix = "tmatr_";
    public const string CodePrefix = "tmatc_";

    /// <summary>The token of a signed document link (<c>/api/mcp/links/{token}</c>, D-113): 256 random bits, the same shape as the other secrets.</summary>
    public const string LinkPrefix = "tmatl_";

    /// <summary>The prefix of a key of the REST API (<c>tbm_…</c>): not of the OAuth sign-in, but a secret of the same shape kept the same way.</summary>
    public const string ApiKeyPrefix = "tbm_";

    /// <summary>Length of 256 bits in base64url without padding.</summary>
    public const int SecretLength = 43;

    /// <summary>A new secret of the kind <paramref name="prefix"/>.</summary>
    public static string NewToken(string prefix) => prefix + Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));

    /// <summary>The id of an authorization request: 256 random bits, no prefix (it travels in the address of the consent page).</summary>
    public static string NewRequestId() => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));

    /// <summary>The id of a dynamically registered client: not a secret, a name nobody guesses by accident.</summary>
    public static string NewClientId() => "dcr_" + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));

    /// <summary>SHA-256 of the value, hexadecimal in lower case (64 characters): what the database stores and looks up.</summary>
    public static string Hash(string value) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    /// <summary>The shape of an access token: the prefix and 43 characters of base64url. A presented value of any other shape is refused before a lookup.</summary>
    public static bool IsAccessTokenShape(string? value) => HasShape(value, AccessPrefix);

    public static bool IsRefreshTokenShape(string? value) => HasShape(value, RefreshPrefix);

    public static bool IsCodeShape(string? value) => HasShape(value, CodePrefix);

    public static bool IsLinkShape(string? value) => HasShape(value, LinkPrefix);

    public static bool IsApiKeyShape(string? value) => HasShape(value, ApiKeyPrefix);

    private static bool HasShape(string? value, string prefix) =>
        value is not null && value.Length == prefix.Length + SecretLength && value.StartsWith(prefix, StringComparison.Ordinal)
        && value.AsSpan(prefix.Length).IndexOfAnyExcept(Base64UrlChars) < 0;

    private static readonly System.Buffers.SearchValues<char> Base64UrlChars =
        System.Buffers.SearchValues.Create("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_");

    /// <summary>The PKCE challenge of a verifier (S256): base64url of its SHA-256 (RFC 7636).</summary>
    public static string S256(string verifier) => Base64Url.EncodeToString(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));

    /// <summary>A verifier is 43 to 128 characters of the unreserved set (RFC 7636 §4.1).</summary>
    public static bool IsValidVerifier(string? verifier) =>
        verifier is { Length: >= 43 and <= 128 } && verifier.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '.' or '_' or '~');

    /// <summary>An S256 challenge is the 43 characters of a base64url SHA-256.</summary>
    public static bool IsValidChallenge(string? challenge) =>
        challenge is { Length: SecretLength } && challenge.AsSpan().IndexOfAnyExcept(Base64UrlChars) < 0;

    /// <summary>The verifier makes the challenge (S256), compared in constant time.</summary>
    public static bool VerifierMatches(string? verifier, string challenge) =>
        IsValidVerifier(verifier)
        && CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(S256(verifier!)), Encoding.ASCII.GetBytes(challenge));
}
