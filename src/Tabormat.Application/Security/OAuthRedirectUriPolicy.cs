using System.Text.RegularExpressions;
using Tabormat.Application.Settings;

namespace Tabormat.Application.Security;

/// <summary>
/// The allowlist of the redirect addresses of the OAuth sign-in (D-108), applied to what a client registers (dynamic registration, a metadata
/// document) and, with the address registered by that client, to every authorization. The list is the configuration of the instance
/// (<see cref="McpSettings.RedirectUris"/>, <see cref="McpSettings.RedirectUriPrefixes"/>, <see cref="McpSettings.AllowLoopbackRedirects"/>), never a page of the
/// application, so a stolen session cannot widen it. The defaults allow the callback of Claude, the callbacks of ChatGPT (the fixed one and
/// <c>/connector/oauth/{id}</c>) and loopback addresses of native clients (Claude Code, an inspector; RFC 8252 §7.3).
/// <para>
/// The comparison is a plain string comparison (RFC 6749 §3.1.2.3), not a comparison of parsed addresses: a parser normalizes (dot segments,
/// percent encoding, host case, default port, userinfo) and every normalization is a way to slip an address past the list. So whatever is not
/// exactly one of the literal addresses or does not match the strict shape below is refused: a backslash, a space or a control character, a
/// percent sign, a query, a fragment, a user name, a dot segment, an empty segment, a non-default port on the hosted callbacks.
/// </para>
/// </summary>
public sealed partial class OAuthRedirectUriPolicy(McpSettings settings)
{
    public const int MaxLength = 2048;

    /// <summary>The most redirect addresses one client may register (dynamic registration and metadata document alike).</summary>
    public const int MaxRedirectUris = 10;

    /// <summary>The callback of the servers of Claude: the default of <see cref="McpSettings.RedirectUris"/> and the only address that vouches for Claude.</summary>
    internal const string ClaudeCallback = "https://claude.ai/api/mcp/auth_callback";

    /// <summary>The fixed callback of the servers of ChatGPT: a default of <see cref="McpSettings.RedirectUris"/> and an address that vouches for ChatGPT.</summary>
    internal const string ChatGptCallback = "https://chatgpt.com/connector_platform_oauth_redirect";

    /// <summary>The connector callbacks of ChatGPT (one segment after it): the default of <see cref="McpSettings.RedirectUriPrefixes"/>, vouching for ChatGPT.</summary>
    internal const string ChatGptConnectorPrefix = "https://chatgpt.com/connector/oauth/";

    /// <summary>The policy of the defaults of <see cref="McpSettings"/> (the tests and whatever has no configuration).</summary>
    public static OAuthRedirectUriPolicy Default { get; } = new(new McpSettings());

    // The id of a callback under a prefix: one segment of the unreserved characters, not a dot segment.
    [GeneratedRegex(@"^[A-Za-z0-9_~-][A-Za-z0-9._~-]{0,127}$")]
    private static partial Regex ConnectorCallbackId();

    // http, a loopback host (localhost, 127.0.0.1, [::1]), an optional port 1-65535, an optional path of safe characters and no query or fragment.
    [GeneratedRegex(@"^http://(?<host>localhost|127\.0\.0\.1|\[::1\])(?::(?<port>[1-9][0-9]{0,4}))?(?<path>/[A-Za-z0-9._~/-]*)?$")]
    private static partial Regex LoopbackAddress();

    public bool IsAllowed(string? redirectUri)
    {
        if (!HasSafeCharacters(redirectUri))
        {
            return false;
        }

        if (settings.RedirectUris.Contains(redirectUri, StringComparer.Ordinal))
        {
            return true;
        }

        foreach (var prefix in settings.RedirectUriPrefixes)
        {
            if (IsUnderPrefix(redirectUri!, prefix))
            {
                return true;
            }
        }

        return settings.AllowLoopbackRedirects && IsLoopbackShape(redirectUri!);
    }

