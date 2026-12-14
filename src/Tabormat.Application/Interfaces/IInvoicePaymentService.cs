using Tabormat.Shared.DTOs;

namespace Tabormat.Application.Interfaces;

/// <summary>
/// Payments of invoices to parents: record a payment (also a partial one, D-053), refund a payment, cancel an invoice
/// without payments.
/// </summary>
public interface IInvoicePaymentService
{
    Task<(RecordPaymentResponse? Response, string? Error, int StatusCode)> RecordManualPaymentAsync(
        Guid invoiceId,
        Guid organizerUserId,
        decimal amount,
        DateTime? paidAt,
        bool isAdmin,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Records the whole of what is still due as a payment received now (D-122): the caller names no amount and no day, so an assistant that records a payment chooses nothing the family reads
    /// in the confirmation and on the invoice. A part of the sum, or a payment of another day, goes through <see cref="RecordManualPaymentAsync"/> in the app.
    /// </summary>
    Task<(RecordPaymentResponse? Response, string? Error, int StatusCode)> RecordPaymentOfAmountDueAsync(
        Guid invoiceId,
        Guid organizerUserId,
        bool isAdmin,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Refunds the payment <paramref name="paymentId"/> of the invoice, or its newest paid payment when none is given.
    /// </summary>
    Task<(RefundPaymentResponse? Response, string? Error, int StatusCode)> RefundPaymentAsync(
        Guid invoiceId,
        Guid organizerUserId,
        string? refundReason,
        bool isAdmin,
        Guid? paymentId = null,
        CancellationToken cancellationToken = default);

    Task<(CancelInvoiceResponse? Response, string? Error, int StatusCode)> CancelInvoiceAsync(
        Guid invoiceId,
        Guid organizerUserId,
        string? cancelReason,
        bool isAdmin,
        CancellationToken cancellationToken = default);
}
