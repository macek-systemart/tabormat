using Tabormat.Shared.DTOs;

namespace Tabormat.Application.Interfaces;

/// <summary>
/// The organizer's lists across all his camps (B-032): applications by status, documents waiting for review and unpaid
/// invoices. The owning organizer reads them, the admin too (D-050); drafts never appear (D-019) and free events have
/// no invoices (D-052). The dashboard tiles count the same rows.
/// </summary>
public interface IOrganizerOverviewService
{
    /// <param name="status">
    /// Comma-separated <see cref="Tabormat.Shared.Enums.ApplicationStatus"/> names (<c>New,PendingCompletion</c>); empty =
    /// every status, an unknown name = 400.
    /// </param>
    Task<(PaginatedResponse<OrganizerApplicationListItemResponse>? Response, string? Error, int StatusCode)> GetApplicationsAsync(
        Guid organizerId,
        Guid userId,
        bool isAdmin,
        string? status,
        Guid? campId,
        int page,
        int pageSize,
        string? sortBy,
        CancellationToken cancellationToken = default);

    Task<(PaginatedResponse<OrganizerPendingDocumentListItemResponse>? Response, string? Error, int StatusCode)> GetPendingDocumentsAsync(
        Guid organizerId,
        Guid userId,
        bool isAdmin,
        Guid? campId,
        int page,
        int pageSize,
        string? sortBy,
        CancellationToken cancellationToken = default);

    Task<(PaginatedResponse<OrganizerUnpaidInvoiceListItemResponse>? Response, string? Error, int StatusCode)> GetUnpaidInvoicesAsync(
        Guid organizerId,
        Guid userId,
        bool isAdmin,
        Guid? campId,
        int page,
        int pageSize,
        string? sortBy,
        CancellationToken cancellationToken = default);
}
