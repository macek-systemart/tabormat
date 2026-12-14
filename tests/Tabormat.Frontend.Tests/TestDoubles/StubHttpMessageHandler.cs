using System.Net;
using System.Text;
using System.Text.Json;

namespace Tabormat.Frontend.Tests.TestDoubles;

/// <summary>
/// <see cref="HttpMessageHandler"/> for tests of code that uses <see cref="HttpClient"/> directly (the real API client,
/// file previews, multipart uploads): records every request (method, URI, body or multipart parts, content type, headers)
/// before answering it with <see cref="Responder"/> (default 200 without a body). <see cref="Respond"/>,
/// <see cref="RespondJson{T}"/>, <see cref="RespondBytes"/> (a file) and <see cref="Throw"/> cover the usual answers.
/// Page tests do not use it for JSON calls: those go through a fake of <c>ITabormatApiClient</c>.
/// </summary>
public sealed class StubHttpMessageHandler : HttpMessageHandler
{
    private static readonly JsonSerializerOptions WebJson = new(JsonSerializerDefaults.Web);

    /// <summary>One part of a multipart form: a text field (no <see cref="FileName"/>) or a file.</summary>
    public sealed record MultipartPart(string Name, string? FileName, string? ContentType, byte[] Content);

    public sealed record CapturedRequest(
        HttpMethod Method,
        Uri? Uri,
        string? Body,
        string? ContentType,
        string? Authorization,
        IReadOnlyDictionary<string, string> Headers,
        IReadOnlyList<MultipartPart> Parts)
    {
        /// <summary>The text fields of a multipart form by name (the last one wins when a name repeats).</summary>
        public IReadOnlyDictionary<string, string> Fields => Parts
            .Where(part => part.FileName is null)
            .GroupBy(part => part.Name)
            .ToDictionary(group => group.Key, group => Encoding.UTF8.GetString(group.Last().Content));

        /// <summary>The files of a multipart form in the order sent (the same name can repeat).</summary>
        public IReadOnlyList<MultipartPart> Files => Parts.Where(part => part.FileName is not null).ToList();
    }

    public List<CapturedRequest> Requests { get; } = new();

    public Func<HttpRequestMessage, Task<HttpResponseMessage>> Responder { get; set; } =
        _ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));

    /// <summary>Answers every request with <paramref name="status"/> and, when given, a JSON <paramref name="jsonBody"/>.</summary>
    public void Respond(HttpStatusCode status, string? jsonBody = null) =>
        Responder = _ => Task.FromResult(Response(status, jsonBody));

    /// <summary>Answers every request with <paramref name="value"/> serialized like ASP.NET Core does (camelCase).</summary>
    public void RespondJson<T>(T value, HttpStatusCode status = HttpStatusCode.OK) =>
        Respond(status, Json(value));

    /// <summary>Answers every request with a file: <paramref name="bytes"/> of <paramref name="contentType"/> (a PDF, an image).</summary>
    public void RespondBytes(byte[] bytes, string contentType, HttpStatusCode status = HttpStatusCode.OK) =>
        Responder = _ =>
        {
            var response = new HttpResponseMessage(status) { Content = new ByteArrayContent(bytes) };
            response.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(contentType);
            return Task.FromResult(response);
        };

    /// <summary>Every request fails with <paramref name="exception"/> (network error, timeout).</summary>
    public void Throw(Exception exception) => Responder = _ => Task.FromException<HttpResponseMessage>(exception);

    public static string Json<T>(T value) => JsonSerializer.Serialize(value, WebJson);

    public static HttpResponseMessage Response(HttpStatusCode status, string? jsonBody = null)
    {
        var response = new HttpResponseMessage(status);
        if (jsonBody is not null)
        {
            response.Content = new StringContent(jsonBody, Encoding.UTF8, "application/json");
        }

        return response;
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var parts = new List<MultipartPart>();
        string? body = null;
        if (request.Content is MultipartFormDataContent multipart)
        {
            // The parts, not the raw multipart text: file bytes must survive intact.
            foreach (var part in multipart)
            {
                var name = part.Headers.ContentDisposition?.Name?.Trim('"');
                if (name is null)
                {
                    continue;
                }

                parts.Add(new MultipartPart(
                    name,
                    part.Headers.ContentDisposition?.FileName?.Trim('"'),
                    part.Headers.ContentType?.MediaType,
                    await part.ReadAsByteArrayAsync(cancellationToken)));
            }
        }
        else if (request.Content is not null)
        {
            body = await request.Content.ReadAsStringAsync(cancellationToken);
        }

        var captured = new CapturedRequest(
            request.Method,
            request.RequestUri,
            body,
            request.Content?.Headers.ContentType?.MediaType,
            request.Headers.Authorization?.ToString(),
            request.Headers.ToDictionary(h => h.Key, h => string.Join(",", h.Value)),
            parts);
        lock (Requests)
        {
            Requests.Add(captured);
        }

        return await Responder(request);
    }
}
