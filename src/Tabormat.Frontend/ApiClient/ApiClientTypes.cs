using Tabormat.Shared.DTOs;

namespace Tabormat.Frontend.ApiClient;

/// <summary>
/// Bridge types for NSwag-generated API client.
/// OpenAPI flattens generic PaginatedResponse&lt;T&gt; into concrete types.
/// These aliases map the flattened names back to the Shared generic type.
/// </summary>
public class PaginatedResponseOfCampInvoiceListItemResponse : PaginatedResponse<CampInvoiceListItemResponse> { }
public class PaginatedResponseOfCampListItemResponse : PaginatedResponse<CampListItemResponse> { }
public class PaginatedResponseOfChangeRequestResponse : PaginatedResponse<ChangeRequestResponse> { }
public class PaginatedResponseOfDemoEmailListItemResponse : PaginatedResponse<DemoEmailListItemResponse> { }
public class PaginatedResponseOfInboxListItemResponse : PaginatedResponse<InboxListItemResponse> { }
public class PaginatedResponseOfMailThreadSummaryResponse : PaginatedResponse<MailThreadSummaryResponse> { }
public class PaginatedResponseOfMcpAuditEntryResponse : PaginatedResponse<McpAuditEntryResponse> { }
public class PaginatedResponseOfOrganizerApplicationListItemResponse : PaginatedResponse<OrganizerApplicationListItemResponse> { }
public class PaginatedResponseOfOrganizerPendingDocumentListItemResponse : PaginatedResponse<OrganizerPendingDocumentListItemResponse> { }
public class PaginatedResponseOfOrganizerUnpaidInvoiceListItemResponse : PaginatedResponse<OrganizerUnpaidInvoiceListItemResponse> { }
public class PaginatedResponseOfParentApplicationListItemResponse : PaginatedResponse<ParentApplicationListItemResponse> { }
public class PaginatedResponseOfParticipantListItemResponse : PaginatedResponse<ParticipantListItemResponse> { }
public class PaginatedResponseOfPublicCampListItemResponse : PaginatedResponse<PublicCampListItemResponse> { }

/// <summary>
/// Standard ASP.NET ProblemDetails for error responses.
/// </summary>
public class ProblemDetails
{
    public string? Type { get; set; }
    public string? Title { get; set; }
    public int? Status { get; set; }
    public string? Detail { get; set; }
    public string? Instance { get; set; }

    /// <summary>
    /// Every other member of the problem JSON (ASP.NET Core writes "errors", "traceId" … at the root, not under an
    /// "extensions" key). Values are <see cref="System.Text.Json.JsonElement"/>s.
    /// </summary>
    [System.Text.Json.Serialization.JsonExtensionData]
    public IDictionary<string, object>? Extensions { get; set; }
}

/// <summary>
/// NSwag file upload parameter (with <c>generateDtoTypes: false</c> NSwag emits FileResponse but not this type).
/// </summary>
public class FileParameter : IDisposable
{
    public FileParameter(System.IO.Stream data, string? fileName = null, string? contentType = null)
    {
        Data = data;
        FileName = fileName;
        ContentType = contentType;
    }

    public System.IO.Stream Data { get; }
    public string? FileName { get; }
    public string? ContentType { get; }

    public void Dispose()
    {
        Data?.Dispose();
    }
}
