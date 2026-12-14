using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Tabormat.Shared.DTOs;

namespace Tabormat.Frontend.Services;

/// <summary>The outcome of a reply: the server's answer, or the Czech text of what went wrong (exactly one of them is set).</summary>
public sealed record InboxReplyOutcome(InboxReplyResponse? Reply, string? Error);

/// <summary>
/// Sends a reply to an e-mail of the mailbox (<c>POST api/organizers/{id}/inbox/{emailId}/reply</c>, D-098). A plain
/// <see cref="HttpClient"/> and not the generated client: the contract describes the attachments as a collection of
/// <c>IFormFile</c>, which NSwag turns into <c>IEnumerable&lt;byte[]&gt;</c>, sent as text form fields without a file name or a
/// content type, so the server cannot bind them (D-084 point 3, as for the bulk e-mail).
/// </summary>
public interface IInboxReplyClient
{
    Task<InboxReplyOutcome> SendAsync(
        Guid organizerId, Guid emailId, string body, IReadOnlyList<BufferedFile> attachments, CancellationToken cancellationToken = default);
}

public sealed class InboxReplyClient : IInboxReplyClient
{
    /// <summary>The same limits as the bulk e-mail (<c>BulkEmailAttachments</c> on the server).</summary>
    public const int MaxAttachmentCount = 10;

    public const long MaxAttachmentsTotalSize = 8L * 1024 * 1024;

    public const string TooLarge = "Přílohy jsou příliš velké. Celková velikost příloh může být nejvýše 8 MB.";

    public const string Failed = "Odpověď se nepodařilo odeslat.";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly HttpClient _http;

    public InboxReplyClient(HttpClient http) => _http = http;

    public async Task<InboxReplyOutcome> SendAsync(
        Guid organizerId, Guid emailId, string body, IReadOnlyList<BufferedFile> attachments, CancellationToken cancellationToken = default)
    {
        try
        {
            using var content = new MultipartFormDataContent();
            content.Add(new StringContent(body), "Body");
            foreach (var file in attachments)
            {
                var fileContent = new ByteArrayContent(file.Data);
                fileContent.Headers.ContentType = new MediaTypeHeaderValue(
                    string.IsNullOrWhiteSpace(file.ContentType) ? "application/octet-stream" : file.ContentType);
                content.Add(fileContent, "attachments", file.FileName);
            }

            using var response = await _http.PostAsync($"api/organizers/{organizerId}/inbox/{emailId}/reply", content, cancellationToken);
            if (response.StatusCode == HttpStatusCode.RequestEntityTooLarge)
            {
                // Refused by the reverse proxy before the API (an HTML page, no JSON error).
                return new InboxReplyOutcome(null, TooLarge);
            }

            var text = await response.Content.ReadAsStringAsync(cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                return new InboxReplyOutcome(null, ApiServerError.FromResponseBody(text) ?? Failed);
            }

            var reply = JsonSerializer.Deserialize<InboxReplyResponse>(text, Json);
            return reply is null ? new InboxReplyOutcome(null, Failed) : new InboxReplyOutcome(reply, null);
        }
        catch (HttpRequestException)
        {
            return new InboxReplyOutcome(null, ApiServerError.ConnectionFailed);
        }
        catch (JsonException)
        {
            return new InboxReplyOutcome(null, ApiServerError.Unexpected);
        }
    }
}
