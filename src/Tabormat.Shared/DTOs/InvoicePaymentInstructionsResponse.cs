namespace Tabormat.Shared.DTOs;

/// <summary>
/// How the parent pays an invoice that still has an amount due ("Jak zaplatit", B-022, D-053): the organizer's account.
/// The amount (<see cref="InvoiceDetailResponse.AmountDue"/>), the variable symbol and the due date are on the invoice.
/// </summary>
public class InvoicePaymentInstructionsResponse
{
    /// <summary>The organizer's account number in Czech format (e.g. 19-2000145399/0800), null when not filled in.</summary>
    public string? BankAccount { get; set; }

    /// <summary>The organizer's IBAN, null when not filled in.</summary>
    public string? Iban { get; set; }

    /// <summary>GET api/invoices/{id}/qr has a QR payment for the amount due (generated invoice, IBAN filled in).</summary>
    public bool QrAvailable { get; set; }
}
