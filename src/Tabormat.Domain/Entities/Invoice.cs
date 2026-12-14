using Tabormat.Shared.Enums;

namespace Tabormat.Domain.Entities;

public class Invoice
{
    public Guid Id { get; set; }

    public Guid ApplicationId { get; set; }

    /// <summary>
    /// Organizer (supplier) of the invoice, the organizer of the application's camp. Invoice numbers are unique per
    /// organizer (D-054: every organizer has its own series), not across the platform.
    /// </summary>
    public Guid OrganizerId { get; set; }

    public string InvoiceNumber { get; set; } = string.Empty;

    public decimal Amount { get; set; }

    /// <summary>
    /// Sum of the invoice's paid (not refunded) payments (D-053). Kept by InvoicePaymentState together with the payment
    /// rows; the amount still due is <see cref="Amount"/> minus this.
    /// </summary>
    public decimal PaidAmount { get; set; }

    public string Currency { get; set; } = "CZK";

    public DateTime DueDate { get; set; }

    public string? VariableSymbol { get; set; }

    public InvoiceStatus Status { get; set; } = InvoiceStatus.Draft;

    public bool IsGenerated { get; set; }

    public string? FilePath { get; set; }

    public DateTime? IssuedAt { get; set; }

    public DateTime? SentAt { get; set; }

    public DateTime? PaidAt { get; set; }

    public DateTime? CancelledAt { get; set; }

    public string? CancelReason { get; set; }

    public int ReminderCount { get; set; }

    public DateTime? LastReminderSentAt { get; set; }

    public DateTime CreatedAt { get; set; }

    public DateTime UpdatedAt { get; set; }

    // The supplier as the invoice printed it (B-302, D-103): a copy of the organizer's billing details taken in the transaction
    // that issues the invoice. Everything that reads an issued invoice (the account and the QR payment of "Jak zaplatit", the
    // stored PDF was printed from the same values) reads this copy, never the live OrganizerBillingInfos row, which a change
    // of the profile edits. All null when the invoice was issued (or uploaded)
    // while the organizer had no billing details; SupplierName is the marker of a copy. Lengths are those of OrganizerBillingInfo.
    public string? SupplierName { get; set; }

    public string? SupplierICO { get; set; }

    public string? SupplierDIC { get; set; }

    public string? SupplierStreet { get; set; }

    public string? SupplierCity { get; set; }

    public string? SupplierPostalCode { get; set; }

    public string? SupplierCountry { get; set; }

    public string? SupplierBankAccount { get; set; }

    public string? SupplierBankAccountIBAN { get; set; }

    /// <summary>The organizer's VAT-payer flag when the invoice was issued (it decides whether the invoice is a tax document).</summary>
    public bool? SupplierIsVatPayer { get; set; }

    /// <summary>Concurrency token (PostgreSQL xmin): concurrent payments, refunds or a cancellation do not overwrite each other, the second ends 409.</summary>
    public uint Version { get; set; }

    public Application Application { get; set; } = null!;
}
