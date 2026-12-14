using Tabormat.Shared.Enums;

namespace Tabormat.Shared.DTOs;

public class RefundPaymentResponse
{
    public Guid PaymentId { get; set; }
    public Guid InvoiceId { get; set; }
    public decimal Amount { get; set; }
    public string Currency { get; set; } = string.Empty;
    public PaymentStatus Status { get; set; }
    public PaymentMethod PaymentMethod { get; set; }
    public DateTime? PaidAt { get; set; }
    public DateTime? RefundedAt { get; set; }
    public string? RefundReason { get; set; }
    public Guid? RecordedByUserId { get; set; }
    public DateTime CreatedAt { get; set; }

    /// <summary>The invoice's status after this change (D-053: PartiallyPaid, Paid, Overdue, Sent).</summary>
    public InvoiceStatus InvoiceStatus { get; set; }

    /// <summary>The invoice's paid sum after this change.</summary>
    public decimal InvoicePaidAmount { get; set; }

    /// <summary>What is still due on the invoice after this change.</summary>
    public decimal InvoiceAmountDue { get; set; }

    /// <summary>When the invoice was settled; null while something is due.</summary>
    public DateTime? InvoicePaidAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}
