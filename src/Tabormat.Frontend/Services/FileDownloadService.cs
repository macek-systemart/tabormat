using System.Net.Http.Json;
using Microsoft.JSInterop;

namespace Tabormat.Frontend.Services;

public interface IFileDownloadService
{
    Task<bool> DownloadFileAsync(string url, string fallbackFileName, CancellationToken cancellationToken = default);
    Task<bool> DownloadFilePostAsync<TBody>(string url, TBody body, string fallbackFileName, CancellationToken cancellationToken = default);
}

public class FileDownloadException : Exception
{
    public int StatusCode { get; }
    public string? ResponseBody { get; }

    public FileDownloadException(int statusCode, string? responseBody)
        : base($"HTTP {statusCode}: {responseBody}")
    {
        StatusCode = statusCode;
        ResponseBody = responseBody;
    }
}

public class FileDownloadService : IFileDownloadService
{
    private readonly HttpClient _httpClient;
    private readonly IJSRuntime _jsRuntime;

    public FileDownloadService(HttpClient httpClient, IJSRuntime jsRuntime)
    {
        _httpClient = httpClient;
        _jsRuntime = jsRuntime;
    }

    public async Task<bool> DownloadFileAsync(string url, string fallbackFileName, CancellationToken cancellationToken = default)
    {
        var response = await _httpClient.GetAsync(url, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);

        return await TriggerDownloadAsync(response, fallbackFileName, cancellationToken);
    }

    public async Task<bool> DownloadFilePostAsync<TBody>(string url, TBody body, string fallbackFileName, CancellationToken cancellationToken = default)
    {
        var response = await _httpClient.PostAsJsonAsync(url, body, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);

        return await TriggerDownloadAsync(response, fallbackFileName, cancellationToken);
    }

    private static async Task EnsureSuccessAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        if (!response.IsSuccessStatusCode)
        {
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            throw new FileDownloadException((int)response.StatusCode, body);
        }
    }

    private async Task<bool> TriggerDownloadAsync(HttpResponseMessage response, string fallbackFileName, CancellationToken cancellationToken)
    {
        var bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken);
        var contentType = response.Content.Headers.ContentType?.MediaType ?? "application/octet-stream";

        var fileName = response.Content.Headers.ContentDisposition?.FileNameStar
            ?? response.Content.Headers.ContentDisposition?.FileName?.Trim('"')
            ?? fallbackFileName;

        await _jsRuntime.InvokeVoidAsync("Tabormat.downloadFileFromBytes", cancellationToken, fileName, contentType, bytes);
        return true;
    }
}
