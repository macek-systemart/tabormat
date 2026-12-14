using Tabormat.Shared.Enums;

namespace Tabormat.Domain.Entities;

public class Payment
{
    public Guid Id { get; set; }

    public Guid InvoiceId { get; set; }

    public decimal Amount { get; set; }

    public string Currency { get; set; } = "CZK";

    public PaymentStatus Status { get; set; } = PaymentStatus.Unpaid;

    public PaymentMethod PaymentMethod { get; set; }

    public string? TransactionId { get; set; }

    public DateTime? PaidAt { get; set; }

    public DateTime? RefundedAt { get; set; }

    public string? RefundReason { get; set; }

    public Guid? RecordedByUserId { get; set; }

    public DateTime CreatedAt { get; set; }

    public DateTime UpdatedAt { get; set; }

    public Invoice Invoice { get; set; } = null!;

    public User? RecordedByUser { get; set; }
}
