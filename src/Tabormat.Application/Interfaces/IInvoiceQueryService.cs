using Tabormat.Shared.DTOs;

namespace Tabormat.Application.Interfaces;

/// <summary>Reading invoices to parents: detail, PDF file, SPD QR code, invoices of a camp.</summary>
public interface IInvoiceQueryService
{
    Task<(InvoiceDetailResponse? Response, string? Error, int StatusCode)> GetInvoiceDetailAsync(
        Guid invoiceId,
        Guid userId,
        bool isAdmin,
        CancellationToken cancellationToken = default);

    Task<(byte[]? FileBytes, string? FileName, string? Error, int StatusCode)> GetInvoiceFileAsync(
        Guid invoiceId,
        Guid userId,
        bool isAdmin,
        CancellationToken cancellationToken = default);

    Task<(byte[]? QrBytes, string? Error, int StatusCode)> GetInvoiceQrCodeAsync(
        Guid invoiceId,
        Guid userId,
        bool isAdmin,
        CancellationToken cancellationToken = default);

    Task<(PaginatedResponse<CampInvoiceListItemResponse>? Response, string? Error, int StatusCode)> GetInvoicesByCampIdAsync(
        Guid campId,
        Guid userId,
        bool isAdmin,
        string? status,
        bool? isPaid,
        bool overdueOnly,
        int page,
        int pageSize,
        string sortBy,
        CancellationToken cancellationToken = default);
}
