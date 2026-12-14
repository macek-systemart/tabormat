using Tabormat.Shared.Enums;

namespace Tabormat.Shared.DTOs;

/// <summary>An invoice to a parent still to be paid, in the organizer's list across camps (B-032, <c>/organizer/invoices</c>).</summary>
public class OrganizerUnpaidInvoiceListItemResponse
{
    public Guid InvoiceId { get; set; }
    public string InvoiceNumber { get; set; } = string.Empty;
    public Guid ApplicationId { get; set; }
    public Guid CampId { get; set; }
    public string CampName { get; set; } = string.Empty;
    public string? ChildFirstName { get; set; }
    public string? ChildLastName { get; set; }
    public decimal Amount { get; set; }

    /// <summary>Sum of the paid (not refunded) payments of a partially paid invoice (D-053).</summary>
    public decimal PaidAmount { get; set; }

    /// <summary>What the parent still has to pay (D-053).</summary>
    public decimal AmountDue { get; set; }
    public string Currency { get; set; } = string.Empty;
    public DateTime DueDate { get; set; }
    public InvoiceStatus Status { get; set; }
    public DateTime? SentAt { get; set; }
}
