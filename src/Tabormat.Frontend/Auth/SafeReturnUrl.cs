namespace Tabormat.Frontend.Auth;

/// <summary>
/// Validates the <c>returnUrl</c> query parameter used after login/registration.
/// Only same-origin relative paths are accepted; anything else (absolute URLs, protocol-relative
/// <c>//host</c>, <c>/\host</c>, <c>javascript:</c> and other schemes, backslashes and control characters
/// such as tab/CR/LF that browsers strip before parsing) is rejected to prevent open redirects and script execution.
/// </summary>
public static class SafeReturnUrl
{
    public static bool IsLocal(string? url)
    {
        if (string.IsNullOrEmpty(url) || url[0] != '/')
        {
            return false;
        }

        if (url.Length > 1 && (url[1] == '/' || url[1] == '\\'))
        {
            return false;
        }

        foreach (var c in url)
        {
            if (c == '\\' || char.IsControl(c))
            {
                return false;
            }
        }

        return Uri.TryCreate(url, UriKind.Relative, out _);
    }

    /// <summary>Returns <paramref name="url"/> when it is a safe local path, otherwise <c>null</c>.</summary>
    public static string? OrNull(string? url) => IsLocal(url) ? url : null;
}
