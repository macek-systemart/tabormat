using Tabormat.Shared.Enums;

namespace Tabormat.Shared.DTOs;

/// <summary>One payment recorded on an invoice to a parent (D-053: an invoice takes several).</summary>
public class InvoicePaymentResponse
{
    public Guid Id { get; set; }
    public decimal Amount { get; set; }
    public string Currency { get; set; } = string.Empty;

    /// <summary>PaymentStatus: Paid, or Refunded after a refund.</summary>
    public PaymentStatus Status { get; set; }
    public DateTime? PaidAt { get; set; }
    public DateTime? RefundedAt { get; set; }
    public string? RefundReason { get; set; }
    public DateTime CreatedAt { get; set; }
}
