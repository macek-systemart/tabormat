namespace Tabormat.Application.Models;

public class InvoicePdfData
{
    public string InvoiceNumber { get; set; } = string.Empty;
    public DateTime IssuedAt { get; set; }
    public DateTime DueDate { get; set; }
    public string? VariableSymbol { get; set; }

    // Supplier (Organizer)
    public string SupplierName { get; set; } = string.Empty;
    public string? SupplierICO { get; set; }
    public string? SupplierDIC { get; set; }
    public string SupplierStreet { get; set; } = string.Empty;
    public string SupplierCity { get; set; } = string.Empty;
    public string SupplierPostalCode { get; set; } = string.Empty;
    public string SupplierCountry { get; set; } = string.Empty;
    public string? SupplierBankAccount { get; set; }
    public string? BankAccountIBAN { get; set; }

    // Recipient (PrimaryGuardian)
    public string RecipientName { get; set; } = string.Empty;
    public string RecipientEmail { get; set; } = string.Empty;
    public string? RecipientAddress { get; set; }

    // Datum zdanitelného plnění (DUZP) – only for VAT payers (when DIC is set)
    public DateTime? TaxableSupplyDate { get; set; }

    // Item
    public string ItemDescription { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public string Currency { get; set; } = "CZK";

    // VAT breakdown (only for VAT payers)
    public bool IsVatPayer { get; set; }
    public decimal VatRate { get; set; }
    public decimal BaseAmount { get; set; }
    public decimal VatAmount { get; set; }
}
