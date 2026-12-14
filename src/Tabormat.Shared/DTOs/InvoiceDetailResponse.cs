using Tabormat.Shared.Enums;

namespace Tabormat.Shared.DTOs;

public class InvoiceDetailResponse
{
    public Guid Id { get; set; }
    public Guid ApplicationId { get; set; }
    public string InvoiceNumber { get; set; } = string.Empty;
    public decimal Amount { get; set; }

    /// <summary>Sum of the paid (not refunded) payments (D-053).</summary>
    public decimal PaidAmount { get; set; }

    /// <summary>What the parent still has to pay; 0 for a paid or cancelled invoice (D-053).</summary>
    public decimal AmountDue { get; set; }
    public string Currency { get; set; } = string.Empty;
    public DateTime DueDate { get; set; }
    public string? VariableSymbol { get; set; }
    public InvoiceStatus Status { get; set; }
    public bool IsGenerated { get; set; }
    public string? FileUrl { get; set; }
    public DateTime? IssuedAt { get; set; }
    public DateTime? SentAt { get; set; }
    public DateTime? PaidAt { get; set; }
    public DateTime? CancelledAt { get; set; }
    public string? CancelReason { get; set; }
    public int ReminderCount { get; set; }
    public DateTime? LastReminderSentAt { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }

    /// <summary>The invoice's payments, oldest first, including refunded ones (D-053).</summary>
    public List<InvoicePaymentResponse> Payments { get; set; } = [];

    /// <summary>
    /// The organizer's account for paying the amount due ("Jak zaplatit"); null when nothing is due (paid, cancelled) or
    /// the event is free (D-052).
    /// </summary>
    public InvoicePaymentInstructionsResponse? PaymentInstructions { get; set; }

    /// <summary>
    /// The event of the invoice is free (D-052): an invoice that is left from before it became free can be read, paid, refunded and cancelled, but it is not sent and no reminder goes out for it.
    /// </summary>
    public bool IsFreeEvent { get; set; }
}