    /// <summary>
    /// The vendor whose own servers the address is the callback of (Claude: its literal address; ChatGPT: its literal address and its connector callbacks), when the
    /// address is also on the allowlist of this instance; null for a loopback address on the user's machine, for an address the operator configured and for anything
    /// that is not allowed. Only the built-in callbacks of the vendors vouch: an address named in the configuration is the operator's trust in a client, not proof of
    /// whose servers it is. A code sent to a vendor's callback reaches that vendor and nobody else, so a client named after <i>that</i> vendor cannot use it elsewhere;
    /// a client named after another one is the very pattern of an application that borrows a name to be trusted (D-118).
    /// </summary>
    public OAuthVendor? VendorOfCallback(string? redirectUri)
    {
        if (!IsAllowed(redirectUri))
        {
            return null;
        }

        if (string.Equals(redirectUri, ClaudeCallback, StringComparison.Ordinal))
        {
            return OAuthVendor.Claude;
        }

        return string.Equals(redirectUri, ChatGptCallback, StringComparison.Ordinal) || IsUnderPrefix(redirectUri!, ChatGptConnectorPrefix)
            ? OAuthVendor.ChatGpt
            : null;
    }

    /// <summary>The address is an allowed loopback address (the user's own machine); an authorization code sent there does not leave it.</summary>
    public bool IsLoopback(string? redirectUri) => IsAllowed(redirectUri) && LoopbackAddress().IsMatch(redirectUri!);

    /// <summary>
    /// The host (<see cref="HostOf"/>) is one of this computer: what the host of a loopback address that <see cref="IsLoopback"/> accepts is, whether the IPv6
    /// one comes with its brackets or without (D-120: a grant keeps only the host of the address its code went to).
    /// </summary>
    public static bool IsLoopbackHost(string? host) =>
        host?.Trim('[', ']') is "localhost" or "127.0.0.1" or "::1";

    /// <summary>
    /// Whether the address of an authorization request is the one the client registered: the same string, or, for a loopback address, the same host and path
    /// with any port (RFC 8252 §7.3: a native application takes a free port at the time of the request, so the port cannot be registered). Nothing else is
    /// relaxed: the scheme, the host (<c>localhost</c> is not <c>127.0.0.1</c>) and the path must be the registered ones. Both addresses must be on the allowlist,
    /// so a registration made before the list was narrowed does not outlive it.
    /// </summary>
    public bool Matches(string registered, string requested)
    {
        if (!IsAllowed(registered) || !IsAllowed(requested))
        {
            return false;
        }

        if (string.Equals(registered, requested, StringComparison.Ordinal))
        {
            return true;
        }

        var left = LoopbackAddress().Match(registered);
        var right = LoopbackAddress().Match(requested);
        return left.Success && right.Success
            && left.Groups["host"].Value == right.Groups["host"].Value
            && left.Groups["path"].Value == right.Groups["path"].Value;
    }

    /// <summary>
    /// Only printable ASCII without a space, a backslash, a percent sign, a fragment or a query, and not too long: what every allowed address is made of, and so what
    /// every entry of the configuration must be made of to be matched at all (<see cref="McpSettingsValidator"/>).
    /// </summary>
    internal static bool HasSafeCharacters(string? value) =>
        !string.IsNullOrEmpty(value) && value.Length <= MaxLength && !value.Any(c => c <= ' ' || c > '~' || c is '\\' or '%' or '#' or '?');

    /// <summary>No empty and no dot segment (<c>//</c>, <c>/./</c>, <c>/../</c>): a path that means something else after the normalization of a parser.</summary>
    internal static bool IsCleanPath(string path)
    {
        // The path starts with a slash; a closing slash is fine (the last segment is empty), an empty segment in the middle is not.
        var segments = path[1..].Split('/');
        for (var i = 0; i < segments.Length; i++)
        {
            if (segments[i] is "." or ".." || (segments[i].Length == 0 && i != segments.Length - 1))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>The host of the address for the consent screen (the user sees where the code goes); the empty string when it cannot be read.</summary>
    public static string HostOf(string redirectUri) =>
        Uri.TryCreate(redirectUri, UriKind.Absolute, out var uri) ? uri.IdnHost : string.Empty;

    // The prefix and exactly one segment of the safe characters after it, not a dot segment.
    private static bool IsUnderPrefix(string redirectUri, string prefix)
    {
        if (!redirectUri.StartsWith(prefix, StringComparison.Ordinal))
        {
            return false;
        }

        var id = redirectUri[prefix.Length..];
        return id is not ("." or "..") && ConnectorCallbackId().IsMatch(id);
    }

    private static bool IsLoopbackShape(string redirectUri)
    {
        var match = LoopbackAddress().Match(redirectUri);
        if (!match.Success)
        {
            return false;
        }

        if (match.Groups["port"] is { Success: true } port && int.Parse(port.Value) > 65535)
        {
            return false;
        }

        return !match.Groups["path"].Success || IsCleanPath(match.Groups["path"].Value);
    }
}
