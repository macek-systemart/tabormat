using Tabormat.Shared.DTOs;

namespace Tabormat.Application.Interfaces;

/// <summary>Delivering invoices to parents by e-mail: send, bulk send, payment reminder.</summary>
public interface IInvoiceDeliveryService
{
    Task<(SendInvoiceResponse? Response, string? Error, int StatusCode)> SendInvoiceAsync(
        Guid invoiceId,
        Guid organizerUserId,
        bool isAdmin,
        CancellationToken cancellationToken = default);

    Task<(BulkSendInvoiceResponse? Response, string? Error, int StatusCode)> BulkSendInvoicesAsync(
        Guid organizerUserId,
        bool isAdmin,
        BulkSendInvoiceRequest request,
        CancellationToken cancellationToken = default);

    Task<(SendInvoiceResponse? Response, string? Error, int StatusCode)> SendReminderAsync(
        Guid invoiceId,
        Guid organizerUserId,
        bool isAdmin,
        CancellationToken cancellationToken = default);
}
