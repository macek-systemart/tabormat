using Tabormat.Domain.Entities;

namespace Tabormat.Application.Services;

/// <summary>
/// B-302, D-103: a document keeps the organizer's billing details as it printed them. The copy is written in the transaction that issues
/// the document (<see cref="Invoice"/>), and everything that later reads the issued document reads the copy, never the live
/// <see cref="OrganizerBillingInfo"/> row: a change of the profile does not rewrite an invoice.
/// </summary>
internal static class BillingSnapshot
{
    /// <summary>The supplier of a parent's invoice. <paramref name="isVatPayer"/> is the organizer's flag, the one the PDF is printed with.</summary>
    public static void CopyToInvoice(Invoice invoice, OrganizerBillingInfo billing, bool isVatPayer)
    {
        invoice.SupplierName = billing.BillingName;
        invoice.SupplierICO = billing.ICO;
        invoice.SupplierDIC = billing.DIC;
        invoice.SupplierStreet = billing.Street;
        invoice.SupplierCity = billing.City;
        invoice.SupplierPostalCode = billing.PostalCode;
        invoice.SupplierCountry = billing.Country;
        invoice.SupplierBankAccount = billing.BankAccount;
        invoice.SupplierBankAccountIBAN = billing.BankAccountIBAN;
        invoice.SupplierIsVatPayer = isVatPayer;
    }
}
