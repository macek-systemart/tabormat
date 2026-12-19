namespace Tabormat.Shared;

/// <summary>An address typed by a person becomes a link only when it is a real web address.</summary>
public static class WebUrl
{
    /// <summary>
    /// The address as an absolute <c>http</c> or <c>https</c> URL, or null for anything else (a relative path, <c>javascript:</c>, <c>ftp:</c>, empty text):
    /// only that is offered as a link.
    /// </summary>
    public static string? Safe(string? value) =>
        Uri.TryCreate(value?.Trim(), UriKind.Absolute, out var uri)
        && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp)
            ? uri.ToString()
            : null;
}
