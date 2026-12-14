namespace Tabormat.Frontend.Services;

public class ApiUrlProvider
{
    public string BaseUrl { get; }

    public ApiUrlProvider(string baseUrl)
    {
        BaseUrl = baseUrl.TrimEnd('/');
    }

    public string? ToAbsoluteUrl(string? apiPath)
    {
        if (string.IsNullOrEmpty(apiPath)) return null;
        if (apiPath.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            apiPath.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            return apiPath;
        return $"{BaseUrl}{apiPath}";
    }
}
