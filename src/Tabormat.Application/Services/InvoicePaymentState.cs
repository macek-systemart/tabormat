using Tabormat.Domain.Entities;
using Tabormat.Shared.Enums;

namespace Tabormat.Application.Services;

/// <summary>
/// Payment state of an invoice to a parent in one place (D-053): which statuses take a payment, how much is still due,
/// which payment amount fits and what recording or refunding a payment does to the invoice. An invoice takes several
/// payments (advances, instalments), each positive and at most the amount still due; their sum
/// (<see cref="Invoice.PaidAmount"/>) decides the status: PartiallyPaid, then Paid once the amount is reached within
/// ±1 Kč (D-017). An overdue invoice stays Overdue until it is settled, so the paid sum, not the status alone, tells
/// whether a payment exists. Callers keep their own messages.
/// </summary>
public static class InvoicePaymentState
{
    /// <summary>Allowed difference between the payments and the invoice amount (D-017).</summary>
    public const decimal AmountTolerance = 1m;

    /// <summary>
    /// The invoice can be paid: a payment can be recorded, the SPD QR code and the payment details are offered. Issued
    /// counts as well, an organizer may hand the invoice over outside the system.
    /// </summary>
    public static bool AcceptsPayment(InvoiceStatus status) =>
        status is InvoiceStatus.Issued or InvoiceStatus.Sent or InvoiceStatus.Overdue or InvoiceStatus.PartiallyPaid;

    /// <summary>
    /// A payment is recorded on the invoice (in full or in part): it can be neither cancelled nor replaced until the
    /// payments are refunded. A paid invoice without payment rows (data from before D-053) counts as well.
    /// </summary>
    public static bool HasPayment(Invoice invoice) =>
        invoice.Status is InvoiceStatus.Paid or InvoiceStatus.PartiallyPaid || invoice.PaidAmount > 0m;

    /// <summary>
    /// Amount the parent still has to pay (QR code, reminder, payment details): the invoice amount minus the payments
    /// while the invoice takes payments, nothing for a paid or cancelled invoice.
    /// </summary>
    public static decimal AmountDue(Invoice invoice) =>
        AcceptsPayment(invoice.Status) ? Math.Max(0m, invoice.Amount - invoice.PaidAmount) : 0m;

    /// <summary>A payment can be recorded with this amount: positive and at most the amount due (+ tolerance).</summary>
    public static bool FitsAmountDue(Invoice invoice, decimal amount) =>
        amount > 0m && amount <= AmountDue(invoice) + AmountTolerance;

    /// <summary>The payment settles the amount due within <see cref="AmountTolerance"/>.</summary>
    public static bool SettlesAmountDue(Invoice invoice, decimal amount) =>
        amount >= AmountDue(invoice) - AmountTolerance;

    /// <summary>
    /// The invoice after a payment of <paramref name="amount"/> was recorded: paid once the amount is reached, otherwise
    /// partially paid (an overdue invoice stays overdue).
    /// </summary>
    public static void ApplyPayment(Invoice invoice, decimal amount, DateTime paidAt, DateTime now)
    {
        var settles = SettlesAmountDue(invoice, amount);
        invoice.PaidAmount += amount;
        if (settles)
        {
            invoice.Status = InvoiceStatus.Paid;
            invoice.PaidAt = paidAt;
        }
        else if (invoice.Status != InvoiceStatus.Overdue)
        {
            invoice.Status = InvoiceStatus.PartiallyPaid;
        }

        invoice.UpdatedAt = now;
    }

    /// <summary>
    /// The invoice after a payment of <paramref name="amount"/> was refunded: the paid sum decides again. Still settled
    /// stays paid; otherwise an overdue invoice stays overdue, with other payments left it is partially paid, without
    /// any it is payable again as a sent invoice (the daily job marks it overdue after the due date).
    /// </summary>
    public static void ApplyRefund(Invoice invoice, decimal amount, DateTime now)
    {
        invoice.PaidAmount = Math.Max(0m, invoice.PaidAmount - amount);
        var stillSettled = invoice.Status == InvoiceStatus.Paid && invoice.PaidAmount > 0m
            && invoice.PaidAmount >= invoice.Amount - AmountTolerance;
        if (!stillSettled)
        {
            invoice.PaidAt = null;
            invoice.Status = invoice.Status == InvoiceStatus.Overdue ? InvoiceStatus.Overdue
                : invoice.PaidAmount > 0m ? InvoiceStatus.PartiallyPaid
                : InvoiceStatus.Sent;
        }

        invoice.UpdatedAt = now;
    }
}
