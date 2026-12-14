using Tabormat.Shared.Enums;

namespace Tabormat.Shared.DTOs;

public class CampInvoiceListItemResponse
{
    public Guid Id { get; set; }
    public string InvoiceNumber { get; set; } = string.Empty;
    public Guid ApplicationId { get; set; }
    public string? ChildFirstName { get; set; }
    public string? ChildLastName { get; set; }
    public decimal Amount { get; set; }

    /// <summary>Sum of the paid (not refunded) payments (D-053).</summary>
    public decimal PaidAmount { get; set; }

    /// <summary>What the parent still has to pay; 0 for a paid or cancelled invoice (D-053).</summary>
    public decimal AmountDue { get; set; }
    public string Currency { get; set; } = string.Empty;
    public DateTime DueDate { get; set; }
    public InvoiceStatus Status { get; set; }
    public bool IsGenerated { get; set; }
    public DateTime? SentAt { get; set; }
    public DateTime? PaidAt { get; set; }

    /// <summary>The invoice's payments, oldest first, including refunded ones (D-053).</summary>
    public List<InvoicePaymentResponse> Payments { get; set; } = [];
}
