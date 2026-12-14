using Tabormat.Domain.Entities;
using Tabormat.Shared.DTOs;

namespace Tabormat.Application.Services;

/// <summary>The payments of an invoice as the invoice detail, the camp's invoice list and the application detail show them.</summary>
internal static class InvoicePaymentResponses
{
    /// <summary>All payments (paid and refunded) in the order they were recorded.</summary>
    public static List<InvoicePaymentResponse> From(IEnumerable<Payment> payments) =>
        payments
            .OrderBy(p => p.CreatedAt)
            .Select(p => new InvoicePaymentResponse
            {
                Id = p.Id,
                Amount = p.Amount,
                Currency = p.Currency,
                Status = p.Status,
                PaidAt = p.PaidAt,
                RefundedAt = p.RefundedAt,
                RefundReason = p.RefundReason,
                CreatedAt = p.CreatedAt
            })
            .ToList();
}
